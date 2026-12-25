using System;
using Kinetik.Diagnostics;
using Unity.InferenceEngine;
using UnityEngine;

// Part of PoseEstimator: one pose from submit to result (finder, crop, GPU, readback, what to deliver).
namespace Kinetik.Tracking
{
    public sealed partial class PoseEstimator
    {
        /// <summary>A hand reading is on its way back from the GPU: don't start another on the same model.</summary>
        bool handPending;

        async Awaitable Run(Slot s, Lane l, Texture tex, SourceOrientation o, double captureTime, PoseFrame into, Action<PoseFrame> onPose)
        {
            l.busy = true;
            l.cap = captureTime;
            l.epoch = s.epoch;
            long startCam = CameraFrames;
            bool released = false, ownHand = false, ownDet = false;
            float hKnuckle = 0, hOff = 0, hSpeed = 0;
            Awaitable<Tensor<float>> handRead = null;
            double t0 = Time.realtimeSinceStartupAsDouble;
            var st = s.stats;
            // Two-player mode: this slot sees only its own half (read once, so a switch mid-run can't mix).
            bool split = Split;
            try
            {
                int w = o.UprightWidth, h = o.UprightHeight;
                var imgToUv = BlazeMath.ImageToUV(o);

                if (!s.haveRoi)
                {
                    st.detections++;
                    detOwner = s.index;
                    ownDet = true;
                    var box = BlazeMath.Letterbox(w, h);
                    var detClip = SplitFence.Whole;
                    if (split)
                    {
                        var half = SplitFence.HalfRect(s.index, w, h);
                        box = SplitFence.DetectBox(half);
                        detClip = SplitFence.ClipUv(half, imgToUv);
                    }
                    var cropToImg = BlazeMath.CropToImage(box, BlazeMath.DetSize);
                    Sample(tex, Affine2.Compose(imgToUv, cropToImg), BlazeMath.DetSize, detIn, 2f, -1f, detClip);
                    det.Schedule(detIn);
                    using var scores = await (det.PeekOutput(1) as Tensor<float>).ReadbackAndCloneAsync();
                    if (disposed) return;
                    if (split != Split) { Abandon(s, onPose); return; }
                    int best = BlazeMath.ArgMax(scores.AsReadOnlySpan(), out float logit);
                    if (BlazeMath.Sigmoid(Mathf.Clamp(logit, -100f, 100f)) < DetectionThreshold)
                    {
                        if (split) s.nextDetect = Time.realtimeSinceStartupAsDouble + SplitFence.RetrySeconds;
                        st.tracking = false;
                        onPose?.Invoke(null);
                        return;
                    }
                    using var boxes = await (det.PeekOutput(0) as Tensor<float>).ReadbackAndCloneAsync();
                    if (disposed) return;
                    if (split != Split) { Abandon(s, onPose); return; }
                    if (detOwner == s.index) detOwner = -1;
                    ownDet = false;
                    var found = RoiFromDetection(boxes, best, cropToImg);
                    if (split && !SplitFence.InHalf(s.index, found.center.x, w))
                    {
                        // The finder's best guess has its body centre in the other half: not ours.
                        s.nextDetect = Time.realtimeSinceStartupAsDouble + SplitFence.RetrySeconds;
                        st.tracking = false;
                        onPose?.Invoke(null);
                        return;
                    }
                    // A reset while the finder ran: this person is from before it, so look again.
                    if (l.epoch != s.epoch) return;
                    s.roi = found;
                    s.haveRoi = true;
                    s.strikes.Reset();
                    s.centerAt = -1; // a new person: the fence starts from this reading
                }

                double tq = Time.realtimeSinceStartupAsDouble;
                // This lane's crop, kept in locals: the other lane may replace s.roi while this one is on the GPU.
                var roi = s.roi;
                var crop = BlazeMath.CropToImage(roi, BlazeMath.LmSize);
                var lmClip = split && !NoMask
                    ? SplitFence.ClipUv(SplitFence.LandmarkRect(s.index, w, h,
                        SplitFence.MarginSW * (s.swPx > 0 ? s.swPx : SplitFence.SwPerRoi * roi.size)), imgToUv)
                    : SplitFence.Whole;
                Sample(tex, Affine2.Compose(imgToUv, crop), BlazeMath.LmSize, l.lmIn, 1f, 0f, lmClip);
                l.lm.Schedule(l.lmIn);
                // Ask for the pose back before the hand model is queued, so the pose never waits behind
                // it (round 5: menus ran at 10 poses/s against 27 in play, in every session).
                var lmRead = (l.lm.PeekOutput() as Tensor<float>).ReadbackAndCloneAsync();
                // The hand crop comes from the previous pose (one frame old, pushed along by the wrist's
                // speed), so both models run on the GPU together. One hand reading in flight at a time.
                // Player 1's hand only (the menus follow player 1 in two-player mode).
                bool handRun = s.index == 0 && HandWanted && hand != null && haveHandRoi && !handPending;
                if (handRun)
                {
                    var useRoi = LeadCrop(handRoi, handVel, (float)(captureTime - handRoiT));
                    hKnuckle = handKnucklePx; hOff = CropOffImage(useRoi, w, h); hSpeed = handWristSpeed; // what THIS reading's crop looked like
                    Sample(tex, Affine2.Compose(imgToUv, BlazeMath.CropToImage(useRoi, HandSize)), HandSize, handIn, 1f, 0f, SplitFence.Whole);
                    hand.Schedule(handIn);
                    handRead = (hand.PeekOutput() as Tensor<float>).ReadbackAndCloneAsync();
                    handPending = ownHand = true;
                }
                st.schedMs = (float)((Time.realtimeSinceStartupAsDouble - tq) * 1000.0);
                using var lmT = await lmRead;
                if (disposed) return;
                if (split != Split) { Abandon(s, onPose); return; }

                // Two in flight: the decision for a pose that came back (InFlight.Decide, tested without the GPU).
                float presence = lmT.AsReadOnlySpan()[PresenceIndex];
                var other = OtherLane(s, l);
                var outcome = InFlight.Decide(captureTime, s.lastCap, l.epoch, s.epoch, presence >= PresenceThreshold,
                    other != null && other.busy, other?.cap ?? -1);
                if (outcome == InFlight.Outcome.Drop)
                {
                    if (InFlight.IsStale(captureTime, s.lastCap))
                    {
                        st.staleDrops++;
                        SessionLog.Event("pose_stale", ("cap_t", captureTime), ("last_t", s.lastCap));
                    }
                    return;
                }
                s.lastCap = captureTime;

                if (outcome != InFlight.Outcome.DeliverPose)
                {
                    s.haveRoi = false;
                    s.centerAt = -1;
                    if (s.index == 0) haveHandRoi = false;
                    // A newer pose is still on its way: let it say whether the person is really gone.
                    if (outcome == InFlight.Outcome.HoldLoss) return;
                    st.tracking = false;
                    onPose?.Invoke(null);
                    return;
                }

                var next = FillFrame(lmT, crop, w, h, roi, into, s.imagePts);
                if (split && !s.haveRoi)
                {
                    // The fence dropped this half while it was reading (the other half had the same person).
                    st.tracking = false;
                    onPose?.Invoke(null);
                    return;
                }
                s.roi = next;
                if (!split) s.haveRoi = true; // Decide already dropped a pose from before a reset
                if (split && Fence(s, w))
                {
                    st.tracking = false;
                    onPose?.Invoke(null);
                    return;
                }
                into.presence = presence;
                into.captureTime = captureTime;
                into.synthetic = false;

                double now = Time.realtimeSinceStartupAsDouble;
                into.readyTime = now;
                st.inferenceMs = (float)((now - t0) * 1000.0);
                st.captureToPoseMs = (float)((now - captureTime) * 1000.0);
                st.tracking = true;
                st.CountPose(now);
                st.inferFrames += System.Math.Max(1L, CameraFrames - startCam);
                if (s.index == 0) PlaceHandCrop(into, w, h);
                onPose?.Invoke(into);
                // The next camera frame can start now; the hand reading lands when it lands.
                l.busy = false;
                released = true;

                if (handRead != null)
                {
                    var read = handRead;
                    handRead = null;
                    using var hT = await read;
                    handPending = ownHand = false;
                    if (disposed) return;
                    ReadHand(hT.AsReadOnlySpan(), captureTime, Hand);
                    Hand.knucklePx = hKnuckle; Hand.cropOff = hOff; Hand.wristSpeed = hSpeed;
                }
            }
            catch (Exception e)
            {
                if (!disposed) Debug.LogException(e);
                s.haveRoi = false;
            }
            finally
            {
                if (!released) l.busy = false;
                if (ownDet && detOwner == s.index) detOwner = -1;
                if (ownHand)
                {
                    // Left early (nobody found, an error): still collect the hand readback so it's freed.
                    if (handRead != null) DisposeLater(handRead);
                    else handPending = false;
                }
            }
        }

        /// <summary>Two-player mode was switched on or off while this slot was reading: start it again.</summary>
        void Abandon(Slot s, Action<PoseFrame> onPose)
        {
            s.haveRoi = false;
            s.centerAt = -1;
            s.stats.tracking = false;
            onPose?.Invoke(null);
        }

        async void DisposeLater(Awaitable<Tensor<float>> read)
        {
            try { (await read)?.Dispose(); } catch (Exception) { }
            finally { handPending = false; }
        }
    }
}

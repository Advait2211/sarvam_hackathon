// Part of PoseEstimator: two-player mode (round 7). The picture is split into a left and a right
// half, one player each; every half is a slot with its own landmark model, crop and busy flag, and
// the two share the person finder one at a time. See SplitFence for the rules.
using System;
using Kinetik.Diagnostics;
using Unity.InferenceEngine;
using UnityEngine;

namespace Kinetik.Tracking
{
    public sealed partial class PoseEstimator
    {
        /// <summary>One tracked person: the whole picture (one player) or one half (two players).</summary>
        sealed class Slot
        {
            public readonly int index;
            /// <summary>Landmark workers: two for one player in play (two poses in flight), one per half in two-player mode.</summary>
            public readonly Lane[] lanes;
            /// <summary>Bumped by ResetTracking: a pose that started before it must not restore the crop.</summary>
            public int epoch;
            /// <summary>Capture time of the newest pose delivered (or dropped as lost), to keep results in order.</summary>
            public double lastCap = -1;
            public readonly PoseStats stats = new PoseStats();
            public readonly Vector2[] imagePts = new Vector2[PoseFrame.CountWithAux];
            public readonly SplitFence.StrikeCounter strikes = new SplitFence.StrikeCounter();
            public Roi roi;
            public bool haveRoi;
            /// <summary>Two-player mode: when this half may look for a person again (empty-half slowdown).</summary>
            public double nextDetect;
            /// <summary>The last reading's body centre and shoulder width (image pixels), for the fence.</summary>
            public Vector2 centerPx;
            public float swPx;
            public double centerAt = -1;

            public readonly Model model;

            public Slot(int index, Lane[] lanes, Model model) { this.index = index; this.lanes = lanes; this.model = model; }

            /// <summary>Lanes with a pose running right now.</summary>
            public int InFlight { get { int n = 0; for (int i = 0; i < lanes.Length; i++) if (lanes[i] != null && lanes[i].busy) n++; return n; } }
        }

        /// <summary>One landmark worker with its own input tensor, so two poses can run at once.</summary>
        sealed class Lane
        {
            public readonly Worker lm;
            public readonly Tensor<float> lmIn;
            public bool busy;
            /// <summary>Not a pose: the start-up warm-up run is using this lane.</summary>
            public bool warming;
            public double cap;
            public int epoch;
            public Lane(Worker lm, Tensor<float> lmIn) { this.lm = lm; this.lmIn = lmIn; }
        }

        /// <summary>Two-player mode: each half of the picture tracks its own person.</summary>
        public bool Split { get; private set; }
        /// <summary>Test switch (--split-nomask): don't blank the body crop past the middle (the fence still runs).</summary>
        public static bool NoMask;
        /// <summary>Player 2's numbers (null outside two-player mode until it is first turned on).</summary>
        public PoseStats Stats2 => slots[1]?.stats;

        /// <summary>
        /// Turns two-player tracking on or off. The first time it's turned on, player 2's landmark
        /// model is compiled (a short stall). Both halves start by looking for a person.
        /// </summary>
        public void SetSplit(bool on)
        {
            if (on == Split) return;
            if (on && slots[1] == null) slots[1] = NewSlot(1);
            Split = on;
            ResetTracking();
            haveHandRoi = false; // the next hand crop must come from player 1's own half (or the whole picture)
        }

        /// <summary>
        /// Two-player mode: run each half that's free on this frame. A half that's still reading the
        /// previous frame drops this one (as one player does); a lost half waits while the finder is
        /// busy with the other half, and looks again at most 4 times a second when nobody's there.
        /// </summary>
        public bool TrySubmitSplit(IFrameSource src, double captureTime, PoseFrame into0, PoseFrame into1,
            Action<PoseFrame> onPose0, Action<PoseFrame> onPose1)
        {
            if (disposed || !src.IsReady || !Split) return false;
            double now = Time.realtimeSinceStartupAsDouble;
            bool any = false;
            for (int i = 0; i < 2; i++)
            {
                var s = slots[i];
                if (s.InFlight > 0) { s.stats.dropped++; continue; }
                if (!s.haveRoi && (detBusy || now < s.nextDetect)) { s.stats.detWaits++; continue; }
                _ = Run(s, s.lanes[0], src.Texture, src.Orientation, captureTime, i == 0 ? into0 : into1, i == 0 ? onPose0 : onPose1);
                any = true;
            }
            return any;
        }

        /// <summary>
        /// After a reading: true when the fence drops this half. Over the middle for 3 readings in a
        /// row drops it; reading the same person as the other half drops whichever of the two isn't
        /// in its own half (player 2's when both are).
        /// </summary>
        bool Fence(Slot s, int w)
        {
            var c = s.imagePts[(int)J.AuxCenter];
            float sw = Vector2.Distance(s.imagePts[(int)J.LShoulder], s.imagePts[(int)J.RShoulder]);
            if (sw > 1f) s.swPx = sw;
            double now = Time.realtimeSinceStartupAsDouble;
            if (s.strikes.Add(SplitFence.OverMidline(s.index, c.x, w, s.swPx)))
            {
                Drop(s, "midline", c, w);
                return true;
            }
            var other = slots[1 - s.index];
            if (other != null && other.haveRoi && other.centerAt > 0 && now - other.centerAt < 0.15 &&
                SplitFence.SamePerson(c, other.centerPx, Mathf.Max(s.swPx, other.swPx)))
            {
                float x0 = s.index == 0 ? c.x : other.centerPx.x, x1 = s.index == 0 ? other.centerPx.x : c.x;
                int drop = SplitFence.DropForSame(x0, x1, w);
                if (drop == s.index) { Drop(s, "same_person", c, w); return true; }
                Drop(other, "same_person", other.centerPx, w);
            }
            s.centerPx = c;
            s.centerAt = now;
            return false;
        }

        void Drop(Slot s, string why, Vector2 c, int w)
        {
            s.haveRoi = false;
            s.centerAt = -1;
            s.strikes.Reset();
            s.stats.fenceDrops++;
            // Wait before looking again, so someone on the middle line can't make a half search every frame.
            s.nextDetect = Time.realtimeSinceStartupAsDouble + SplitFence.RetrySeconds;
            if (s.index == 0) haveHandRoi = false;
            SessionLog.Event("split_fence", ("slot", s.index + 1), ("why", why), ("hip_x", c.x / w), ("sw", s.swPx / w));
        }
    }
}

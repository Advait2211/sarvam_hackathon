using System;
using Kinetik.Diagnostics;
using Unity.InferenceEngine;
using UnityEngine;

namespace Kinetik.Tracking
{
    public sealed class PoseStats
    {
        public float inferenceMs;      // GPU schedule → landmarks on the CPU
        public float captureToPoseMs;  // camera capture → pose ready (includes inference)
        public float poseHz;           // poses per second
        public int dropped;            // frames skipped because every lane was still running
        public int staleDrops;         // poses that finished after a newer one and were thrown away
        public long inferFrames;       // sum over poses of camera frames from submit to result (1 = one at a time)
        public int detections;         // times the person finder ran
        public bool tracking;
        public string model = "";
        public string backend = "";
        // Two-player mode only (round 7).
        public int fenceDrops;         // times the fence dropped this half (over the middle, or the other half's person)
        public int detWaits;           // frames this half skipped while lost (the finder busy, or the empty-half slowdown)
        public float schedMs;          // main-thread time spent queuing this half's crop, model and readback
        int count; double windowStart;

        public void CountPose(double now)
        {
            count++;
            if (now - windowStart >= 1.0) { poseHz = (float)(count / (now - windowStart)); count = 0; windowStart = now; }
        }
    }

    /// <summary>One reading of the pointer hand by the hand-landmark model.</summary>
    public sealed class HandReading
    {
        /// <summary>Increases with every reading (so callers can tell a new one).</summary>
        public int seq;
        public double captureTime;
        /// <summary>0..1: is there a hand in the crop at all.</summary>
        public float presence;
        /// <summary>How many of index, middle, ring and pinky are folded (0..4).</summary>
        public int folded;
        /// <summary>Per finger (index, middle, ring, pinky): tip-to-wrist ÷ middle-joint-to-wrist. Under 1 = folded.</summary>
        public readonly float[] reach = new float[4];
        /// <summary>Menu-pointer logging: knuckle span in image pixels, the fraction of the crop outside the image, wrist speed (image px/s) when the crop was placed.</summary>
        public float knucklePx, cropOff, wristSpeed;
        /// <summary>The 21 hand points in crop pixels (x, y, z), for debugging.</summary>
        public readonly float[] points = new float[63];
    }

    /// <summary>
    /// MediaPipe BlazePose on Unity's Inference Engine.
    /// Two stages, like MediaPipe: the person finder (detector) only runs when tracking is lost;
    /// otherwise the crop for the next frame comes from this frame's helper points 33 and 34.
    /// One frame in flight; frames that arrive while busy are dropped so latency never queues.
    /// Two-player mode (round 7, <c>PoseEstimator.Split.cs</c>) runs this once per half of the picture:
    /// each half is a slot with its own landmark model, crop and busy flag. One player is slot 0
    /// over the whole picture.
    /// </summary>
    public sealed partial class PoseEstimator : IDisposable
    {
        public const float PresenceThreshold = 0.5f;
        public const float DetectionThreshold = 0.5f;
        /// <summary>The joined output holds 39 × 5 landmark values, then the presence score.</summary>
        const int PresenceIndex = PoseFrame.CountWithAux * 5;

        /// <summary>Player 1's (the only player's, outside two-player mode) numbers.</summary>
        public PoseStats stats => slots[0].stats;
        public bool Busy => slots[0].InFlight > 0;
        /// <summary>Most poses allowed at once for one player (1 or 2); set every frame by the tracking service.</summary>
        public int MaxInFlight { get; set; } = 1;
        /// <summary>Poses running right now (player 1).</summary>
        public int InFlightNow => slots[0].InFlight;
        public bool FullModel { get; }
        /// <summary>Camera frames offered so far (counted by the tracking service), so a pose can tell how many frames passed while it ran.</summary>
        public long CameraFrames;

        readonly Worker det, hand;
        readonly Tensor<float> detIn, handIn;
        readonly ComputeShader cs;
        readonly int kernel;
        readonly float[] anchors;
        readonly BackendType backend;
        bool disposed;
        /// <summary>The person finder is shared by both halves, one at a time: the slot using it, or -1.</summary>
        int detOwner = -1;
        bool detBusy => detOwner >= 0;
        readonly Slot[] slots = new Slot[2];

        // The pointer hand (menus only): MediaPipe's hand-landmark model on a crop placed from this
        // pose's wrist, index and pinky points, like MediaPipe Holistic. It reads a closed fist.
        public const int HandSize = 224;
        /// <summary>Set by the menus: read the pointer hand on the next frames.</summary>
        public bool HandWanted;
        /// <summary>Which hand to read (the person's own right by default).</summary>
        public bool HandIsLeft;
        public HandReading Hand { get; } = new HandReading();
        bool haveHandRoi;
        Roi handRoi;

        static readonly int IdSrc = Shader.PropertyToID("_Src"), IdOut = Shader.PropertyToID("_Out"),
            IdM0 = Shader.PropertyToID("_M0"), IdM1 = Shader.PropertyToID("_M1"), IdSize = Shader.PropertyToID("_Size"),
            IdScale = Shader.PropertyToID("_Scale"), IdBias = Shader.PropertyToID("_Bias"), IdGamma = Shader.PropertyToID("_ToGamma"),
            IdClip = Shader.PropertyToID("_Clip");

        public PoseEstimator(bool fullModel, BackendType backendType = BackendType.GPUCompute)
        {
            FullModel = fullModel;
            backend = SystemInfo.supportsComputeShaders ? backendType : BackendType.CPU;
            anchors = BlazeMath.ParseAnchors(Resources.Load<TextAsset>("Models/anchors").text);
            cs = Resources.Load<ComputeShader>("Compute/PoseSample");
            kernel = cs.FindKernel("SampleCrop");

            var detModel = ModelLoader.Load(Resources.Load<ModelAsset>("Models/pose_detection"));
            det = new Worker(detModel, backend);
            detIn = new Tensor<float>(new TensorShape(1, BlazeMath.DetSize, BlazeMath.DetSize, 3));
            slots[0] = NewSlot(0);

            // Hand model: landmarks (21 × 3) and presence joined into one output, one readback.
            var handAsset = Resources.Load<ModelAsset>("Models/hand_landmarks_detector");
            if (handAsset != null)
            {
                var handModel = ModelLoader.Load(handAsset);
                var hg = new FunctionalGraph();
                var ho = Functional.Forward(handModel, hg.AddInputs(handModel));
                handModel = hg.Compile(Functional.Concat(new[] { ho[0].Reshape(new[] { 1, -1 }), ho[1].Reshape(new[] { 1, -1 }) }, 1));
                hand = new Worker(handModel, backend);
                handIn = new Tensor<float>(new TensorShape(1, HandSize, HandSize, 3));
            }
        }

        /// <summary>
        /// The landmark model, keeping only the landmark and presence outputs so the segmentation and
        /// heatmap heads never run, joined into one tensor: one GPU readback per pose instead of two
        /// (each readback waits at least a frame, so two in a row cost ~20 ms per pose).
        /// Compiled once per slot, so the two halves never share a worker's outputs.
        /// </summary>
        Model LoadLandmarks()
        {
            var lmModel = ModelLoader.Load(Resources.Load<ModelAsset>(
                FullModel ? "Models/pose_landmarks_detector_full" : "Models/pose_landmarks_detector_lite"));
            var g = new FunctionalGraph();
            var outs = Functional.Forward(lmModel, g.AddInputs(lmModel));
            var joined = Functional.Concat(new[] { outs[0].Reshape(new[] { 1, -1 }), outs[1].Reshape(new[] { 1, -1 }) }, 1);
            return g.Compile(joined);
        }

        Slot NewSlot(int index)
        {
            // One compiled model, a Worker per lane: re-scheduling one Worker returns its previous output
            // buffer to a pool while that output's readback may still be pending.
            // Player 1 has room for a second lane, built the first time two poses may really run at once.
            var model = LoadLandmarks();
            var lanes = new Lane[index == 0 ? InFlight.Max : 1];
            var s = new Slot(index, lanes, model);
            lanes[0] = NewLane(model);
            s.stats.model = FullModel ? "full" : "lite";
            s.stats.backend = backend.ToString();
            return s;
        }

        Lane NewLane(Model model) =>
            new Lane(new Worker(model, backend), new Tensor<float>(new TensorShape(1, BlazeMath.LmSize, BlazeMath.LmSize, 3)));

        /// <summary>Builds and warms lane 1 the first time two in flight are allowed (never in two-player mode, when
        /// one is requested, or on a warm phone), so those cases don't pay for a worker they can't use.</summary>
        void EnsureSecondLane(Slot s)
        {
            if (s.lanes.Length < 2 || s.lanes[1] != null) return;
            s.lanes[1] = NewLane(s.model);
            WarmLane(s.lanes[1]);
        }

        /// <summary>Build and warm lane 1 now (at creation, so the first-run stall isn't in play) when it can be used.</summary>
        public void PrepareSecondLane() { if (!Split) EnsureSecondLane(slots[0]); }

        /// <summary>Runs the second lane once now, so its first-run stall happens at start-up, not in play.</summary>
        async void WarmLane(Lane l)
        {
            l.warming = true;
            try
            {
                l.lm.Schedule(l.lmIn);
                using var t = await (l.lm.PeekOutput() as Tensor<float>).ReadbackAndCloneAsync();
            }
            catch (Exception e) { if (!disposed) Debug.LogException(e); }
            finally { l.warming = false; }
        }

        /// <summary>Forget the current person (both, in two-player mode); the next frame runs the person finder.</summary>
        public void ResetTracking()
        {
            foreach (var s in slots)
                if (s != null) { s.epoch++; s.haveRoi = false; s.strikes.Reset(); s.nextDetect = 0; s.centerAt = -1; }
        }

        /// <summary>
        /// Run on one frame. Calls <paramref name="onPose"/> on the main thread with a filled frame,
        /// or with null when nobody is found. Returns immediately if the previous frame is still running.
        /// </summary>
        public bool TrySubmit(IFrameSource src, double captureTime, PoseFrame into, Action<PoseFrame> onPose)
        {
            if (disposed || !src.IsReady) return false;
            var s = slots[0];
            // Only just after two-player is turned off: player 2's half may still be using the finder.
            int limit = Mathf.Clamp(MaxInFlight, 1, InFlight.Max);
            if (limit == InFlight.Max && !Split) EnsureSecondLane(s);
            int lane = InFlight.PickLane(LaneTaken(s, 0), LaneTaken(s, 1));
            if (lane < 0 || !InFlight.CanSubmit(s.InFlight, limit, s.haveRoi, detBusy)) { s.stats.dropped++; return false; }
            _ = Run(s, s.lanes[lane], src.Texture, src.Orientation, captureTime, into, onPose);
            return true;
        }

        static Lane OtherLane(Slot s, Lane l) => s.lanes.Length < 2 ? null : (s.lanes[0] == l ? s.lanes[1] : s.lanes[0]); // null before lane 1 exists

        static bool LaneTaken(Slot s, int i) => i >= s.lanes.Length || s.lanes[i] == null || s.lanes[i].busy || s.lanes[i].warming;

        Roi RoiFromDetection(Tensor<float> boxes, int best, Affine2 cropToImg)
        {
            var span = boxes.AsReadOnlySpan();
            var kp0 = cropToImg.Apply(BlazeMath.DecodeKeypoint(span, anchors, best, 0));
            var kp1 = cropToImg.Apply(BlazeMath.DecodeKeypoint(span, anchors, best, 1));
            return BlazeMath.FromPoints(kp0, kp1);
        }

        /// <summary>Writes view-space landmarks into the frame and returns the crop for the next frame.</summary>
        static Roi FillFrame(Tensor<float> lmT, Affine2 crop, int w, int h, Roi current, PoseFrame into, Vector2[] imagePts)
        {
            var raw = lmT.AsReadOnlySpan();
            float aspect = (float)w / h;
            for (int i = 0; i < PoseFrame.CountWithAux; i++)
            {
                var img = crop.Apply(new Vector2(raw[i * 5], raw[i * 5 + 1]));
                imagePts[i] = img;
                // View space: mirrored, units of image height.
                into.p[i] = new Vector3((1f - img.x / w) * aspect, img.y / h, raw[i * 5 + 2] / BlazeMath.LmSize * current.size / h);
                into.vis[i] = BlazeMath.Sigmoid(raw[i * 5 + 3]) * BlazeMath.Sigmoid(raw[i * 5 + 4]);
            }
            into.aspect = aspect;
            // Next crop from the helper points (image pixels, unmirrored).
            int c = (int)J.AuxCenter * 5, k = (int)J.AuxScale * 5;
            var p0 = crop.Apply(new Vector2(raw[c], raw[c + 1]));
            var p1 = crop.Apply(new Vector2(raw[k], raw[k + 1]));
            return BlazeMath.FromPoints(p0, p1);
        }

        /// <summary>Crop → model input. Pixels outside <paramref name="clip"/> (texture uv) are blank;
        /// one player passes the whole image.</summary>
        void Sample(Texture tex, Affine2 cropToUv, int size, Tensor<float> dst, float scale, float bias, Vector4 clip)
        {
            var data = ComputeTensorData.Pin(dst, false);
            cs.SetTexture(kernel, IdSrc, tex);
            cs.SetBuffer(kernel, IdOut, data.buffer);
            cs.SetVector(IdM0, cropToUv.Row0);
            cs.SetVector(IdM1, cropToUv.Row1);
            cs.SetVector(IdClip, clip);
            cs.SetInt(IdSize, size);
            cs.SetFloat(IdScale, scale);
            cs.SetFloat(IdBias, bias);
            bool toGamma = QualitySettings.activeColorSpace == ColorSpace.Linear && tex.isDataSRGB;
            cs.SetInt(IdGamma, toGamma ? 1 : 0);
            int groups = (size + 7) / 8;
            cs.Dispatch(kernel, groups, groups, 1);
        }

        public void Dispose()
        {
            disposed = true;
            det?.Dispose();
            hand?.Dispose();
            detIn?.Dispose();
            handIn?.Dispose();
            foreach (var s in slots)
                if (s != null) foreach (var l in s.lanes) if (l != null) { l.lm.Dispose(); l.lmIn.Dispose(); }
        }
    }
}

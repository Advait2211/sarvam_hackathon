using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Kinetik.Diagnostics;
using Kinetik.Moves;
using Kinetik.Tracking;
using UnityEngine;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

namespace Kinetik.Shell
{
    public enum CameraState { Off, Starting, Denied, NoCamera, Running }
    public enum InputMode { Camera, Video, Image, Synthetic, Replay }

    /// <summary>
    /// Owns where poses come from (camera, video, still image, the synthetic body or a recording),
    /// runs the estimator, and feeds the body tracker. Also picks the model size for this device
    /// and steps down when the phone gets hot. Two-player tracking (round 7) is in
    /// TrackingService.Split.cs.
    /// </summary>
    public sealed partial class TrackingService : MonoBehaviour
    {
        public readonly BodyTracker Body = new BodyTracker();
        public readonly SyntheticBody Synthetic = new SyntheticBody();
        /// <summary>The stand-in's hand reading (the tour picks with a synthetic fist): what the hand model would say.</summary>
        public readonly HandReading SyntheticHand = new HandReading();
        public InputMode Mode { get; private set; } = InputMode.Camera;
        public CameraState Camera { get; private set; } = CameraState.Off;
        public PoseEstimator Estimator { get; private set; }
        public IFrameSource Source { get; private set; }
        public string CameraName => Source?.Name ?? "";
        public float FrameAge { get; private set; }
        /// <summary>Synthetic poses only appear while this is true (the tour steps in and out).</summary>
        public bool SyntheticPresent = true;

        readonly PoseFrame frame = new PoseFrame();
        readonly PoseFrame synthFrame = new PoseFrame();
        PoseRecording.Writer recorder;
        List<PoseFrame> replay;
        int replayIndex;
        double replayStart, replayOffset;
        double lastPoseTime;
        // Model benchmark (first launch, or --bench): time the lite model, then the full one, keep the
        // full model only if it reads the body about as often. Desktops are not assumed to be fast:
        // the M2 Mac ran the full model at 10 poses a second (2026-11-21 session log).
        enum BenchStage { Off, Lite, Full }
        BenchStage bench;
        int benchCount; float benchSum; double benchStart;
        float liteMs, liteHz;
        const int BenchWarmup = 15, BenchPoses = 45;
        string dumpPath; int dumpPoses;

        bool tracking;
        double lostAt = -1, camRunningAt = -1, camFpsStart = -1;
        int camFramesSinceRun;
        bool firstPoseLogged;
        const double CamFpsSettle = 4.0;
        /// <summary>What the camera start-up is doing right now, for the title prompt.</summary>
        public string StartupStep { get; private set; } = "Starting the camera…";
        bool camFpsLogged;

        public void UseCamera(string preferred = null)
        {
            StopSource();
            Mode = InputMode.Camera;
            SessionLog.Event("input", ("mode", "camera"), ("preferred", preferred ?? Settings.Camera));
            StartCoroutine(StartCamera(preferred));
        }

        public void UseVideo(string path)
        {
            StopSource();
            Mode = InputMode.Video;
            SessionLog.Event("input", ("mode", "video"), ("path", path));
            Source = new VideoFileSource(path, loop: true);
            EnsureEstimator();
            Camera = CameraState.Running;
        }

        public void UseImage(string path, string dump)
        {
            StopSource();
            Mode = InputMode.Image;
            SessionLog.Event("input", ("mode", "image"), ("path", path));
            Source = new ImageSource(path);
            dumpPath = dump;
            EnsureEstimator(forceFull: true);
            Camera = CameraState.Running;
        }

        public void UseSynthetic()
        {
            StopSource();
            Mode = InputMode.Synthetic;
            SessionLog.Event("input", ("mode", "synthetic"));
            Camera = CameraState.Running;
        }

        public void UseReplay(string path)
        {
            StopSource();
            Mode = InputMode.Replay;
            replay = PoseRecording.Parse(File.ReadAllText(path));
            SessionLog.Event("input", ("mode", "replay"), ("path", path), ("poses", replay.Count));
            replayIndex = 0;
            replayStart = Time.realtimeSinceStartupAsDouble;
            replayOffset = replay.Count > 0 ? replay[0].captureTime : 0;
            LoadReplay2(path);
            Camera = CameraState.Running;
        }

        public void Record(string path) => recorder = new PoseRecording.Writer(path);

        void StopSource()
        {
            Source?.Dispose();
            Source = null;
            Body.Reset();
            Body2.Reset();
        }

        IEnumerator StartCamera(string preferred)
        {
            Camera = CameraState.Starting;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.Camera))
            {
                bool done = false, granted = false;
                var cb = new PermissionCallbacks();
                cb.PermissionGranted += _ => { done = true; granted = true; };
                cb.PermissionDenied += _ => { done = true; };
                Permission.RequestUserPermission(Permission.Camera, cb);
                while (!done) yield return null;
                if (!granted) { Camera = CameraState.Denied; SessionLog.Event("camera_denied"); yield break; }
            }
#else
            if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
                yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
            if (!Application.HasUserAuthorization(UserAuthorization.WebCam)) { Camera = CameraState.Denied; SessionLog.Event("camera_denied"); yield break; }
#endif
            // Device lists can be empty for a moment right after permission is granted.
            for (int i = 0; i < 20 && WebCamTexture.devices.Length == 0; i++) yield return new WaitForSecondsRealtime(0.1f);
            var device = WebcamSource.PickDefault(string.IsNullOrEmpty(preferred) ? Settings.Camera : preferred);
            if (!device.HasValue)
            {
                Camera = CameraState.NoCamera;
                SessionLog.Event("camera_none", ("devices", WebCamTexture.devices.Length));
                yield break;
            }
            // Opening the camera and loading the three pose models each block the main thread for
            // seconds (the 2026-11-22 01:17 log froze the title for 6.1 s in one frame). Do them in
            // separate frames, show which step is running, and time each one for the session log.
            StartupStep = "Starting the camera…";
            yield return null; yield return null; // let the title draw the new text before the stall
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Source = new WebcamSource(device.Value);
            double openMs = clock.Elapsed.TotalMilliseconds;
            StartupStep = "Loading body tracking…";
            yield return null; yield return null;
            clock.Restart();
            EnsureEstimator();
            double modelMs = clock.Elapsed.TotalMilliseconds;
            StartupStep = "Starting the camera…";
            float waited = 0;
            while (!Source.IsReady && waited < 6f) { waited += Time.unscaledDeltaTime; yield return null; }
            Camera = Source.IsReady ? CameraState.Running : CameraState.NoCamera;
            Debug.Log($"[Kinetik] camera '{device.Value.name}' {(Source.IsReady ? "running" : "failed")} " +
                      $"{Source.Texture?.width}x{Source.Texture?.height} rot {Source.Orientation.rotation}");
            var names = new List<string>();
            foreach (var d in WebCamTexture.devices) names.Add(d.name);
            SessionLog.Event("camera", ("name", device.Value.name), ("ok", Source.IsReady), ("front", device.Value.isFrontFacing),
                ("kind", device.Value.kind.ToString()), ("requested", $"{WebcamSource.RequestWidth}x{WebcamSource.RequestHeight}@{WebcamSource.RequestFps}"),
                ("width", Source.Texture != null ? Source.Texture.width : 0), ("height", Source.Texture != null ? Source.Texture.height : 0),
                ("rotation", Source.Orientation.rotation), ("v_mirrored", Source.Orientation.verticallyMirrored),
                ("waited_s", waited), ("devices", names), ("open_ms", openMs), ("model_ms", modelMs));
            camRunningAt = Time.realtimeSinceStartupAsDouble;
            camFramesSinceRun = 0;
            camFpsStart = -1;
            camFpsLogged = false;
            firstPoseLogged = false;
        }

        public void CycleCamera()
        {
            var devices = WebCamTexture.devices;
            if (devices.Length == 0) return;
            int i = System.Array.FindIndex(devices, d => d.name == CameraName);
            var next = devices[(i + 1) % devices.Length];
            Settings.Camera = next.name;
            UseCamera(next.name);
        }


        // The stand-in's hand state over the last half second, so a reading shows the hand as it was when its picture was taken.
        readonly double[] synthHandT = new double[32];
        readonly int[] synthHandFolded = new int[32];
        readonly float[] synthHandReach = new float[32];
        int synthHandN;
        double synthHandNext;
        readonly System.Random synthHandRng = new System.Random(7);

        /// <summary>
        /// Publishes the stand-in's pointer hand like the hand model would: about 30 readings a second, each showing the hand as it was at
        /// the frame's capture time (about 100 ms ago), open about 1.3 reach and a fist 0.7, and a quarter of them unreadable (seeded, so
        /// every tour is the same): the lookback, the freeze and the gate's gap handling get exercised.
        /// </summary>
        void PublishSyntheticHand(double now, double captureTime)
        {
            int folded = Settings.LeftHanded ? Synthetic.leftFolded : Synthetic.rightFolded;
            float reach = Synthetic.handReach >= 0f ? Synthetic.handReach : Mathf.Lerp(1.3f, 0.7f, folded / 4f);
            int slot = synthHandN++ & 31;
            synthHandT[slot] = now; synthHandFolded[slot] = folded; synthHandReach[slot] = reach;
            if (now < synthHandNext) return;
            synthHandNext = now + 1.0 / 30;
            int best = slot; // the newest state at or before the capture time
            for (int i = 1; i < 32 && i <= synthHandN - 1; i++)
            {
                int k = (slot - i) & 31;
                if (synthHandT[k] <= captureTime + 0.001) { best = k; break; }
            }
            var r = SyntheticHand;
            r.seq++;
            r.captureTime = captureTime;
            r.presence = Synthetic.handHidden || synthHandRng.NextDouble() < 0.25 ? 0f : 1f;
            r.folded = synthHandFolded[best];
            for (int i = 0; i < 4; i++) r.reach[i] = synthHandReach[best];
            r.knucklePx = 80f; r.cropOff = 0f; r.wristSpeed = 0f;
        }

        void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            switch (Mode)
            {
                case InputMode.Synthetic:
                    if (SyntheticPresent)
                    {
                        Synthetic.Make(now - WebcamSource.SensorLatency - 0.025, synthFrame);
                        synthFrame.readyTime = now;
                        Feed(synthFrame);
                        PublishSyntheticHand(now, now - WebcamSource.SensorLatency - 0.025);
                    }
                    if (Split && SyntheticPresent2) MakeSynthetic2(now);
                    break;
                case InputMode.Replay:
                    while (replay != null && replayIndex < replay.Count &&
                           replay[replayIndex].captureTime - replayOffset <= now - replayStart)
                    {
                        var f = replay[replayIndex++];
                        f.captureTime = replayStart + (f.captureTime - replayOffset);
                        f.readyTime = now;
                        Feed(f);
                    }
                    if (Split) ReplayTwo(now);
                    break;
                default:
                    if (Source != null && Estimator != null && Source.PollNewFrame(out double t))
                    {
                        perf.camFrames++;
                        Estimator.CameraFrames++;
                        if (camRunningAt > 0 && !camFpsLogged && now - camRunningAt >= CamFpsSettle)
                        {
                            // The camera's real frame rate over 2 s (it often isn't what was asked for),
                            // measured after the first-inference stall: the 01:17 log measured during it
                            // and reported 9 fps for a camera that ran at 29.
                            if (camFpsStart < 0) { camFpsStart = now; camFramesSinceRun = 0; }
                            else camFramesSinceRun++;
                            if (now - camFpsStart >= 2.0)
                            {
                                camFpsLogged = true;
                                SessionLog.Event("camera_fps", ("fps", camFramesSinceRun / (now - camFpsStart)), ("name", CameraName));
                            }
                        }
                        if (Split) Estimator.TrySubmitSplit(Source, t, frame, frame2, onPose1 ??= OnPose, onPose2 ??= OnPose2);
                        else
                        {
                            UpdateInFlightLimit();
                            Estimator.TrySubmit(Source, t, frame, onPose1 ??= OnPose);
                            perf.inflightMax = Mathf.Max(perf.inflightMax, Estimator.InFlightNow);
                        }
                    }
                    break;
            }
            Body.MarkLost(now);
            if (Split) Body2.MarkLost(now);
            FrameAge = (float)(now - lastPoseTime);
        }

        void OnPose(PoseFrame f)
        {
            double nowT = Time.realtimeSinceStartupAsDouble;
            if (f == null)
            {
                if (tracking)
                {
                    tracking = false;
                    lostAt = nowT;
                    SessionLog.Event("lost", ("last_seen_ago_ms", (nowT - Body.LastSeen) * 1000.0));
                }
                Body.MarkLost(nowT);
                lastGapCap = -1;
                return;
            }
            if (!tracking)
            {
                tracking = true;
                SessionLog.Event("found", ("gap_ms", lostAt < 0 ? -1.0 : (nowT - lostAt) * 1000.0),
                    ("detections", Estimator != null ? Estimator.stats.detections : 0), ("presence", f.presence));
            }
            if (!firstPoseLogged && camRunningAt > 0)
            {
                // How long from launch until your body first shows up (start-up feel).
                firstPoseLogged = true;
                SessionLog.Event("first_pose", ("since_launch_s", nowT), ("since_camera_s", nowT - camRunningAt));
            }
            if (Estimator != null)
            {
                perf.poses++;
                float inf = Estimator.stats.inferenceMs, c2p = Estimator.stats.captureToPoseMs;
                perf.inferSum += inf; perf.inferMax = Mathf.Max(perf.inferMax, inf);
                perf.c2pSum += c2p; perf.c2pMax = Mathf.Max(perf.c2pMax, c2p);
                long frames = Estimator.stats.inferFrames;
                perf.inferFrames += Mathf.Max(0, (int)(frames - inferFramesSeen));
                inferFramesSeen = frames;
                if (SessionLog.On) c2pSamples.Add(c2p); // emptied once a second by the session log's perf line
                if (SessionLog.On && lastGapCap > 0 && f.captureTime - lastGapCap < 0.5)
                    gapSamples.Add((float)((f.captureTime - lastGapCap) * 1000.0));
                lastGapCap = f.captureTime;
            }
            Feed(f);

            BenchPose(nowT);
            if (Estimator != null && Estimator.FullModel && Thermal.State >= 2 && bench == BenchStage.Off) SwapModel(false, "heat");

            if (dumpPath != null && ++dumpPoses >= 6) DumpAndQuit(f);
        }

        void Feed(PoseFrame f)
        {
            lastPoseTime = Time.realtimeSinceStartupAsDouble;
            if (Mode != InputMode.Camera && Mode != InputMode.Video && Mode != InputMode.Image) perf.poses++;
            // Two players: player 1's body events carry "pl":1.
            if (Split) SessionLog.Player = 1;
            try { Body.Ingest(f); }
            finally { SessionLog.Player = 0; }
            recorder?.Add(f);
            if (SessionLog.On) SessionLog.Pose(PoseRecording.ToLine(f));
        }

        /// <summary>--image mode: write landmarks in the Python reference's format and quit.</summary>
        void DumpAndQuit(PoseFrame f)
        {
            var sb = new StringBuilder("{\"landmarks\":[");
            for (int i = 0; i < PoseFrame.CountWithAux; i++)
            {
                float x = 1f - f.p[i].x / f.aspect, y = f.p[i].y;
                sb.Append(i > 0 ? "," : "").Append("{\"x\":").Append(x.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                  .Append(",\"y\":").Append(y.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                  .Append(",\"v\":").Append(f.vis[i].ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append("}");
            }
            sb.Append("],\"presence\":").Append(f.presence.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append("}");
            File.WriteAllText(dumpPath, sb.ToString());
            Debug.Log($"[Kinetik] wrote {dumpPath}");
            dumpPath = null;
            Application.Quit(0);
        }

        void OnDestroy()
        {
            recorder?.Dispose();
            Source?.Dispose();
            Estimator?.Dispose();
        }
    }
}

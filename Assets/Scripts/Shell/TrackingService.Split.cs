// Part of TrackingService: two-player tracking (round 7). The picture is split into a left and a
// right half (PoseEstimator.Split.cs); player 1's half feeds Body, player 2's feeds Body2.
using System;
using System.Collections.Generic;
using System.IO;
using Kinetik.Diagnostics;
using Kinetik.Moves;
using Kinetik.Tracking;
using UnityEngine;

namespace Kinetik.Shell
{
    public sealed partial class TrackingService
    {
        /// <summary>Player 2 (the right of the screen) in two-player mode.</summary>
        public readonly BodyTracker Body2 = new BodyTracker();
        /// <summary>The tour's stand-in for player 2.</summary>
        public readonly SyntheticBody Synthetic2 = new SyntheticBody();
        /// <summary>Synthetic player 2 only appears while this is true.</summary>
        public bool SyntheticPresent2 = true;
        /// <summary>Two-player mode: each half of the picture tracks its own person.</summary>
        public bool Split { get; private set; }

        readonly PoseFrame frame2 = new PoseFrame();
        readonly PoseFrame synthFrame2 = new PoseFrame();
        PerfWindow perf2;
        readonly List<float> c2pSamples2 = new(64);
        bool tracking2;
        double lostAt2 = -1;
        // Cached once so two-player frames don't allocate a delegate each.
        Action<PoseFrame> onPose1, onPose2;
        List<PoseFrame> replay2;
        int replayIndex2;
        float soloCenterX = -1;

        public PerfWindow TakePerf2() { var p = perf2; Percentiles(c2pSamples2, ref p); perf2 = default; return p; }

        /// <summary>
        /// Turns two-player tracking on or off. Two players always use the lite model, so a device on
        /// the full model swaps (a short stall). Refused while the model benchmark is running.
        /// </summary>
        public bool SetSplit(bool on)
        {
            if (on == Split) return true;
            if (on && bench != BenchStage.Off) return false;
            double t0 = Time.realtimeSinceStartupAsDouble;
            Split = on;
            if (Estimator != null)
            {
                bool wantFull = !on && Settings.FullModel == 1 && Thermal.State < 2 && Mode != InputMode.Image;
                if (Estimator.FullModel != wantFull) SwapModel(wantFull, on ? "two-player" : "one-player");
                else Estimator.SetSplit(on);
            }
            Body.Reset();
            Body2.Reset();
            tracking2 = false;
            perf2 = default;
            c2pSamples2.Clear();
            // The stand-ins: one in the middle of each half, back in the middle for one player.
            if (on)
            {
                soloCenterX = Synthetic.centerX;
                Synthetic.centerX = Synthetic.aspect * 0.25f;
                Synthetic2.aspect = Synthetic.aspect;
                Synthetic2.centerX = Synthetic.aspect * 0.75f;
            }
            else if (soloCenterX >= 0) Synthetic.centerX = soloCenterX;
            SessionLog.Event("split", ("on", on), ("ms", (Time.realtimeSinceStartupAsDouble - t0) * 1000.0),
                ("model", Estimator?.stats.model), ("nomask", PoseEstimator.NoMask), ("mode", Mode.ToString()));
            return true;
        }

        void MakeSynthetic2(double now)
        {
            Synthetic2.Make(now - WebcamSource.SensorLatency - 0.025, synthFrame2);
            synthFrame2.readyTime = now;
            Feed2(synthFrame2);
        }

        /// <summary>--replay of a two-player session: body2.jsonl next to body.jsonl, fed by capture time.</summary>
        void LoadReplay2(string path)
        {
            replay2 = null;
            replayIndex2 = 0;
            var p2 = Path.Combine(Path.GetDirectoryName(path) ?? "", "body2.jsonl");
            if (!File.Exists(p2)) return;
            replay2 = PoseRecording.Parse(File.ReadAllText(p2));
            SessionLog.Event("input", ("mode", "replay2"), ("path", p2), ("poses", replay2.Count));
            if (replay2.Count > 0 && !Split) SetSplit(true);
        }

        void ReplayTwo(double now)
        {
            while (replay2 != null && replayIndex2 < replay2.Count &&
                   replay2[replayIndex2].captureTime - replayOffset <= now - replayStart)
            {
                var f = replay2[replayIndex2++];
                f.captureTime = replayStart + (f.captureTime - replayOffset);
                f.readyTime = now;
                Feed2(f);
            }
        }

        /// <summary>Player 2's half: a reading, or null when nobody is found there.</summary>
        void OnPose2(PoseFrame f)
        {
            if (!Split) return; // a late reading after two-player was turned off
            double nowT = Time.realtimeSinceStartupAsDouble;
            SessionLog.Player = 2;
            try
            {
                if (f == null)
                {
                    if (tracking2)
                    {
                        tracking2 = false;
                        lostAt2 = nowT;
                        SessionLog.Event("lost", ("last_seen_ago_ms", (nowT - Body2.LastSeen) * 1000.0));
                    }
                    Body2.MarkLost(nowT);
                    return;
                }
                if (!tracking2)
                {
                    tracking2 = true;
                    SessionLog.Event("found", ("gap_ms", lostAt2 < 0 ? -1.0 : (nowT - lostAt2) * 1000.0),
                        ("detections", Estimator?.Stats2?.detections ?? 0), ("presence", f.presence));
                }
            }
            finally { SessionLog.Player = 0; }
            var st = Estimator?.Stats2;
            if (st != null)
            {
                perf2.poses++;
                float inf = st.inferenceMs, c2p = st.captureToPoseMs;
                perf2.inferSum += inf; perf2.inferMax = Mathf.Max(perf2.inferMax, inf);
                perf2.c2pSum += c2p; perf2.c2pMax = Mathf.Max(perf2.c2pMax, c2p);
                if (SessionLog.On) c2pSamples2.Add(c2p);
            }
            Feed2(f);
        }

        void Feed2(PoseFrame f)
        {
            lastPoseTime = Time.realtimeSinceStartupAsDouble;
            if (Mode != InputMode.Camera && Mode != InputMode.Video && Mode != InputMode.Image) perf2.poses++;
            SessionLog.Player = 2;
            try { Body2.Ingest(f); }
            finally { SessionLog.Player = 0; }
            if (SessionLog.On) SessionLog.Pose2(PoseRecording.ToLine(f));
        }
    }
}

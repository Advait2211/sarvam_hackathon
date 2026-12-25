using Kinetik.Diagnostics;
using Kinetik.Tracking;
using UnityEngine;

// Part of TrackingService: creating the estimator and choosing the model size (the first-launch benchmark, heat swap).
namespace Kinetik.Shell
{
    public sealed partial class TrackingService
    {
        void EnsureEstimator(bool forceFull = false)
        {
            if (Estimator != null) return;
            // Two players: the lite model only (it runs twice per frame), and no benchmark meanwhile.
            bool benchmark = !forceFull && Settings.FullModel == -1 && !Split;
            bool full = (forceFull || Settings.FullModel == 1) && !Split;
            Estimator = new PoseEstimator(full);
            Estimator.SetSplit(Split);
            if (InFlightRequested != 1 && !Split && Thermal.State < 2) Estimator.PrepareSecondLane();
            bench = benchmark ? BenchStage.Lite : BenchStage.Off;
            benchCount = 0; benchSum = 0;
            SessionLog.Event("model", ("full", full), ("backend", Estimator.stats.backend), ("stored_choice", Settings.FullModel),
                ("will_benchmark", benchmark));
        }

        void BenchPose(double now)
        {
            if (bench == BenchStage.Off || Estimator == null) return;
            benchCount++;
            if (benchCount == BenchWarmup) { benchStart = now; benchSum = 0; return; }
            if (benchCount <= BenchWarmup) return;
            benchSum += Estimator.stats.inferenceMs;
            if (benchCount < BenchWarmup + BenchPoses) return;
            float ms = benchSum / BenchPoses;
            float hz = (float)(BenchPoses / System.Math.Max(now - benchStart, 1e-3));
            if (bench == BenchStage.Lite)
            {
                liteMs = ms; liteHz = hz;
                Debug.Log($"[Kinetik] benchmark lite: {ms:F1} ms, {hz:F1} poses/s");
                bench = BenchStage.Full;
                benchCount = 0;
                SwapModel(true, "benchmark-try-full");
                return;
            }
            bool keepFull = hz >= Mathf.Max(24f, 0.9f * liteHz);
            Settings.FullModel = keepFull ? 1 : 0;
            Settings.Save();
            bench = BenchStage.Off;
            Debug.Log($"[Kinetik] benchmark full: {ms:F1} ms, {hz:F1} poses/s → {(keepFull ? "full" : "lite")}");
            SessionLog.Event("model_bench", ("lite_ms", liteMs), ("lite_hz", liteHz), ("full_ms", ms), ("full_hz", hz),
                ("keep_full", keepFull), ("mobile", Application.isMobilePlatform));
            if (!keepFull) SwapModel(false, "benchmark");
        }

        /// <summary>Forget the stored model choice and benchmark again (--bench).</summary>
        public void Rebenchmark()
        {
            Settings.FullModel = -1;
            if (Estimator == null) return;
            bench = BenchStage.Lite; benchCount = 0;
            SwapModel(false, "benchmark-start");
        }

        void SwapModel(bool full, string reason)
        {
            Estimator?.Dispose();
            Estimator = new PoseEstimator(full);
            Estimator.SetSplit(Split);
            if (InFlightRequested != 1 && !Split && Thermal.State < 2) Estimator.PrepareSecondLane();
            Debug.Log($"[Kinetik] switched to the {(full ? "full" : "lite")} pose model");
            SessionLog.Event("model_swap", ("full", full), ("reason", reason), ("thermal", Thermal.State));
        }
    }
}

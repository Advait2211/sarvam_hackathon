using System.Collections.Generic;
using Kinetik.Diagnostics;
using Kinetik.Tracking;
using UnityEngine;

// Part of TrackingService: the once-a-second perf window (camera to pose times, poses in flight)
// and the limit on poses in flight.
namespace Kinetik.Shell
{
    public sealed partial class TrackingService
    {
        // Session-log counters, read and reset once a second by the shell.
        public struct PerfWindow
        {
            public int poses, camFrames; public float inferSum, inferMax, c2pSum, c2pMax, c2pP50, c2pP95;
            /// <summary>Most poses in flight at once; the gap between delivered poses (ms); camera frames per pose summed.</summary>
            public int inflightMax; public float gapP50, gapP95; public long inferFrames;
        }
        PerfWindow perf;
        readonly List<float> c2pSamples = new(64), gapSamples = new(64);
        /// <summary>--inflight: 1 keeps one pose at a time, otherwise two in play (see InFlight.Limit).</summary>
        public int InFlightRequested = 2;
        bool heatLimited;
        double lastGapCap = -1;
        long inferFramesSeen;

        public PerfWindow TakePerf()
        {
            var p = perf;
            Percentiles(c2pSamples, ref p);
            P50P95(gapSamples, out p.gapP50, out p.gapP95);
            gapSamples.Clear();
            perf = default;
            return p;
        }

        /// <summary>Median and p95 of a list of samples (sorts it; leaves it filled).</summary>
        static void P50P95(List<float> xs, out float p50, out float p95)
        {
            p50 = p95 = 0;
            if (xs.Count == 0) return;
            xs.Sort();
            p50 = xs[xs.Count / 2];
            p95 = xs[Mathf.Min(xs.Count - 1, (int)(xs.Count * 0.95f))];
        }

        /// <summary>Median and p95 of this second's camera-to-pose times (then starts a new second).</summary>
        static void Percentiles(List<float> xs, ref PerfWindow p)
        {
            P50P95(xs, out p.c2pP50, out p.c2pP95);
            xs.Clear();
        }
        /// <summary>One pose at a time in menus (the hand model), while benchmarking, when warm (thermal 2+) or by --inflight 1; two in play.</summary>
        void UpdateInFlightLimit()
        {
            int thermal = Thermal.State;
            Estimator.MaxInFlight = InFlight.Limit(InFlightRequested, thermal, bench != BenchStage.Off);
            bool heat = thermal >= 2 && InFlightRequested != 1;
            if (heat != heatLimited)
            {
                heatLimited = heat;
                SessionLog.Event("inflight", ("limit", heat ? 1 : InFlight.Limit(InFlightRequested, thermal, false)), ("why", heat ? "heat" : "cooled"));
            }
        }
    }
}

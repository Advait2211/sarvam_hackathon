using UnityEngine;

namespace Kinetik.Moves
{
    public enum DriftReason { None, Gone, PartLost, Moved, Size, Height }

    /// <summary>
    /// During the 3-2-1: should the count start over because you left your spot? Pure (no tracker, no clock of its own).
    /// 2026-11-29 log: the count restarted 4 times because lowering the arms moved the shoulders, so the first 0.5 s
    /// are ignored and a change must last 0.5 s. Limits: sideways 0.75 SW, size 20 %, shoulder height 0.45 T.
    /// </summary>
    public struct CountDrift
    {
        public const float IgnoreSeconds = 0.5f, HoldSeconds = 0.5f, MoveSW = 0.75f, SizeChange = 0.2f, HeightT = 0.45f;

        // The baseline: the live body at the end of the ignore window (the hands are down by then), not the measurement
        // (2026-11-29: a measurement 12 s old restarted the count 1 s in).
        float baseX, baseSW, baseT, baseShY;
        bool haveBase;
        BodyZone zone;
        double t0, offSince;
        /// <summary>Why the last <see cref="Update"/> asked for a restart, the value measured and the limit it passed (for the log).</summary>
        public DriftReason Reason { get; private set; }
        public float Value { get; private set; }
        public float Limit { get; private set; }
        /// <summary>The largest change seen since <see cref="Begin"/>, as a share of its limit (1 = at the limit), with what it was (for the log).</summary>
        public DriftReason PeakReason { get; private set; }
        public float PeakValue { get; private set; }
        public float PeakLimit { get; private set; }
        float peakRatio;

        /// <summary>Start watching at time <paramref name="t"/>; the baseline is taken from the live body when the ignore window ends.</summary>
        public void Begin(double t, BodyZone zone)
        {
            this.zone = zone; t0 = t; offSince = -1; haveBase = false;
            Reason = DriftReason.None; Value = Limit = 0f;
            PeakReason = DriftReason.None; PeakValue = PeakLimit = peakRatio = 0f;
        }

        /// <summary>True when the count should restart: a change has lasted 0.5 s (and the first 0.5 s of the count are past).</summary>
        public bool Update(double t, in SetupView v)
        {
            if (t - t0 < IgnoreSeconds) { offSince = -1; return false; }
            if (!haveBase && v.present && v.ShouldersV && v.HipsV)
            {
                baseX = v.LaneX; baseSW = v.sw; baseT = v.t; baseShY = v.shoulderMid.y; haveBase = true;
                return false;
            }
            Track(v);
            var r = Look(v, out float value, out float limit);
            if (r == DriftReason.None) { offSince = -1; return false; }
            if (offSince < 0) offSince = t;
            if (t - offSince < HoldSeconds) return false;
            Reason = r; Value = value; Limit = limit;
            return true;
        }

        void Track(in SetupView v)
        {
            if (!haveBase || !v.present || !v.ShouldersV || !v.HipsV) return;
            float sw = Mathf.Max(baseSW, 1e-4f), torso = Mathf.Max(baseT, 1e-4f);
            Peak(DriftReason.Moved, Mathf.Abs(v.LaneX - baseX) / sw, MoveSW);
            Peak(DriftReason.Size, Mathf.Max(Mathf.Abs(v.t / torso - 1f), Mathf.Abs(v.sw / sw - 1f)), SizeChange);
            Peak(DriftReason.Height, Mathf.Abs(v.shoulderMid.y - baseShY) / torso, HeightT);
        }

        void Peak(DriftReason r, float value, float limit)
        {
            float ratio = value / limit;
            if (ratio <= peakRatio) return;
            peakRatio = ratio; PeakReason = r; PeakValue = value; PeakLimit = limit;
        }

        DriftReason Look(in SetupView v, out float value, out float limit)
        {
            value = limit = 0f;
            if (!v.present) return DriftReason.Gone;
            // A part this game needs has left the frame (room above the head doesn't matter here).
            bool full = zone == BodyZone.Full;
            if (!v.ShouldersV || !v.HipsV || (full && !(v.KneesV && v.AnklesV))) return DriftReason.PartLost;
            float sw = Mathf.Max(baseSW, 1e-4f), torso = Mathf.Max(baseT, 1e-4f);
            value = Mathf.Abs(v.LaneX - baseX) / sw; limit = MoveSW;
            if (value > limit) return DriftReason.Moved;
            value = Mathf.Max(Mathf.Abs(v.t / torso - 1f), Mathf.Abs(v.sw / sw - 1f)); limit = SizeChange;
            if (value > limit) return DriftReason.Size;
            value = Mathf.Abs(v.shoulderMid.y - baseShY) / torso; limit = HeightT;
            if (value > limit) return DriftReason.Height;
            return DriftReason.None;
        }
    }
}

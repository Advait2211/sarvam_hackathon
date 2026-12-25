namespace Kinetik.Tracking
{
    /// <summary>
    /// Round 8: how many poses may be on their way at once. A pose takes ~40 ms (crop, GPU, readback)
    /// and a 30 fps camera delivers every 33 ms, so with one in flight every other frame is dropped
    /// (~21 poses/s). Two in flight in play reach ~30/s. Pure rules, no GPU.
    /// </summary>
    public static class InFlight
    {
        public const int Max = 2;

        /// <summary>The --inflight flag: "1" is one at a time, anything else (or nothing) is two.</summary>
        public static int Parse(string s) => s == "1" ? 1 : Max;

        /// <summary>One at a time when asked, when the phone is warm (thermal 2+), and while the model benchmark times
        /// single poses; two otherwise, menus included. Measured 2026-11-30: two on a menu gave 30 poses/s instead of 18
        /// and more hand readings (16.8/s instead of 14.3), so the pointer hand doesn't need one at a time.</summary>
        public static int Limit(int requested, int thermal, bool benchmarking) =>
            requested == 1 || thermal >= 2 || benchmarking ? 1 : Max;

        /// <summary>A new frame may start. Without a crop the person finder runs, alone and one at a time.</summary>
        public static bool CanSubmit(int busyCount, int limit, bool haveRoi, bool finderBusy) =>
            busyCount < limit && (haveRoi || (busyCount == 0 && !finderBusy));

        /// <summary>The lowest free lane (-1 when both are busy).</summary>
        public static int PickLane(bool busy0, bool busy1) => !busy0 ? 0 : !busy1 ? 1 : -1;

        /// <summary>A result no newer than the last delivered one is dropped, so poses reach the detectors in order.</summary>
        public static bool IsStale(double captureTime, double lastDelivered) => captureTime <= lastDelivered;

        /// <summary>A "nobody here" result is held back while a newer frame is still on its way.</summary>
        public static bool HoldLoss(double captureTime, bool otherBusy, double otherCaptureTime) =>
            otherBusy && otherCaptureTime > captureTime;

        /// <summary>What to do with a pose that has just come back from the GPU.</summary>
        public enum Outcome
        {
            /// <summary>Throw it away: older than one already delivered, or it began before a reset.</summary>
            Drop,
            /// <summary>The person is in view: deliver the pose (and, for one player, restore the crop).</summary>
            DeliverPose,
            /// <summary>Nobody found, but a newer pose is on its way: let it decide.</summary>
            HoldLoss,
            /// <summary>Nobody found and nothing newer pending: deliver "lost".</summary>
            DeliverLoss,
        }

        /// <summary>
        /// The after-readback decision. <paramref name="laneEpoch"/> is the slot's epoch when this pose began,
        /// <paramref name="slotEpoch"/> its epoch now (a reset in between discards the pose).
        /// </summary>
        public static Outcome Decide(double captureTime, double lastDelivered, int laneEpoch, int slotEpoch,
            bool present, bool otherBusy, double otherCaptureTime)
        {
            if (laneEpoch != slotEpoch || IsStale(captureTime, lastDelivered)) return Outcome.Drop;
            if (present) return Outcome.DeliverPose;
            return HoldLoss(captureTime, otherBusy, otherCaptureTime) ? Outcome.HoldLoss : Outcome.DeliverLoss;
        }
    }
}

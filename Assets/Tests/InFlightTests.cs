using System.Collections.Generic;
using Kinetik.Tracking;
using NUnit.Framework;

namespace Kinetik.Tests
{
    /// <summary>Two poses in flight in play (round 8): the rules, without the GPU.</summary>
    public class InFlightTests
    {
        [Test]
        public void ParseFlag()
        {
            Assert.AreEqual(1, InFlight.Parse("1"));
            Assert.AreEqual(2, InFlight.Parse("2"));
            Assert.AreEqual(2, InFlight.Parse(null));
            Assert.AreEqual(2, InFlight.Parse("junk"));
        }

        [Test]
        public void TwoInPlay() => Assert.AreEqual(2, InFlight.Limit(2, 0, false));

        [Test]
        public void HeatDropsToOne()
        {
            Assert.AreEqual(2, InFlight.Limit(2, 1, false));
            Assert.AreEqual(1, InFlight.Limit(2, 2, false));
            Assert.AreEqual(1, InFlight.Limit(2, 3, false));
        }

        [Test]
        public void BenchmarkStaysAtOneMenusGetTwo()
        {
            Assert.AreEqual(1, InFlight.Limit(2, 0, true), "the benchmark times single poses");
            Assert.AreEqual(2, InFlight.Limit(2, 0, false), "menus run two in flight too (measured 2026-11-30)");
        }

        [Test]
        public void FlagOneWins() => Assert.AreEqual(1, InFlight.Limit(1, 0, false));

        [Test]
        public void FinderRunsAlone()
        {
            Assert.IsTrue(InFlight.CanSubmit(0, 2, false, false));
            Assert.IsFalse(InFlight.CanSubmit(1, 2, false, false), "no crop: wait for the pose in flight");
            Assert.IsFalse(InFlight.CanSubmit(0, 2, false, true), "the finder is already busy");
            Assert.IsTrue(InFlight.CanSubmit(1, 2, true, true), "with a crop the finder doesn't matter");
            Assert.IsFalse(InFlight.CanSubmit(2, 2, true, false));
            Assert.IsFalse(InFlight.CanSubmit(1, 1, true, false));
        }

        [Test]
        public void StaleResultDropped()
        {
            Assert.IsTrue(InFlight.IsStale(5.0, 5.1));
            Assert.IsTrue(InFlight.IsStale(5.0, 5.0), "equal times are stale");
            Assert.IsFalse(InFlight.IsStale(5.1, 5.0));
        }

        [Test]
        public void LossHeldOnlyForNewerLane()
        {
            Assert.IsTrue(InFlight.HoldLoss(5.0, true, 5.03));
            Assert.IsFalse(InFlight.HoldLoss(5.0, true, 4.97), "the other lane is older: this loss is the newest word");
            Assert.IsFalse(InFlight.HoldLoss(5.0, false, 5.03), "the other lane is idle");
        }

        [Test]
        public void LowestFreeLane()
        {
            Assert.AreEqual(0, InFlight.PickLane(false, false));
            Assert.AreEqual(0, InFlight.PickLane(false, true));
            Assert.AreEqual(1, InFlight.PickLane(true, false));
            Assert.AreEqual(-1, InFlight.PickLane(true, true));
        }

        [TestCase(2, 28, 31)]
        [TestCase(1, 14, 21)]
        public void SimulatedThirtyPerSecond(int limit, int min, int max)
        {
            const double frame = 1.0 / 30.0, latency = 0.040;
            var done = new double[2]; var cap = new double[2]; var busy = new bool[2];
            var delivered = new List<double>();
            double last = -1;
            for (int i = 0; i < 300; i++) // 10 s of camera frames
            {
                double now = i * frame;
                for (int l = 0; l < 2; l++)
                    if (busy[l] && done[l] <= now) { busy[l] = false; delivered.Add(cap[l]); Assert.IsFalse(InFlight.IsStale(cap[l], last)); last = cap[l]; }
                int count = (busy[0] ? 1 : 0) + (busy[1] ? 1 : 0);
                int lane = InFlight.PickLane(busy[0], busy[1]);
                if (lane >= 0 && InFlight.CanSubmit(count, limit, true, false)) { busy[lane] = true; cap[lane] = now; done[lane] = now + latency; }
            }
            Assert.That(delivered.Count / 10.0, Is.InRange(min, max));
            for (int i = 1; i < delivered.Count; i++) Assert.Greater(delivered[i], delivered[i - 1], "in order");
        }

        // ---- InFlight.Decide: the after-readback decision, as sequences of two lanes.
        static InFlight.Outcome D(double cap, double last, int laneEp, int slotEp, bool present, bool otherBusy = false, double otherCap = -1) =>
            InFlight.Decide(cap, last, laneEp, slotEp, present, otherBusy, otherCap);

        [Test]
        public void DecideLossHeldThenOtherLaneFoundRestoresCrop()
        {
            // A (t=1.0) finds nobody while B (t=1.033) is still running: held. B then finds the person: delivered.
            Assert.AreEqual(InFlight.Outcome.HoldLoss, D(1.0, -1, 0, 0, false, true, 1.033));
            Assert.AreEqual(InFlight.Outcome.DeliverPose, D(1.033, 1.0, 0, 0, true));
        }

        [Test]
        public void DecideLossDeliveredWhenNothingNewer()
        {
            Assert.AreEqual(InFlight.Outcome.DeliverLoss, D(1.0, -1, 0, 0, false, false, -1));
            Assert.AreEqual(InFlight.Outcome.DeliverLoss, D(1.033, -1, 0, 0, false, true, 1.0), "the other lane is older, not newer");
        }

        [Test]
        public void DecideSecondFinishesFirstThenFirstIsStale()
        {
            Assert.AreEqual(InFlight.Outcome.DeliverPose, D(1.033, 0.9, 0, 0, true, true, 1.0));
            Assert.AreEqual(InFlight.Outcome.Drop, D(1.0, 1.033, 0, 0, true), "A finishes after B: dropped");
            Assert.AreEqual(InFlight.Outcome.Drop, D(1.0, 1.033, 0, 0, false), "a stale loss is dropped too");
        }

        [Test]
        public void DecideResetBetweenLanesDiscardsOldResult()
        {
            Assert.AreEqual(InFlight.Outcome.Drop, D(1.0, -1, 0, 1, true));
            Assert.AreEqual(InFlight.Outcome.Drop, D(1.0, -1, 0, 1, false));
            Assert.AreEqual(InFlight.Outcome.DeliverPose, D(1.066, -1, 1, 1, true), "a pose begun after the reset counts");
        }

        [Test]
        public void LimitDropsMidFlightNothingSubmitsUntilIdle()
        {
            Assert.IsTrue(InFlight.CanSubmit(1, 2, true, false));
            Assert.IsFalse(InFlight.CanSubmit(2, 1, true, false), "both still running at limit 1");
            Assert.IsFalse(InFlight.CanSubmit(1, 1, true, false), "one still running at limit 1");
            Assert.IsTrue(InFlight.CanSubmit(0, 1, true, false));
        }

        [Test]
        public void FinderAfterRealLossRunsAlone()
        {
            Assert.IsFalse(InFlight.CanSubmit(1, 2, false, false), "no crop and a pose running: wait");
            Assert.IsTrue(InFlight.CanSubmit(0, 2, false, false));
            Assert.IsFalse(InFlight.CanSubmit(0, 2, false, true), "the finder is busy");
        }

        [Test]
        public void MissingLaneIsNeverPicked()
        {
            // PoseEstimator treats a lane that was never built as taken: lane 1 is picked only when lane 0 is busy and 1 is free.
            Assert.AreEqual(-1, InFlight.PickLane(true, true));
            Assert.AreEqual(0, InFlight.PickLane(false, true));
        }
    }
}

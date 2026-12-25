using Kasrat.Coach;
using Kinetik.Moves;
using Kinetik.Tracking;
using NUnit.Framework;
using UnityEngine;

namespace Kasrat.Tests
{
    /// <summary>The set around the exercise: finishing, pausing, what gets said, and the hands-free start.</summary>
    public class RunnerTests
    {
        [Test]
        public void ReachingTheTargetEndsTheSet()
        {
            var r = new SetRig("squat").Go();
            r.Demo(14); r.Stand(1f);
            Assert.IsTrue(r.run.Done);
            Assert.AreEqual(12, r.run.Good, "nothing counts after the set is done");
            Assert.AreEqual(1, r.Count(CoachKind.Done));
            Assert.AreEqual("set.done", r.said[r.said.Count - 1]);
            Assert.AreEqual(12 * 2.6, r.run.Seconds(r.t), 1.5);
        }

        [Test]
        public void PausingKeepsTheCountAndStopsTheClock()
        {
            var r = new SetRig("squat").Go();
            r.Demo(3); r.Stand(0.5f);
            double before = r.run.Seconds(r.t);
            r.run.Pause(r.t);
            r.Demo(2); r.Stand(1f);
            Assert.AreEqual(3, r.run.Good);
            r.run.Resume(r.t, 1.1f);
            Assert.AreEqual(before, r.run.Seconds(r.t), 0.05);
            r.Demo(2); r.Stand(0.5f);
            Assert.AreEqual(5, r.run.Good, r.Sum);
        }

        [Test]
        public void FiveCleanRepsArePraised()
        {
            var r = new SetRig("squat").Go();
            r.Demo(4); Assert.IsEmpty(r.said);
            r.Demo(1); r.Stand(0.5f);
            CollectionAssert.AreEqual(new[] { "praise.clean" }, r.said);
        }

        [Test]
        public void WithoutEverSeeingYouTheSetDoesntStart()
        {
            var run = new SetRunner(ExerciseList.Find("squat"));
            run.BeginLearning();
            Assert.IsFalse(run.Begin(1, 1.1f));
            Assert.IsFalse(run.Running);
        }

        [Test]
        public void TheSameLineIsNotRepeatedAndUrgentOnesInterrupt()
        {
            var q = new CoachQueue();
            Assert.IsTrue(q.Offer(0, "squat.lower", 1));
            Assert.IsFalse(q.Offer(2, "squat.lower", 1), "said 2 s ago");
            Assert.IsTrue(q.Offer(4.1, "squat.lower", 1));
            Assert.IsFalse(q.Offer(4.5, "squat.chest", 1), "one line at a time");
            Assert.IsTrue(q.Offer(4.6, "squat.knees", 3), "knees matter more");
            q.Tick(8); Assert.AreEqual("", q.Current);
            Assert.IsFalse(q.Offer(9, null, 9));
        }

        [Test]
        public void ARepNeedsRestFirstAndSurvivesNoGaps()
        {
            var c = new RepCounter(1f, 0.5f, 0.2f);
            double t = 0;
            RepCounter.Result Go(params float[] xs) { var last = RepCounter.Result.None; foreach (var x in xs) { t += 0.1; var q = c.Step(t, x); if (q != RepCounter.Result.None) last = q; } return last; }
            Assert.AreEqual(RepCounter.Result.None, Go(1f, 1f, 0.5f, 0f), "started halfway");
            Assert.AreEqual(RepCounter.Result.Good, Go(0.5f, 1f, 1f, 0.5f, 0f));
            Assert.AreEqual(RepCounter.Result.Partial, Go(0.5f, 0.7f, 0.5f, 0f));
            Assert.AreEqual(RepCounter.Result.None, Go(0.3f, 0.4f, 0.3f, 0f), "swaying");
            Go(0.5f, 1f); t += 1.0;
            Assert.AreEqual(RepCounter.Result.None, Go(1f, 0.5f, 0f), "a hole in the middle");
            Assert.AreNotEqual(RepCounter.Result.Good, Go(0f, 0.3f, 1.2f, 0.3f, 0f), "one glitchy frame");
        }

        // ---------------------------------------------------------------- hands-free start
        static bool Gate(string id, float aspect, float height, out SetupGate g, bool raise = true)
        {
            var r = new SetRig(id, 30f, aspect, height);
            g = new SetupGate(r.ex.Zone);
            g.Begin(r.b);
            var gate = g;
            float H = height;
            for (int i = 0; i < 30 * 8 && !gate.Done; i++)
            {
                bool up = raise && gate.Cue == "setup.raise";
                r.s.leftHand = up ? r.s.ShoulderPoint(true) + new Vector2(-0.02f, -0.28f) * H : (Vector2?)null;
                r.s.rightHand = up ? r.s.ShoulderPoint(false) + new Vector2(0.02f, -0.28f) * H : (Vector2?)null;
                r.t += 1.0 / 30; r.s.Make(r.t, r.f); r.b.Ingest(r.f);
                gate.Step(r.t + 0.05, r.b);
            }
            return gate.Done;
        }

        [TestCase("squat", 16f / 9f, 0.75f)]
        [TestCase("squat", 9f / 16f, 0.7f)]
        [TestCase("press", 16f / 9f, 0.78f)]
        [TestCase("press", 9f / 16f, 0.78f)]
        public void RaisingBothHandsStarts(string id, float aspect, float height) =>
            Assert.IsTrue(Gate(id, aspect, height, out var g), "stuck at " + g.Cue);

        [Test]
        public void StandingStillAloneNeverStarts()
        {
            Assert.IsFalse(Gate("squat", 16f / 9f, 0.75f, out var g, raise: false));
            Assert.AreEqual("setup.raise", g.Cue);
        }

        [Test]
        public void TooCloseAsksToStepBack()
        {
            Assert.IsFalse(Gate("squat", 16f / 9f, 1.3f, out var g));
            Assert.AreEqual("frame.back", g.Cue);
        }
    }
}

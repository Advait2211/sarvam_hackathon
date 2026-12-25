using System;
using System.Collections.Generic;
using Kinetik.Moves;
using Kinetik.Tracking;
using NUnit.Framework;
using UnityEngine;

namespace Kinetik.Tests
{
    /// <summary>
    /// Drives the body tracker with the synthetic person at 30 frames a second (a typical camera)
    /// and checks every move the games depend on.
    /// </summary>
    public class GestureTests
    {
        const float Fps = 30f;
        SyntheticBody s;
        BodyTracker b;
        PoseFrame f;
        double t;
        readonly List<SwingEvent> swings = new();
        readonly List<double> claps = new();
        readonly List<int> laneChanges = new();
        int crosses;

        [SetUp]
        public void SetUp()
        {
            s = new SyntheticBody { breathe = 0 };
            b = new BodyTracker();
            f = new PoseFrame();
            t = 100;
            swings.Clear(); claps.Clear(); laneChanges.Clear(); crosses = 0;
            b.Swung += e => swings.Add(e);
            b.Clapped += c => claps.Add(c);
            b.LaneChanged += l => laneChanges.Add(l);
            b.CrossedArms += () => crosses++;
            Run(1.0f);
            b.lanes.Calibrate(b.LaneX);
            b.vertical.Calibrate(b.ShoulderMid.y, b.HipMid.y);
        }

        /// <summary>Advance time, letting <paramref name="pose"/> change the person each frame (u = 0..1).</summary>
        void Run(float seconds, Action<float> pose = null)
        {
            int n = Mathf.RoundToInt(seconds * Fps);
            for (int i = 0; i < n; i++)
            {
                pose?.Invoke((i + 1f) / n);
                t += 1.0 / Fps;
                s.Make(t, f);
                f.readyTime = t + 0.05;
                b.Ingest(f);
            }
        }

        float Step => b.lanes.stepSW * b.SW;

        [Test]
        public void StandingStillDoesNothing()
        {
            Run(3f);
            Assert.AreEqual(0, b.lanes.Lane);
            Assert.IsFalse(b.vertical.Airborne);
            Assert.IsFalse(b.vertical.Ducking);
            Assert.IsEmpty(swings);
            Assert.IsEmpty(claps);
            Assert.AreEqual(0, crosses);
        }

        [Test]
        public void OneSideStepChangesLaneAndBack()
        {
            float x0 = s.centerX, step = Step;
            Run(0.3f, u => s.centerX = x0 + step * Mathf.SmoothStep(0, 1, u));
            Run(0.3f);
            Assert.AreEqual(1, b.lanes.Lane, "a step to the right");
            Run(0.3f, u => s.centerX = x0 + step * (1 - Mathf.SmoothStep(0, 1, u)));
            Run(0.3f);
            Assert.AreEqual(0, b.lanes.Lane, "and back to the middle");
            Run(0.3f, u => s.centerX = x0 - step * Mathf.SmoothStep(0, 1, u));
            Run(0.3f);
            Assert.AreEqual(-1, b.lanes.Lane, "a step to the left");
        }

        [Test]
        public void JoggingSwayNeverChangesLane()
        {
            // ±5 cm of sway at 2.5 Hz (shoulder width ~0.36 m) plus a small lean.
            float x0 = s.centerX, amp = b.SW * 0.14f;
            Run(4f, u => s.centerX = x0 + amp * Mathf.Sin(u * 4f * 2.5f * 2f * Mathf.PI) + b.SW * 0.12f);
            Assert.IsEmpty(laneChanges);
        }

        [Test]
        public void JumpIsAirborneAtThePeakOnly()
        {
            bool sawAir = false;
            Run(0.45f, u => { s.jump = 0.12f * Mathf.Sin(Mathf.PI * u); sawAir |= b.vertical.Airborne; });
            Assert.IsTrue(sawAir);
            Run(0.6f);
            Assert.IsFalse(b.vertical.Airborne, "landed");
        }

        [Test]
        public void SmallBounceIsNotAJump()
        {
            bool sawAir = false;
            Run(0.6f, u => { s.jump = 0.012f * Mathf.Sin(Mathf.PI * u); sawAir |= b.vertical.Airborne; });
            Assert.IsFalse(sawAir);
        }

        [Test]
        public void DuckIsDetected()
        {
            Run(0.35f, u => s.duck = u);
            Run(0.2f);
            Assert.IsTrue(b.vertical.Ducking);
            Run(0.35f, u => s.duck = 1 - u);
            Run(0.4f);
            Assert.IsFalse(b.vertical.Ducking);
        }

        [Test]
        public void OneArmSwingIsOneSwingTimedAtItsFastestPoint()
        {
            var a = s.ShoulderPoint(false) + new Vector2(0.12f, 0.26f);
            var c = s.ShoulderPoint(true) + new Vector2(-0.2f, -0.12f);
            s.rightHand = a; s.leftHand = a + new Vector2(0.03f, 0.02f);
            Run(0.5f);
            double start = t;
            Run(0.22f, u =>
            {
                float e = u * u * (3 - 2 * u);
                s.rightHand = Vector2.Lerp(a, c, e);
                s.leftHand = s.rightHand + new Vector2(0.03f, 0.02f);
            });
            Run(0.5f);
            Assert.AreEqual(1, swings.Count, "two hands on one bat report once");
            var sw = swings[0];
            Assert.That(sw.speed, Is.GreaterThan(4f));
            Assert.That(sw.t - start, Is.InRange(0.06, 0.2), "peak in the middle of the arc");
            Assert.That(sw.dir.y, Is.LessThan(-0.2f), "an upward swing reads as lofted");
        }

        [Test]
        public void ReachingSlowlyIsNotASwing()
        {
            var a = s.ShoulderPoint(false) + new Vector2(0.03f, 0.2f);
            var c = s.ShoulderPoint(false) + new Vector2(0.2f, -0.15f);
            Run(1.2f, u => s.rightHand = Vector2.Lerp(a, c, u));
            Assert.IsEmpty(swings);
        }

        [Test]
        public void ThreeClapsAreThreeClaps()
        {
            var mid = new Vector2(s.centerX, s.ShoulderPoint(true).y + 0.12f);
            for (int k = 0; k < 3; k++)
            {
                Run(0.35f, u => { s.leftHand = mid + new Vector2(-0.16f, 0); s.rightHand = mid + new Vector2(0.16f, 0); });
                Run(0.1f, u => { s.leftHand = mid + new Vector2(-0.01f, 0); s.rightHand = mid + new Vector2(0.01f, 0); });
            }
            Run(0.3f, u => { s.leftHand = mid + new Vector2(-0.16f, 0); s.rightHand = mid + new Vector2(0.16f, 0); });
            Assert.AreEqual(3, claps.Count);
        }

        [Test]
        public void CrossedArmsHeldPausesOnce()
        {
            var lShoulder = s.ShoulderPoint(true);
            var rShoulder = s.ShoulderPoint(false);
            Run(1.4f, u => { s.leftHand = rShoulder + new Vector2(0.02f, 0.06f); s.rightHand = lShoulder + new Vector2(-0.02f, 0.06f); });
            Assert.AreEqual(1, crosses);
        }

        [Test]
        public void HistoryAnswersLagCompensatedQuestions()
        {
            double before = t;
            Run(0.45f, u => s.jump = 0.12f * Mathf.Sin(Mathf.PI * u));
            double after = t;
            Run(0.5f);
            Assert.IsTrue(b.AnyBetween(before, after, x => x.airborne));
            Assert.IsFalse(b.AnyBetween(after + 0.3, t, x => x.airborne));
            Assert.That(b.SampleAt(before + 0.1).t, Is.LessThanOrEqualTo(before + 0.1));
        }

        [Test]
        public void FramingAsksYouToMoveIntoTheMiddle()
        {
            Assert.AreEqual(FrameStatus.Good, Framing.Evaluate(b, BodyZone.Full));
            Run(0.5f, u => s.centerX = s.aspect * 0.15f);
            Assert.AreEqual(FrameStatus.MoveRight, Framing.Evaluate(b, BodyZone.Upper));
            Run(2.5f, u => { s.centerX = s.aspect * 0.5f; s.height = 0.25f; });
            Assert.AreEqual(FrameStatus.StepCloser, Framing.Evaluate(b, BodyZone.Upper));
        }

        [Test]
        public void RecordingRoundTripsToTheSameMoves()
        {
            // Record a short session, replay it into a fresh tracker, get the same lanes and swings.
            var lines = new System.Text.StringBuilder();
            var rec = new BodyTracker();
            float x0 = s.centerX, step = Step;
            for (int i = 0; i < 30; i++)
            {
                s.centerX = x0 + step * Mathf.SmoothStep(0, 1, i / 9f);
                t += 1.0 / Fps;
                s.Make(t, f);
                lines.AppendLine(PoseRecording.ToLine(f));
            }
            var frames = PoseRecording.Parse(lines.ToString());
            Assert.AreEqual(30, frames.Count);
            rec.lanes.Calibrate(frames[0].P(J.LHip).x * 0.5f + frames[0].P(J.RHip).x * 0.5f);
            foreach (var fr in frames) rec.Ingest(fr);
            Assert.AreEqual(1, rec.lanes.Lane);
        }
    }
}

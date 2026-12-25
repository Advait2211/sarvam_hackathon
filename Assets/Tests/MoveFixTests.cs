using System;
using System.Collections.Generic;
using Kinetik.Moves;
using Kinetik.Tracking;
using NUnit.Framework;
using UnityEngine;

namespace Kinetik.Tests
{
    /// <summary>
    /// The moves that went wrong in the 2026-11-21 play session: leaning switched lanes, crossed
    /// arms never registered, and the bat swing was timed at the backlift.
    /// </summary>
    public class MoveFixTests
    {
        float fps = 30f;
        SyntheticBody s;
        BodyTracker b;
        PoseFrame f;
        double t;
        readonly List<int> laneChanges = new();
        readonly List<BatStroke> strokes = new();
        int crosses;
        readonly List<string> batRejects = new();
        /// <summary>Hand jitter (torso lengths, +-) added by <see cref="Grip"/>: real tracked wrists never sit still.</summary>
        float jitterT;
        readonly System.Random noise = new System.Random(7);

        [SetUp]
        public void SetUp()
        {
            fps = 30f;
            s = new SyntheticBody { breathe = 0 };
            b = new BodyTracker();
            f = new PoseFrame();
            t = 100;
            laneChanges.Clear(); strokes.Clear(); batRejects.Clear(); crosses = 0; jitterT = 0f;
            b.LaneChanged += l => laneChanges.Add(l);
            b.BatStruck += k => strokes.Add(k);
            b.CrossedArms += () => crosses++;
            Run(1.0f);
            b.lanes.Calibrate(b.LaneX);
            b.vertical.Calibrate(b.ShoulderMid.y, b.HipMid.y);
        }

        void Run(float seconds, Action<float> pose = null)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(seconds * fps));
            for (int i = 0; i < n; i++)
            {
                pose?.Invoke((i + 1f) / n);
                t += 1.0 / fps;
                s.Make(t, f);
                f.readyTime = t + 0.05;
                b.Ingest(f);
                if (b.bat.LastReject != null) batRejects.Add(b.bat.LastReject);
            }
        }

        float Step => b.lanes.stepSW * b.SW;

        // ------------------------------------------------------------------ lanes

        [Test]
        public void LeaningWithoutSteppingKeepsTheLane()
        {
            // The log's leans moved the shoulders 1.1–1.3 shoulder widths while the hips stayed.
            float lean = 1.3f * s.ShoulderWidth;
            Run(0.3f, u => s.lean = lean * Mathf.SmoothStep(0, 1, u));
            Run(0.8f);
            Run(0.3f, u => s.lean = -lean * Mathf.SmoothStep(0, 1, u));
            Run(0.8f);
            Assert.IsEmpty(laneChanges);
        }

        [Test]
        public void SteppingStillChangesLane()
        {
            float x0 = s.centerX, step = Step;
            Run(0.3f, u => s.centerX = x0 + step * Mathf.SmoothStep(0, 1, u));
            Run(0.3f);
            Assert.AreEqual(new[] { 1 }, laneChanges.ToArray());
        }

        [Test]
        public void NoSwitchForAMomentAfterTrackingComesBack()
        {
            float step = Step;
            t += 0.8; // nobody seen for 0.8 s, and the person has moved a full lane meanwhile
            s.centerX += step;
            Run(0.25f);
            Assert.IsEmpty(laneChanges, "the first poses after a comeback never switch");
            Run(0.3f);
            Assert.AreEqual(new[] { 1 }, laneChanges.ToArray(), "a real new position still counts once settled");
        }

        [Test]
        public void SlowDriftFromBetweenLanesDoesNotSwitch()
        {
            // 01:26 in the log: standing a third of the way to the next lane, then shuffling over a second.
            float x0 = s.centerX, step = Step;
            Run(0.4f, u => s.centerX = x0 - 0.3f * step * u);
            Run(3.5f);
            Run(1.2f, u => s.centerX = x0 - 0.3f * step - 0.4f * step * u);
            Run(0.5f);
            Assert.IsEmpty(laneChanges);
        }

        // ------------------------------------------------------------------ crossed arms

        [Test]
        public void CrossLikeTheLogPausesOnce()
        {
            // Measured: wrists 0.10–0.25 SW past the middle, 0.04–0.17 T below the shoulders.
            float sw = s.ShoulderWidth, torso = s.TorsoLength, mid = s.centerX, sy = s.ShoulderPoint(true).y;
            Run(1.4f, u =>
            {
                s.leftHand = new Vector2(mid + 0.15f * sw, sy + 0.12f * torso);
                s.rightHand = new Vector2(mid - 0.2f * sw, sy + 0.08f * torso);
            });
            Assert.AreEqual(1, crosses);
        }

        [Test]
        public void ARealCrossFiresAtOneSecondNotBefore()
        {
            float sw = s.ShoulderWidth, torso = s.TorsoLength, mid = s.centerX, sy = s.ShoulderPoint(true).y;
            double fired = -1;
            b.CrossedArms += () => fired = t;
            void Cross(float u)
            {
                s.leftHand = new Vector2(mid + 0.15f * sw, sy + 0.12f * torso);
                s.rightHand = new Vector2(mid - 0.2f * sw, sy + 0.08f * torso);
            }
            double start = t;
            Run(0.3f, Cross);
            Assert.IsTrue(b.CrossedNow(), "the cross is seen");
            Run(0.6f, Cross); // 0.9 s of cross in total
            Assert.AreEqual(0, crosses, "0.9 s is too short");
            Run(0.5f, Cross);
            Assert.AreEqual(1, crosses);
            Assert.GreaterOrEqual(fired - start, 0.99, "held at least a second");
        }

        [Test]
        public void PointingAcrossTheBodyAtShoulderHeightNeverPauses()
        {
            // The right hand reaches across the chest at shoulder height (a menu pointer); the left rests in front.
            // The wrists swap and sit near the middle, but the forearms don't meet.
            float sw = s.ShoulderWidth, torso = s.TorsoLength, mid = s.centerX, sy = s.ShoulderPoint(true).y;
            Run(2.0f, u =>
            {
                s.leftHand = new Vector2(mid - 0.02f, sy + 0.45f * torso);
                s.rightHand = new Vector2(mid - 0.10f, sy + 0.02f);
            });
            Assert.IsTrue(b.CrossedPose(), "the old position rule would count it");
            Assert.IsFalse(b.ForearmsCross());
            Assert.IsFalse(b.CrossedNow());
            Assert.AreEqual(0, crosses);
        }

        [Test]
        public void ForearmSegmentsCrossMath()
        {
            Assert.IsTrue(BodyTracker.SegmentsCross(new Vector2(0, 0), new Vector2(2, 2), new Vector2(0, 2), new Vector2(2, 0)));
            Assert.IsFalse(BodyTracker.SegmentsCross(new Vector2(0, 0), new Vector2(1, 1), new Vector2(0, 2), new Vector2(2, 2)));
        }

        [Test]
        public void BattingGripNeverPauses()
        {
            // Hands together on a bat by the back hip (the wrists swap here too).
            var grip = s.ShoulderPoint(false) + new Vector2(0.1f, 0.2f);
            Run(1.6f, u => { s.leftHand = grip + new Vector2(0.015f, 0.01f); s.rightHand = grip; });
            Assert.AreEqual(0, crosses);
        }

        [Test]
        public void HoldForgivesAShortDropout()
        {
            var h = new HoldGesture(0.6f, 0.25f);
            int fired = 0;
            for (int i = 0; i < 30; i++)
            {
                bool on = i != 8; // one wobbly frame in the middle of the hold
                if (h.Update(i / 30.0, on)) fired++;
            }
            Assert.AreEqual(1, fired);
            var strict = new HoldGesture(0.6f, 0.25f);
            fired = 0;
            for (int i = 0; i < 30; i++) if (strict.Update(i / 30.0, i < 8 || i > 18)) fired++; // a 0.35 s break restarts it
            Assert.AreEqual(0, fired);
        }

        // ------------------------------------------------------------------ bat swing

        /// <summary>Hands move calmly from the sides onto the bat, then settle.</summary>
        void TakeStance(Vector2 stance)
        {
            Vector2 l0 = b.P(J.LWrist), r0 = b.P(J.RWrist);
            Run(0.8f, u =>
            {
                s.rightHand = Vector2.Lerp(r0, stance, u);
                s.leftHand = Vector2.Lerp(l0, stance + new Vector2(-0.02f, 0.03f), u);
            });
            Run(0.4f);
            strokes.Clear();
        }

        /// <summary>
        /// A straight drive: stance by the back hip, backlift up to the shoulder (fast, upward),
        /// a pause, then one U-shaped sweep down through the bottom (contact) and up into the
        /// follow-through. Returns the capture time of the bottom of the sweep.
        /// </summary>
        /// <summary>Both hands on the bat at <paramref name="p"/>, with this test's jitter.</summary>
        void Grip(Vector2 p)
        {
            Vector2 Jit() => jitterT <= 0f ? Vector2.zero : new Vector2((float)noise.NextDouble() * 2f - 1f, (float)noise.NextDouble() * 2f - 1f) * (jitterT * b.T);
            s.rightHand = p + Jit(); s.leftHand = p + new Vector2(-0.02f, 0.03f) + Jit();
        }

        double Drive(float sweepSeconds = 0.4f, float tail = 0.5f)
        {
            var sh = s.ShoulderPoint(false);
            var stance = sh + new Vector2(0.06f, 0.2f);
            var top = sh + new Vector2(0.12f, -0.05f);
            float xEnd = sh.x - 0.2f, yTop = top.y, yBottom = sh.y + 0.22f;
            TakeStance(stance);
            Run(0.35f, u => Grip(Vector2.Lerp(stance, top, Mathf.SmoothStep(0, 1, u))));
            Run(0.12f, u => Grip(top));
            double start = t;
            Run(sweepSeconds, u =>
            {
                float x = Mathf.Lerp(top.x, xEnd, u);
                float y = yBottom - (yBottom - yTop) * (2f * u - 1f) * (2f * u - 1f);
                Grip(new Vector2(x, y));
            });
            if (tail > 0f) Run(tail);
            return start + sweepSeconds * 0.5;
        }

        [Test]
        public void DriveIsOneStrokeTimedAtTheBottomNotTheBacklift()
        {
            double contact = Drive();
            Assert.AreEqual(1, strokes.Count, "the backlift and the follow-through are not strokes");
            Assert.That(strokes[0].t - contact, Is.InRange(-0.025, 0.025), "timed at the bottom of the arc");
            Assert.AreEqual("lowest-point", strokes[0].how);
            Assert.AreEqual("both", strokes[0].hands);
        }

        [Test]
        public void DriveAtTenPosesASecondIsStillTimedClose()
        {
            fps = 10f; // the Mac's real rate in the 2026-11-21 log
            double contact = Drive();
            Assert.AreEqual(1, strokes.Count);
            Assert.That(strokes[0].t - contact, Is.InRange(-0.07, 0.07));
        }

        /// <summary>A second down-and-up sweep straight after the first, from where the follow-through ended.</summary>
        void Sweep(float seconds, float peakDrop = 0.27f)
        {
            var sh = s.ShoulderPoint(false);
            var origin = s.rightHand ?? (sh + new Vector2(0.0f, -0.05f));
            float yTop = origin.y;
            Run(seconds, u => Grip(new Vector2(origin.x + 0.1f * u, yTop + peakDrop * (1f - (2f * u - 1f) * (2f * u - 1f)))));
        }

        [Test]
        public void ASlowerRecoveryStrokeSoonAfterTheSwingIsIgnored()
        {
            Drive(0.4f, 0f);    // contact, and the follow-through just ended
            Run(0.2f);          // (the swing's refractory time is 0.35 s)
            Sweep(0.7f);        // the hands drop again about 0.55 s after contact, slower: a recovery, not a second ball
            Run(0.5f);
            Assert.AreEqual(1, strokes.Count, "one swing");
            Assert.Contains("recovery", batRejects);
        }

        [Test]
        public void ASecondHardSwingInsideTheRecoveryWindowCounts()
        {
            double first = Drive(0.4f, 0f);
            Run(0.2f);
            Sweep(0.4f);        // as fast as the first, about 0.6 s later (inside 0.9 s)
            Run(0.5f);
            Assert.AreEqual(2, strokes.Count, "an equally hard swing is not a recovery");
            Assert.Less(strokes[1].t - first, 0.9);
            CollectionAssert.DoesNotContain(batRejects, "recovery");
        }

        [Test]
        public void ContactAboveTheShouldersIsIgnored()
        {
            var sh = s.ShoulderPoint(false);
            var stance = sh + new Vector2(0.06f, 0.2f);
            var high = sh + new Vector2(0.12f, -0.2f);
            TakeStance(stance);
            Run(0.4f, u => Grip(Vector2.Lerp(stance, high, Mathf.SmoothStep(0, 1, u))));
            Run(0.3f, u => Grip(high));
            // A quick scoop at head height that never gets below the shoulders.
            Run(0.35f, u => Grip(high + new Vector2(-0.25f * u, 0.12f * (1f - (2f * u - 1f) * (2f * u - 1f)))));
            Run(0.6f);
            Assert.IsEmpty(strokes);
            Assert.Contains("high", batRejects);
        }

        [Test]
        public void ASecondHardSwingAWhileLaterCounts()
        {
            Drive();            // (Drive retakes the stance and clears the strokes, so the second swing is a Sweep)
            Run(0.6f);
            double second = t + 0.2;
            Sweep(0.4f);
            Run(0.5f);
            Assert.AreEqual(2, strokes.Count, "the second swing is not a recovery");
            Assert.That(strokes[1].t - second, Is.InRange(-0.03, 0.03));
        }

        [Test]
        public void AFasterSwingInsideTheWindowAfterASlowOneCounts()
        {
            double slow = Drive(0.7f, 0f);
            Run(0.15f);
            Sweep(0.38f);
            Run(0.5f);
            Assert.AreEqual(2, strokes.Count, "a quicker swing than the last is never a recovery");
            Assert.Less(strokes[1].t - slow, 0.9);
            Assert.Greater(strokes[1].speed, strokes[0].speed);
        }

        [Test]
        public void TheSameJitteredDriveIsTheSameAt21And30PosesASecond()
        {
            // Round 8: speed is a move over ~48 ms and a stroke starts after ~45 ms of speed, so jitter reads the same at either rate.
            var counts = new List<int>();
            var contacts = new List<double>();
            foreach (float rate in new[] { 21f, 30f })
            {
                SetUp();
                fps = rate;
                jitterT = 0.008f;
                double contact = Drive();
                counts.Add(strokes.Count);
                if (strokes.Count > 0) contacts.Add(strokes[0].t - contact);
            }
            Assert.AreEqual(new List<int> { 1, 1 }, counts, "one stroke at either rate");
            Assert.That(contacts[0] - contacts[1], Is.InRange(-0.048, 0.048), $"contact within a sample: {contacts[0] * 1000:F0} vs {contacts[1] * 1000:F0} ms");
        }

        [Test]
        public void HandsWithJitterNeverStartAStrokeAtEitherRate()
        {
            foreach (float rate in new[] { 21f, 30f })
            {
                SetUp();
                fps = rate;
                jitterT = 0.01f;
                var stance = s.ShoulderPoint(false) + new Vector2(0.06f, 0.2f);
                TakeStance(stance);
                Run(4f, u => Grip(stance));
                Assert.IsEmpty(strokes, $"jitter alone at {rate}/s");
            }
        }

        [Test]
        public void BackliftAloneIsNotAStroke()
        {
            var sh = s.ShoulderPoint(false);
            var stance = sh + new Vector2(0.06f, 0.2f);
            var top = sh + new Vector2(0.12f, -0.08f);
            TakeStance(stance);
            Run(0.2f, u => { var p = Vector2.Lerp(stance, top, u); s.rightHand = p; s.leftHand = p + new Vector2(-0.02f, 0.03f); });
            Run(0.8f);
            Assert.IsEmpty(strokes);
        }
    }
}

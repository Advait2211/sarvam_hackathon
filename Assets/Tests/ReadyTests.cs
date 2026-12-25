using Kinetik.Moves;
using Kinetik.Tracking;
using NUnit.Framework;
using UnityEngine;

namespace Kinetik.Tests
{
    /// <summary>Set up (round 8): hands down then up for 1 s, the quiet measurement, the count's drift rules and the arm override.</summary>
    public class ReadyTests
    {
        const float fps = 30f;
        SyntheticBody s;
        BodyTracker b;
        PoseFrame f;
        double t;

        [SetUp]
        public void SetUp()
        {
            s = new SyntheticBody { breathe = 0 };
            b = new BodyTracker();
            f = new PoseFrame();
            t = 100;
            Run(1.0f);
        }

        void Run(float seconds, System.Action<float> pose = null, System.Action<double> each = null)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(seconds * fps));
            for (int i = 0; i < n; i++)
            {
                pose?.Invoke((i + 1f) / n);
                t += 1.0 / fps;
                s.Make(t, f);
                f.readyTime = t + 0.05;
                b.Ingest(f);
                each?.Invoke(t);
            }
        }

        /// <summary>Run with the start rules fed every frame (hands rule only: allGreen false keeps the quiet window out of it).</summary>
        void RunFed(float seconds, System.Action<float> pose = null) => Run(seconds, pose, tt => b.profile.Feed(tt, SetupView.From(b), true));

        [Test]
        public void HandsUpNeedsBothWristsHigh()
        {
            var p = b.profile;
            p.BeginGetReady();
            RunFed(0.4f); // hands seen down first
            Assert.IsTrue(p.HandsDownSeen);
            float up = s.ShoulderPoint(true).y - 0.45f * s.height;
            // One hand up for 1.5 seconds: no.
            RunFed(1.5f, _ => s.leftHand = new Vector2(s.ShoulderPoint(true).x, up));
            Assert.IsFalse(p.HandsUpDone);
            // Both up, but only 0.4 s: no.
            RunFed(0.4f, _ => s.rightHand = new Vector2(s.ShoulderPoint(false).x, up));
            Assert.IsFalse(p.HandsUpDone);
            RunFed(1.0f);
            Assert.IsTrue(p.HandsUpDone);
        }

        [Test]
        public void HandsAlreadyUpAtTheStartNeverCount()
        {
            var p = b.profile;
            float up = s.ShoulderPoint(true).y - 0.45f * s.height;
            void Both(float _) { s.leftHand = new Vector2(s.ShoulderPoint(true).x, up); s.rightHand = new Vector2(s.ShoulderPoint(false).x, up); }
            Run(0.5f, Both); // pointing at the menu: hands already high when Set up begins
            p.BeginGetReady();
            RunFed(3.0f, Both);
            Assert.IsFalse(p.HandsDownSeen);
            Assert.IsFalse(p.HandsUpDone);
            Assert.AreEqual(0f, p.HoldProgress01);
            // Down for a moment, then up: now it counts.
            RunFed(0.4f, _ => { s.leftHand = null; s.rightHand = null; });
            Assert.IsTrue(p.HandsDownSeen);
            RunFed(1.5f, Both);
            Assert.IsTrue(p.HandsUpDone);
        }

        SetupView Rest() => SetupView.From(b);

        static SetupView HandsUpView(SetupView v)
        {
            float y = v.nose.y - 0.4f * v.t;
            v.lWrist.y = y; v.rWrist.y = y; v.lElbow.y = y + 0.1f; v.rElbow.y = y + 0.1f;
            return v;
        }

        [Test]
        public void FeedHoldIsExactlyOneSecond()
        {
            var p = b.profile; p.BeginGetReady();
            var down = Rest(); var up = HandsUpView(down);
            double tt = 0;
            for (int i = 0; i < 12; i++) { tt += 1.0 / fps; p.Feed(tt, down, false); } // 0.4 s down
            Assert.IsTrue(p.HandsDownSeen);
            double t0 = tt + 1.0 / fps;
            while (tt < t0 + 0.9 - 1e-6) { tt += 1.0 / fps; p.Feed(tt, up, false); }
            Assert.IsFalse(p.HandsUpDone, "0.9 s hold must not finish");
            Assert.Greater(p.HoldProgress01, 0.8f);
            while (tt < t0 + 1.0 - 1e-6) { tt += 1.0 / fps; p.Feed(tt, up, false); }
            Assert.IsTrue(p.HandsUpDone, "1.0 s hold finishes");
        }

        [Test]
        public void FeedHandsAlreadyUpNeverCount()
        {
            var p = b.profile; p.BeginGetReady();
            var up = HandsUpView(Rest());
            double tt = 0;
            for (int i = 0; i < 150; i++) { tt += 1.0 / fps; p.Feed(tt, up, false); }
            Assert.IsFalse(p.HandsDownSeen);
            Assert.IsFalse(p.HandsUpDone);
        }

        [Test]
        public void HiddenWristCountsAsDownOnlyWithItsElbowBelowTheShoulder()
        {
            var v = Rest();
            v.lWristV = false;
            Assert.IsTrue(BodyProfile.HandsLow(v), "elbow seen below the shoulder");
            v.lElbowV = false;
            Assert.IsFalse(BodyProfile.HandsLow(v));
        }

        [Test]
        public void MeasurementSurvivesTheHandsBeingRaised()
        {
            var p = b.profile; p.BeginGetReady();
            var down = Rest(); var up = HandsUpView(down);
            double tt = 0;
            for (int i = 0; i < 75; i++) { tt += 1.0 / fps; p.Feed(tt, down, true); } // 2.5 s quiet, hands down
            for (int i = 0; i < 60; i++) { tt += 1.0 / fps; p.Feed(tt, up, true); }  // then the hands go up
            Assert.IsTrue(p.HandsDownSeen);
            var r = p.TakeMeasurement();
            Assert.IsTrue(r.Valid);
            Assert.AreEqual("steady", r.source);
            Assert.AreEqual(down.rawSW, r.m.sw, 1e-4f);
            Assert.AreEqual(down.shoulderMid.y, r.m.shoulderY, 1e-4f);
            Assert.Greater(r.ageMs, 1500f, "the window is older than the raised hands");
            Assert.LessOrEqual(r.spreadSW, BodyProfile.MaxSpread);
        }

        [Test]
        public void NeverSteadyUsesTheMedianAndSaysLoose()
        {
            var p = b.profile; p.BeginGetReady();
            var v = Rest();
            double tt = 0;
            for (int i = 0; i < 75; i++) { tt += 1.0 / fps; var w = v; w.rawSW *= i % 2 == 0 ? 1.12f : 0.88f; p.Feed(tt, w, true); }
            var r = p.TakeMeasurement();
            Assert.IsTrue(r.Valid);
            Assert.AreEqual("loose", r.source);
            Assert.Greater(r.spreadSW, BodyProfile.MaxSpread);
            Assert.AreEqual(v.rawSW, r.m.sw, v.rawSW * 0.13f);
        }

        [Test]
        public void NothingQuietGivesNoMeasurement()
        {
            var p = b.profile; p.BeginGetReady();
            var v = Rest();
            for (int i = 0; i < 30; i++) p.Feed(1 + i / fps, v, false);
            Assert.IsFalse(p.TakeMeasurement().Valid);
        }

        // ------------------------------------------------------------------ count drift

        /// <summary>Feed <paramref name="v"/> from t0+from to t0+to; returns the first time (since t0) the count wants a restart, or -1.</summary>
        double Drift(ref CountDrift d, double t0, SetupView v, float from, float to)
        {
            for (float x = from; x < to - 1e-4f; x += 1f / fps)
                if (d.Update(t0 + x, v)) return x;
            return -1;
        }

        /// <summary>A count that began at 0 and has had 0.55 s of <paramref name="v"/>: the baseline is taken from it.</summary>
        CountDrift Started(SetupView v, BodyZone zone)
        {
            var d = new CountDrift(); d.Begin(0, zone);
            Assert.AreEqual(-1.0, Drift(ref d, 0, v, 0f, 0.55f));
            return d;
        }

        [Test]
        public void LoweringTheArmsDoesNotRestartTheCount()
        {
            var v = Rest(); var d = Started(v, BodyZone.Upper);
            // The shoulders shrink 8 % and sink a little as the arms come down.
            var lowered = v; lowered.t *= 0.92f; lowered.sw *= 0.92f;
            lowered.shoulderMid.y += 0.2f * v.t; lowered.lShoulder.y = lowered.rShoulder.y = lowered.shoulderMid.y;
            Assert.AreEqual(-1.0, Drift(ref d, 0, lowered, 0.55f, 4f));
        }

        [Test]
        public void SideStepHeldForHalfASecondRestarts()
        {
            var v = Rest(); var d = Started(v, BodyZone.Upper);
            var moved = v; moved.hipMid.x += 0.8f * v.sw; moved.shoulderMid.x += 0.8f * v.sw;
            Assert.AreEqual(-1.0, Drift(ref d, 0, moved, 0.55f, 1.0f));
            double at = Drift(ref d, 0, moved, 1.0f, 2f);
            Assert.GreaterOrEqual(at, 1.05 - 1e-3);
            Assert.AreEqual(DriftReason.Moved, d.Reason);
            Assert.AreEqual(0.8f, d.Value, 0.01f);
            Assert.AreEqual(CountDrift.MoveSW, d.Limit);
        }

        [Test]
        public void ShorterThanHalfASecondDoesNotRestart()
        {
            var v = Rest(); var d = Started(v, BodyZone.Upper);
            var moved = v; moved.hipMid.x += 1.0f * v.sw;
            Assert.AreEqual(-1.0, Drift(ref d, 0, moved, 0.55f, 0.95f), "0.4 s is too short");
            Assert.AreEqual(-1.0, Drift(ref d, 0, v, 0.95f, 2.5f));
        }

        [Test]
        public void StaleMeasurementDoesNotRestartTheCount()
        {
            // 2026-11-29 22:29: a 12 s old measurement (T 0.33) was 27 % off the live body (T 0.42) and restarted the count 1 s in.
            var live = Rest(); live.t *= 1.27f; live.sw *= 1.27f;
            var d = Started(live, BodyZone.Upper);   // the baseline is the live body, not any measurement
            Assert.AreEqual(-1.0, Drift(ref d, 0, live, 0.55f, 4f));
            Assert.AreEqual(DriftReason.None, d.Reason);
        }

        [Test]
        public void LeavingViewOrLosingAPartRestarts()
        {
            var v = Rest(); var d = Started(v, BodyZone.Upper);
            var gone = v; gone.present = false;
            Assert.Greater(Drift(ref d, 0, gone, 0.6f, 3f), 0);
            Assert.AreEqual(DriftReason.Gone, d.Reason);
            d = Started(v, BodyZone.Upper);
            var noHips = v; noHips.lHipV = false;
            Assert.Greater(Drift(ref d, 0, noHips, 0.6f, 3f), 0);
            Assert.AreEqual(DriftReason.PartLost, d.Reason);
            // Upper never needs feet; Full does.
            d = Started(v, BodyZone.Upper);
            var noFeet = v; noFeet.lAnkleV = false;
            Assert.AreEqual(-1.0, Drift(ref d, 0, noFeet, 0.6f, 3f));
            d = Started(v, BodyZone.Full);
            Assert.Greater(Drift(ref d, 0, noFeet, 0.6f, 3f), 0);
        }

        [Test]
        public void HandsDownIsWristsBelowTheShoulders()
        {
            Assert.IsTrue(b.profile.HandsDown(b));
            s.leftHand = new Vector2(s.ShoulderPoint(true).x, s.ShoulderPoint(true).y - 0.3f * s.height);
            Run(0.5f);
            Assert.IsFalse(b.profile.HandsDown(b));
        }

        [Test]
        public void ArmOverrideComesFromHandsUpSamples()
        {
            var p = b.profile;
            Assert.AreNotEqual("hands_up", p.ArmSource);
            p.BeginGetReady();
            RunFed(0.4f); // hands seen down first
            float up = s.ShoulderPoint(true).y - 0.5f * s.height;
            RunFed(1.6f, _ => { s.leftHand = new Vector2(s.ShoulderPoint(true).x, up); s.rightHand = new Vector2(s.ShoulderPoint(false).x, up); });
            p.EndStart();
            Assert.AreEqual("hands_up", p.ArmSource);
            // The synthetic arm is 0.32 of the height; the shoulder width is 0.21 of it.
            float expect = Mathf.Clamp(0.32f / 0.21f, 1.2f, 2.2f);
            Assert.AreEqual(expect, p.ArmPerSW, 0.25f);
            // A new Get Ready forgets it.
            p.BeginGetReady();
            Assert.AreNotEqual("hands_up", p.ArmSource);
        }
    }
}

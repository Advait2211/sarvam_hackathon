using System.Collections.Generic;
using Kinetik.Moves;
using Kinetik.Tracking;
using NUnit.Framework;
using UnityEngine;

namespace Kinetik.Tests
{
    /// <summary>Round 8: poses arrive ~30 a second instead of ~21; the detectors must behave the same.</summary>
    public class MoveRateTests
    {
        SyntheticBody s;
        BodyTracker b;
        PoseFrame f;
        double t;
        float fps;
        readonly List<BatStroke> strokes = new();
        bool jumped;

        void Start(float rate)
        {
            fps = rate;
            s = new SyntheticBody { breathe = 0 };
            b = new BodyTracker();
            f = new PoseFrame();
            t = 100;
            strokes.Clear(); jumped = false;
            b.BatStruck += k => strokes.Add(k);
            Run(1.0f);
            b.lanes.Calibrate(b.LaneX);
            b.vertical.Calibrate(b.ShoulderMid.y, b.HipMid.y);
        }

        void Run(float seconds, System.Action<float> pose = null)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(seconds * fps));
            for (int i = 0; i < n; i++)
            {
                pose?.Invoke((i + 1f) / n);
                t += 1.0 / fps;
                s.Make(t, f);
                f.readyTime = t + 0.05;
                b.Ingest(f);
                jumped |= b.vertical.Airborne;
            }
        }

        [TestCase(21)]
        [TestCase(30)]
        public void DriveIsOneStrokeAtBothRates(int rate)
        {
            Start(rate);
            var sh = s.ShoulderPoint(false);
            var stance = sh + new Vector2(0.06f, 0.2f);
            var top = sh + new Vector2(0.12f, -0.05f);
            float xEnd = sh.x - 0.2f, yTop = top.y, yBottom = sh.y + 0.22f;
            void Grip(Vector2 p) { s.rightHand = p; s.leftHand = p + new Vector2(-0.02f, 0.03f); }
            Vector2 l0 = b.P(J.LWrist), r0 = b.P(J.RWrist);
            Run(0.8f, u => { s.rightHand = Vector2.Lerp(r0, stance, u); s.leftHand = Vector2.Lerp(l0, stance + new Vector2(-0.02f, 0.03f), u); });
            Run(0.4f);
            strokes.Clear();
            Run(0.35f, u => Grip(Vector2.Lerp(stance, top, Mathf.SmoothStep(0, 1, u))));
            Run(0.12f, u => Grip(top));
            Run(0.4f, u =>
            {
                float y = yBottom - (yBottom - yTop) * (2f * u - 1f) * (2f * u - 1f);
                Grip(new Vector2(Mathf.Lerp(top.x, xEnd, u), y));
            });
            Run(0.5f);
            Assert.AreEqual(1, strokes.Count);
        }

        [TestCase(21)]
        [TestCase(30)]
        public void StillHandsWithJitterNeverStrokeOrJump(int rate)
        {
            Start(rate);
            var rng = new System.Random(7);
            float J() => ((float)rng.NextDouble() - 0.5f) * 0.006f;
            var sh = s.ShoulderPoint(false);
            var grip = sh + new Vector2(0.06f, 0.2f);
            Run(0.5f, u => { s.rightHand = grip; s.leftHand = grip + new Vector2(-0.02f, 0.03f); });
            strokes.Clear(); jumped = false;
            Run(20f, u => { s.rightHand = grip + new Vector2(J(), J()); s.leftHand = grip + new Vector2(-0.02f + J(), 0.03f + J()); });
            Assert.IsEmpty(strokes);
            Assert.IsFalse(jumped);
        }

        [Test]
        public void TimeBasedSmoothingMatchesTheOldFactorAt48Ms()
        {
            foreach (float a in new[] { 0.02f, 0.1f, 0.5f, 0.6f })
            {
                Assert.AreEqual(a, Ema.Rate(a, 0.048f), 1e-5f);
                float old = 0f, now = 0f;
                for (int i = 0; i < 20; i++) { old = Mathf.Lerp(old, 1f, a); now = Mathf.Lerp(now, 1f, Ema.Rate(a, 0.048f)); }
                Assert.AreEqual(old, now, 1e-5f);
                // Two half-steps blend as one full step: the rate no longer depends on how often samples come.
                float two = Mathf.Lerp(Mathf.Lerp(0f, 1f, Ema.Rate(a, 0.024f)), 1f, Ema.Rate(a, 0.024f));
                Assert.AreEqual(Ema.Rate(a, 0.048f), two, 1e-5f);
            }
            Assert.AreEqual(0.5f * 0.5f, Ema.Decay(0.5f, 0.096f), 1e-5f);
            Assert.AreEqual(0.6f, Ema.Rate(0.6f, 0f), 1e-6f, "an unknown step counts as the tuned one");
        }
    }
}

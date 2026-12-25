using Kinetik.Moves;
using Kinetik.Tracking;
using NUnit.Framework;
using UnityEngine;

namespace Kinetik.Tests
{
    /// <summary>The set-up check (round 7): ticks, hints in priority order, Upper and Full zones.</summary>
    public class SetupCheckTests
    {
        /// <summary>Stand the synthetic person with <paramref name="pose"/>, let the tracker settle, and read the view.</summary>
        static SetupView View(System.Action<SyntheticBody> pose = null, System.Action<PoseFrame> after = null)
        {
            var s = new SyntheticBody { breathe = 0 };
            pose?.Invoke(s);
            var b = new BodyTracker(); var f = new PoseFrame();
            double t = 100;
            for (int i = 0; i < 30; i++)
            {
                t += 1.0 / 30; s.Make(t, f); after?.Invoke(f); f.readyTime = t + 0.05; b.Ingest(f);
            }
            return SetupView.From(b);
        }

        [Test]
        public void StandingFullBodyIsGreenForFull()
        {
            var c = Framing.Check(View(), BodyZone.Full, false);
            Assert.IsTrue(c.allGreen, c.hint);
            Assert.IsTrue(c.you && c.head && c.shoulders && c.hips && c.kneesFeet && c.centred);
            Assert.AreEqual(HintKind.Good, c.kind);
            Assert.AreEqual("Raise both hands to start", c.hint);
            Assert.AreEqual(0.5f, c.cx, 0.02f);
            Assert.Greater(c.topMargin, c.roomNeeded);
            Assert.Greater(c.bottomMargin, 0f);
        }

        [Test]
        public void StandingIsGreenForUpper()
        {
            var c = Framing.Check(View(), BodyZone.Upper, false);
            Assert.IsTrue(c.allGreen, c.hint);
            Assert.IsTrue(c.kneesFeet, "not needed for Upper, so never a blocker");
        }

        [Test]
        public void UpperIsGreenWithTheFeetOutOfFrame()
        {
            var v = View(s => s.feetY = 1.15f);
            Assert.IsFalse(v.AnklesV);
            var c = Framing.Check(v, BodyZone.Upper, false);
            Assert.IsTrue(c.allGreen, c.hint);
            var full = Framing.Check(v, BodyZone.Full, false);
            Assert.IsFalse(full.allGreen);
            Assert.AreEqual(HintKind.TiltDown, full.kind);
        }

        [Test]
        public void HeadCutOffWithRoomBelowSaysTiltUp()
        {
            var v = View(s => s.feetY = 0.78f);
            var c = Framing.Check(v, BodyZone.Full, false);
            Assert.AreEqual(HintKind.TiltUp, c.kind);
            Assert.AreEqual("Tilt the camera up", c.hint);
            Assert.IsFalse(c.head);
            Assert.AreEqual("Tilt the screen back", Framing.Check(v, BodyZone.Full, true).hint);
        }

        [Test]
        public void FeetCutOffWithRoomAboveSaysTiltDown()
        {
            var v = View(s => s.feetY = 1.08f);
            var c = Framing.Check(v, BodyZone.Full, false);
            Assert.AreEqual(HintKind.TiltDown, c.kind);
            Assert.AreEqual("Tilt the camera down", c.hint);
            Assert.AreEqual("Tilt the screen forward", Framing.Check(v, BodyZone.Full, true).hint);
            Assert.Less(c.bottomMargin, 0f);
        }

        [Test]
        public void TooBigSaysStepBackAndFullMentionsTheDistance()
        {
            var v = View(s => { s.height = 0.98f; s.feetY = 0.99f; });
            var full = Framing.Check(v, BodyZone.Full, false);
            Assert.AreEqual(HintKind.StepBack, full.kind);
            StringAssert.Contains("3 m", full.hint);
            var tall = View(s => { s.height = 1.4f; s.feetY = 1.15f; });
            Assert.AreEqual(HintKind.StepBack, Framing.Check(tall, BodyZone.Full, false).kind);
        }

        [Test]
        public void TooSmallSaysComeCloser()
        {
            var c = Framing.Check(View(s => s.height = 0.25f), BodyZone.Full, false);
            Assert.AreEqual(HintKind.ComeCloser, c.kind);
            Assert.Less(c.t, 0.09f);
        }

        [Test]
        public void OffCentreSaysWhichWay()
        {
            // Same sense as the old check: a body on the screen's left needs to go right.
            var left = Framing.Check(View(s => s.centerX = s.aspect * 0.15f), BodyZone.Upper, false);
            Assert.AreEqual(HintKind.MoveRight, left.kind);
            Assert.AreEqual("Move right", left.hint);
            Assert.IsFalse(left.centred);
            var right = Framing.Check(View(s => s.centerX = s.aspect * 0.85f), BodyZone.Upper, false);
            Assert.AreEqual(HintKind.MoveLeft, right.kind);
            Assert.AreEqual("Move left", right.hint);
        }

        [Test]
        public void SomethingHidingYourFeet()
        {
            var v = View(null, f => { f.vis[(int)J.LAnkle] = 0f; f.vis[(int)J.RAnkle] = 0f; });
            var c = Framing.Check(v, BodyZone.Full, false);
            Assert.AreEqual(HintKind.HidingFeet, c.kind);
            Assert.AreEqual("Something's hiding your feet", c.hint);
            Assert.IsFalse(c.kneesFeet);
            Assert.IsTrue(Framing.Check(v, BodyZone.Upper, false).allGreen);
        }

        [Test]
        public void HipsHiddenInFrameSaysSo()
        {
            var v = View(null, f => { f.vis[(int)J.LHip] = 0f; f.vis[(int)J.RHip] = 0f; });
            var c = Framing.Check(v, BodyZone.Upper, false);
            Assert.AreEqual(HintKind.HidingHips, c.kind);
            Assert.IsFalse(c.hips);
        }

        [Test]
        public void SeatedFullBodyAsksYouToStandUp()
        {
            var v = View();
            float y = v.hipMid.y + 0.2f * v.t;
            v.lKnee.y = y; v.rKnee.y = y;
            var c = Framing.Check(v, BodyZone.Full, false);
            Assert.AreEqual(HintKind.StandUp, c.kind);
            Assert.AreEqual("Please stand up", c.hint);
            Assert.IsTrue(Framing.Check(v, BodyZone.Upper, false).allGreen, "sitting is fine for Upper");
        }

        [Test]
        public void NobodyIsStepIntoView()
        {
            var v = View(); v.present = false;
            var c = Framing.Check(v, BodyZone.Upper, false);
            Assert.AreEqual(HintKind.NoOne, c.kind);
            Assert.AreEqual("Step into view", c.hint);
            Assert.IsFalse(c.you);
        }

        [Test]
        public void RoomAboveTheHeadNeedsMoreForUpper()
        {
            // Nose 0.16 down the frame: enough room for Full (0.5 T + 0.02 = 0.136) but not Upper (0.7 T + 0.02 = 0.182).
            var v = View(s => { s.feetY = 0.94f - 0.036f; });
            Assert.IsTrue(Framing.Check(v, BodyZone.Full, false).head);
            Assert.IsFalse(Framing.Check(v, BodyZone.Upper, false).head);
        }

        // ------------------------------------------------------------------ round 9: Reach zone and Upper "come closer"

        /// <summary>A Pop Rush stance: torso 0.22, head 0.3 down the picture, the knees in view and the feet below the image.</summary>
        static SetupView ReachView(float feetY = 1.007f) => View(s => { s.height = 0.76f; s.feetY = feetY; });

        [Test]
        public void ReachIsGreenWithTheFeetCutOffButTheKneesIn()
        {
            var v = ReachView();
            var c = Framing.Check(v, BodyZone.Reach, false);
            Assert.IsTrue(c.allGreen, c.hint);
            Assert.IsTrue(c.kneesFeet, "no ankle requirement");
            Assert.Greater(c.bottomMargin, 0f);
            Assert.Greater(c.topMargin, c.roomNeeded);
            Assert.AreEqual(1.0f * v.t + 0.02f, c.roomNeeded, 0.01f, "room for raised hands: about one torso above the nose");
        }

        [Test]
        public void ReachNeedsTheKneeLineInThePicture()
        {
            var v = ReachView(1.2f);   // knees at about 0.99: below the knee margin
            var c = Framing.Check(v, BodyZone.Reach, false);
            Assert.AreEqual(HintKind.TiltDown, c.kind);
            Assert.Less(c.bottomMargin, 0f);
            // With the knees unseen, the knee line is guessed from the hips (hips + 0.9 T + a 0.1 T margin).
            var g = ReachView(); g.lKneeV = g.rKneeV = false;
            var cg = Framing.Check(g, BodyZone.Reach, false);
            Assert.AreEqual(g.hipMid.y + 1.0f * g.t, 1f - cg.bottomMargin, 1e-4f);
        }

        [Test]
        public void ReachNeedsMoreRoomAboveTheHeadThanUpper()
        {
            var v = View(s => { s.height = 0.76f; s.feetY = 0.94f; });   // nose at 0.233: 0.7 T fits, 1.0 T does not
            Assert.IsTrue(Framing.Check(v, BodyZone.Upper, false).head);
            var c = Framing.Check(v, BodyZone.Reach, false);
            Assert.IsFalse(c.head);
            Assert.AreEqual(HintKind.TiltUp, c.kind);
        }

        [Test]
        public void ReachNeedsRoomToReachToEachSide()
        {
            var v = ReachView();
            v.aspect = 1.2f; v.center.x = 0.37f;   // cx 0.31: inside the centre limits, but the left reach (0.5 SW + 1.4 T) crosses the edge
            var c = Framing.Check(v, BodyZone.Reach, false);
            Assert.AreEqual(HintKind.MoveRight, c.kind, "a body on the screen's left needs to go right");
            Assert.IsFalse(c.centred);
            Assert.AreNotEqual(HintKind.MoveRight, Framing.Check(v, BodyZone.Upper, false).kind, "Upper has no side reach");
            v.center.x = 1.2f - 0.37f;
            Assert.AreEqual(HintKind.MoveLeft, Framing.Check(v, BodyZone.Reach, false).kind);
            v.aspect = 0.7f; v.center.x = 0.35f;   // narrower than the reach on both sides
            Assert.AreEqual(HintKind.StepBack, Framing.Check(v, BodyZone.Reach, false).kind);
        }

        [Test]
        public void UpperAsksYouToComeCloserBelowTorso022()
        {
            var far = View(s => s.height = 0.7f);   // T 0.203
            var c = Framing.Check(far, BodyZone.Upper, false);
            Assert.AreEqual(HintKind.ComeCloser, c.kind);
            Assert.AreEqual("Come closer", c.hint);
            Assert.Less(c.t, Framing.MinTUpper);
            Assert.AreNotEqual(HintKind.ComeCloser, Framing.Check(far, BodyZone.Full, false).kind, "Full and Reach keep the 0.09 minimum");
            Assert.AreNotEqual(HintKind.ComeCloser, Framing.Check(far, BodyZone.Reach, false).kind);
        }

        [Test]
        public void ComeCloserHasADeadBand()
        {
            var v = View(s => { s.height = 0.8f; s.feetY = 0.99f; });
            var mem = default(FrameMemory);
            HintKind At(float t) { v.t = t; return Framing.Check(v, BodyZone.Upper, false, ref mem).kind; }
            Assert.AreEqual(HintKind.Good, At(0.24f));
            Assert.AreEqual(HintKind.Good, At(0.212f), "above 0.22 - 0.015");
            Assert.AreEqual(HintKind.ComeCloser, At(0.20f));
            Assert.AreEqual(HintKind.ComeCloser, At(0.228f), "below 0.22 + 0.015");
            Assert.AreEqual(HintKind.Good, At(0.24f));
        }

        [Test]
        public void RaisingBothHandsKeepsABorderlineReachStanceGreen()
        {
            // The side room is sized from the hands-down torso: raising both hands lifts the shoulders and T reads ~16 % longer.
            var down = ReachView();
            down.aspect = 1.2f;
            down.center.x = Framing.ReachHalfWidth(down.sw, down.t) + 0.005f;   // left margin +0.005
            var mem = default(FrameMemory);
            Assert.IsTrue(Framing.Check(down, BodyZone.Reach, false, ref mem).allGreen);
            var up = down; up.t = down.t * 1.16f;
            up.lWristV = up.rWristV = true;
            up.lWrist = new Vector2(up.center.x - 0.1f, up.shoulderMid.y - 0.1f); up.rWrist = new Vector2(up.center.x + 0.1f, up.shoulderMid.y - 0.1f);
            mem.holding = true;
            var c = Framing.Check(up, BodyZone.Reach, false, ref mem);
            Assert.IsTrue(c.centred, c.hint);
            Assert.AreNotEqual(HintKind.MoveRight, c.kind);
            // Without the hands-down memory, the live T would cut the left reach.
            var fresh = default(FrameMemory); fresh.holding = false;
            Assert.AreEqual(HintKind.MoveRight, Framing.Check(up, BodyZone.Reach, false, ref fresh).kind);
        }

        // ------------------------------------------------------------------ 2026-12-22: never ask for a tilt that can't work

        /// <summary>A Reach view with the nose at <paramref name="noseY"/>, the knees unseen (guessed 1.0 T below the hips) and the hips 1.55 T below the nose.</summary>
        static SetupView Close(float noseY, float torso)
        {
            float shY = noseY + 0.55f * torso, cx = 0.89f;
            return new SetupView
            {
                present = true, aspect = 16f / 9f, sw = 0.6f * torso, rawSW = 0.6f * torso, t = torso,
                nose = new Vector2(cx, noseY), noseV = true,
                shoulderMid = new Vector2(cx, shY), hipMid = new Vector2(cx, shY + torso), center = new Vector2(cx, shY + 0.5f * torso),
                lShoulderV = true, rShoulderV = true, lHipV = true, rHipV = true,
            };
        }

        [Test]
        public void TooBigForAnyTiltSaysStepBack()
        {
            // 2026-12-08 21:01: torso 0.36 with plenty of room above, knees below the picture. Needs 1.3 pictures: tilting can't help.
            var v = Close(0.5f, 0.36f);
            var c = Framing.Check(v, BodyZone.Reach, true);
            Assert.Greater(c.topMargin, c.roomNeeded + Framing.Spare, "the old rule would have said tilt forward");
            Assert.Less(c.bodyHeight, Framing.MaxBodyHeight, "and the body alone is not too tall");
            Assert.AreEqual(HintKind.StepBack, c.kind);

            // The same the other way round: head cut off, room below.
            v = Close(0.1f, 0.32f);
            c = Framing.Check(v, BodyZone.Reach, true);
            Assert.Greater(c.bottomMargin, Framing.Spare, "the old rule would have said tilt back");
            Assert.AreEqual(HintKind.StepBack, c.kind);
        }

        [Test]
        public void ABodyThatFitsStillGetsATilt()
        {
            // Torso 0.25 needs 0.93 of the picture in the Reach zone.
            Assert.AreEqual(HintKind.TiltDown, Framing.Check(Close(0.45f, 0.25f), BodyZone.Reach, false).kind);
            Assert.AreEqual(HintKind.TiltUp, Framing.Check(Close(0.1f, 0.25f), BodyZone.Reach, false).kind);
        }

        [Test]
        public void TheFitRuleHasADeadBand()
        {
            // Need = 3.55 T + 0.04... swaying a hair around "just fits" must not flip between a tilt and "Step back".
            float NeedOf(float torso) { var c = Framing.Check(Close(0.5f, torso), BodyZone.Reach, false); return c.roomNeeded + c.bodyHeight + Framing.BottomCut; }
            float lo = 0.2f, hi = 0.4f;
            for (int i = 0; i < 30; i++) { float mid = 0.5f * (lo + hi); if (NeedOf(mid) > 1f) hi = mid; else lo = mid; }
            var mem = default(FrameMemory);
            var first = Framing.Check(Close(0.5f, lo - 0.002f), BodyZone.Reach, false, ref mem).kind;
            Assert.AreEqual(HintKind.TiltDown, first);
            for (int i = 0; i < 20; i++)
                Assert.AreEqual(first, Framing.Check(Close(0.5f, lo + (i % 2 == 0 ? 0.002f : -0.002f)), BodyZone.Reach, false, ref mem).kind, $"frame {i}");
        }

        [Test]
        public void TheFitRuleNeverTurnsAGreenCheckRed()
        {
            // Every view that is not cut off at the top or bottom is judged as before, however little room is left over.
            foreach (var zone in new[] { BodyZone.Upper, BodyZone.Reach, BodyZone.Full })
                for (float torso = 0.1f; torso < 0.6f; torso += 0.01f)
                    for (float nose = 0.05f; nose < 0.7f; nose += 0.01f)
                    {
                        var c = Framing.Check(Close(nose, torso), zone, false);
                        bool cut = c.topMargin < c.roomNeeded || c.bottomMargin < Framing.BottomCut;
                        if (!cut && c.bodyHeight <= Framing.MaxBodyHeight && c.cx >= Framing.MinCx && c.cx <= Framing.MaxCx && torso >= Framing.MinTFor(zone)
                            && 0.89f - Framing.ReachHalfWidth(0.6f * torso, torso) >= 0f)
                            Assert.AreNotEqual(HintKind.StepBack, c.kind, $"{zone} torso {torso:F2} nose {nose:F2}");
                        if (c.kind == HintKind.TiltUp || c.kind == HintKind.TiltDown)
                            Assert.LessOrEqual(c.roomNeeded + c.bodyHeight + Framing.BottomCut, 1f + 1e-4f, $"{zone} torso {torso:F2} nose {nose:F2}");
                    }
        }
    }
}

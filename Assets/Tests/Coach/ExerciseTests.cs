using Kasrat.Coach;
using Kinetik.Tracking;
using NUnit.Framework;
using UnityEngine;

namespace Kasrat.Tests
{
    /// <summary>Every exercise, done right and done wrong by the stand-in person, at laptop and phone picture shapes and two camera speeds.</summary>
    public class ExerciseTests
    {
        const float Wide = 16f / 9f, Tall = 9f / 16f;
        static readonly string[] RepIds = { "squat", "jack", "knees", "press" };
        static readonly string[] AllIds = { "squat", "jack", "knees", "press", "tree" };
        static readonly float[] Speeds = { 30f, 15f };
        static readonly float[] Shapes = { Wide, Tall };

        /// <summary>On an upright phone you stand farther back, so your arms still fit.</summary>
        static SetRig Rig(string id, float fps = 30f, float shape = Wide) => new SetRig(id, fps, shape, shape < 1f ? 0.7f : 0.78f).Go();

        /// <summary>High knees counts two (left and right) per turn of the demo.</summary>
        static int PerTurn(string id) => id == "knees" ? 2 : 1;

        [Test]
        public void TenGoodRepsCountTen([ValueSource(nameof(RepIds))] string id, [ValueSource(nameof(Speeds))] float fps, [ValueSource(nameof(Shapes))] float shape)
        {
            var r = Rig(id, fps, shape);
            r.Demo(10); r.Stand(1f);
            Assert.AreEqual(10 * PerTurn(id), r.run.Good, r.Sum);
            Assert.AreEqual(0, r.run.Partial, r.Sum);
            Assert.IsEmpty(r.run.mistakes, r.Sum);
            Assert.AreEqual(r.run.Good, r.run.BestClean);
        }

        [Test]
        public void GoodRepsCountWithAWobblyCamera([ValueSource(nameof(RepIds))] string id)
        {
            var r = Rig(id);
            r.noise = 0.004f;       // about 1 cm at 3 m
            r.Demo(10); r.Stand(1f);
            Assert.AreEqual(10 * PerTurn(id), r.run.Good, r.Sum);
            Assert.AreEqual(0, r.run.Partial, r.Sum);
        }

        [Test]
        public void StandingAndSwayingCountsNothing([ValueSource(nameof(AllIds))] string id, [ValueSource(nameof(Shapes))] float shape)
        {
            var r = Rig(id, 30f, shape);
            r.noise = 0.004f;
            float x = r.s.centerX;
            r.Move(20f, u => { r.s.centerX = x + 0.02f * Mathf.Sin(u * 40f); r.s.lean = 0.02f * Mathf.Sin(u * 55f); r.s.duck = 0.12f * SetRig.Hump(u * 8f % 1f); });
            Assert.AreEqual(0, r.run.Good, r.Sum);
            Assert.AreEqual(0, r.run.Partial, r.Sum);
            Assert.IsEmpty(r.run.mistakes, r.Sum);
            Assert.AreEqual(0f, r.run.HeldSeconds);
        }

        [Test]
        public void LosingYouMidRepNeverCountsThatRep([ValueSource(nameof(RepIds))] string id)
        {
            var r = Rig(id);
            r.Demo(2);
            int before = r.run.Good;
            r.Move(r.ex.DemoSeconds * 0.2f / PerTurn(id), u => r.ex.Demo(r.s, u * 0.2f / PerTurn(id)));
            r.blind = true; r.Stand(1.5f); r.blind = false;
            r.Stand(1f);
            Assert.AreEqual(before, r.run.Good, r.Sum);
            Assert.AreEqual(1, r.Count(CoachKind.Lost));
            Assert.AreEqual(1, r.Count(CoachKind.Found));
            r.Demo(2); r.Stand(0.5f);
            Assert.AreEqual(before + 2 * PerTurn(id), r.run.Good, "counting carries on: " + r.Sum);
        }

        // ---------------------------------------------------------------- squat
        [Test]
        public void ShallowSquatsDontCount([ValueSource(nameof(Shapes))] float shape)
        {
            var r = Rig("squat", 30f, shape);
            for (int i = 0; i < 5; i++) r.Move(2f, u => r.s.duck = 0.6f * SetRig.Hump(u));
            r.Stand(1f);
            Assert.AreEqual(0, r.run.Good, r.Sum);
            Assert.AreEqual(5, r.Mistakes("squat.lower"), r.Sum);
            CollectionAssert.Contains(r.said, "squat.lower");
        }

        [Test]
        public void KneesFallingInIsCalledOutButStillCounts()
        {
            var r = Rig("squat");
            r.spoil = f =>
            {
                float mid = (f.p[(int)J.LHip].x + f.p[(int)J.RHip].x) * 0.5f, k = r.s.duck;
                foreach (var j in new[] { J.LKnee, J.RKnee }) f.p[(int)j].x = Mathf.Lerp(f.p[(int)j].x, mid + Mathf.Sign(f.p[(int)j].x - mid) * 0.02f, k);
            };
            r.Demo(3); r.Stand(1f);
            Assert.AreEqual(3, r.run.Good, r.Sum);
            Assert.AreEqual(3, r.Mistakes("squat.knees"), r.Sum);
            Assert.AreEqual(0, r.run.BestClean, "a corrected rep isn't clean");
        }

        [Test]
        public void ChestDroppingForwardIsCalledOut()
        {
            var r = Rig("squat");
            // Leaning toward the camera: everything above the hips comes down.
            r.spoil = f =>
            {
                float hip = (f.p[(int)J.LHip].y + f.p[(int)J.RHip].y) * 0.5f, k = 1f - 0.45f * r.s.duck;
                for (int i = 0; i <= (int)J.RThumb; i++) f.p[i].y = hip + (f.p[i].y - hip) * k;
            };
            r.Demo(3); r.Stand(1f);
            Assert.AreEqual(3, r.Mistakes("squat.chest"), r.Sum);
            Assert.AreEqual(0, r.Mistakes("squat.knees"), r.Sum);
        }

        [Test]
        public void SteppingBackMidSetKeepsCounting()
        {
            var r = Rig("squat");
            r.Demo(3); r.Stand(0.5f);
            float h = r.s.height;
            r.Move(1.5f, u => r.s.height = Mathf.Lerp(h, h * 0.82f, u));   // about half a metre
            r.Stand(4f);
            r.Demo(5); r.Stand(1f);
            Assert.AreEqual(8, r.run.Good, r.Sum);
        }

        [Test]
        public void HoldingTheBottomIsStillOneSquat()
        {
            var r = Rig("squat");
            r.Move(1f, u => r.s.duck = Mathf.SmoothStep(0, 1, u));
            r.Move(8f, _ => r.s.duck = 1f);
            r.Move(1f, u => r.s.duck = Mathf.SmoothStep(1, 0, u));
            r.Stand(1f);
            Assert.AreEqual(1, r.run.Good, r.Sum);
        }

        // ---------------------------------------------------------------- jumping jacks
        [Test]
        public void JacksWithoutTheFeetAskForTheFeet()
        {
            var r = Rig("jack");
            for (int i = 0; i < 4; i++) r.Move(1.1f, u => { r.ex.Demo(r.s, u); r.s.leftFoot = r.s.rightFoot = null; });
            r.Stand(1f);
            Assert.AreEqual(0, r.run.Good, r.Sum);
            Assert.AreEqual(4, r.Mistakes("jack.feet"), r.Sum);
        }

        [Test]
        public void JacksWithHalfRaisedArmsAskForTheArms()
        {
            var r = Rig("jack");
            for (int i = 0; i < 4; i++)
                r.Move(1.1f, u =>
                {
                    r.ex.Demo(r.s, u);
                    float a = 75f * SetRig.Hump(u) * Mathf.Deg2Rad, len = 0.31f * r.s.height;   // no higher than the shoulders
                    r.s.leftHand = r.s.ShoulderPoint(true) + new Vector2(-Mathf.Sin(a), Mathf.Cos(a)) * len;
                    r.s.rightHand = r.s.ShoulderPoint(false) + new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * len;
                });
            r.Stand(1f);
            Assert.AreEqual(0, r.run.Good, r.Sum);
            Assert.AreEqual(4, r.Mistakes("jack.arms"), r.Sum);
        }

        [Test]
        public void QuickJacksCount()
        {
            var r = Rig("jack");
            r.Demo(12, 0.8f); r.Stand(1f);
            Assert.AreEqual(12, r.run.Good, 1, r.Sum);
        }

        // ---------------------------------------------------------------- high knees
        [Test]
        public void LowKneesAskForMore()
        {
            var r = Rig("knees");
            for (int i = 0; i < 6; i++) { bool l = i % 2 == 0; r.Move(0.8f, u => { float k = 0.6f * SetRig.Hump(u); r.s.leftKneeUp = l ? k : 0f; r.s.rightKneeUp = l ? 0f : k; }); }
            r.Stand(1f);
            Assert.AreEqual(0, r.run.Good, r.Sum);
            Assert.AreEqual(6, r.Mistakes("knees.higher"), r.Sum);
        }

        [Test]
        public void TheSameLegTwiceCountsOnce()
        {
            var r = Rig("knees");
            for (int i = 0; i < 4; i++) r.Move(0.8f, u => r.s.leftKneeUp = SetRig.Hump(u));
            r.Stand(1f);
            Assert.AreEqual(1, r.run.Good, r.Sum);
            Assert.AreEqual(3, r.Mistakes("knees.switch"), r.Sum);
        }

        [Test]
        public void SquattingIsntHighKnees()
        {
            var r = Rig("knees");
            for (int i = 0; i < 4; i++) r.Move(2f, u => r.s.duck = SetRig.Hump(u));
            r.Stand(1f);
            Assert.AreEqual(0, r.run.Good + r.run.Partial, r.Sum);
        }

        // ---------------------------------------------------------------- bottle press
        [Test]
        public void BentArmsAtTheTopDontCount()
        {
            var r = Rig("press");
            for (int i = 0; i < 4; i++)
                r.Move(2.4f, u =>
                {
                    float k = SetRig.Hump(u), H = r.s.height;
                    r.s.leftHand = r.s.ShoulderPoint(true) + Vector2.Lerp(new Vector2(-0.06f, -0.03f), new Vector2(0f, -0.22f), k) * H;
                    r.s.rightHand = r.s.ShoulderPoint(false) + Vector2.Lerp(new Vector2(0.06f, -0.03f), new Vector2(0f, -0.22f), k) * H;
                });
            r.Stand(1f);
            Assert.AreEqual(0, r.run.Good, r.Sum);
            Assert.AreEqual(4, r.Mistakes("press.straight"), r.Sum);
        }

        [Test]
        public void OneHandAheadIsCalledOut()
        {
            var r = Rig("press");
            for (int i = 0; i < 3; i++)
                r.Move(2.4f, u => { r.ex.Demo(r.s, u); r.s.rightHand = r.s.ShoulderPoint(false) + new Vector2(0.06f, -0.03f) * r.s.height; });
            r.Stand(1f);
            Assert.AreEqual(0, r.run.Good, r.Sum);
            Assert.AreEqual(3, r.Mistakes("press.even"), r.Sum);
        }

        [Test]
        public void HalfLoweredBottlesAreCalledOut()
        {
            var r = Rig("press");
            void Hands(float k)
            {
                float H = r.s.height;
                r.s.leftHand = r.s.ShoulderPoint(true) + Vector2.Lerp(new Vector2(-0.06f, -0.03f), new Vector2(0.02f, -0.315f), k) * H;
                r.s.rightHand = r.s.ShoulderPoint(false) + Vector2.Lerp(new Vector2(0.06f, -0.03f), new Vector2(-0.02f, -0.315f), k) * H;
            }
            r.Move(1f, u => Hands(Mathf.SmoothStep(0, 1, u)));
            for (int i = 0; i < 2; i++) r.Move(1.6f, u => Hands(1f - 0.6f * SetRig.Hump(u)));
            r.Move(1f, u => Hands(Mathf.SmoothStep(1, 0, u)));
            r.Stand(1f);
            Assert.AreEqual(1, r.run.Good, r.Sum);
            Assert.AreEqual(2, r.Mistakes("press.lower"), r.Sum);
        }

        [Test]
        public void PressWorksSittingDown()
        {
            var r = new SetRig("press", 30f, Wide, 0.9f);
            r.s.seated = true; r.s.feetY = 1.1f;
            r.Go(); r.Demo(5); r.Stand(1f);
            Assert.AreEqual(5, r.run.Good, r.Sum);
        }

        // ---------------------------------------------------------------- tree pose
        static void Tree(SetRig r, bool left, float seconds)
        {
            float H = r.s.height, side = left ? -1f : 1f;
            Vector2 down = new Vector2(r.s.centerX + side * 0.06f * H, r.s.feetY - 0.04f * H), at = new Vector2(r.s.centerX - side * 0.02f * H, r.s.feetY - 0.27f * H);
            void Foot(float k) { var p = Vector2.Lerp(down, at, k); if (left) r.s.leftFoot = p; else r.s.rightFoot = p; }
            r.Move(0.5f, u => Foot(u));
            r.Move(seconds, _ => Foot(1f));
            r.Move(0.5f, u => Foot(1f - u));
            r.Rest();
        }

        [Test]
        public void TreePoseBothSides([ValueSource(nameof(Speeds))] float fps, [ValueSource(nameof(Shapes))] float shape)
        {
            var r = Rig("tree", fps, shape);
            r.noise = 0.003f;
            Tree(r, true, 16f); r.Stand(1f);
            Assert.AreEqual(1, r.Count(CoachKind.SideDone), r.Sum);
            Assert.IsFalse(r.run.Done);
            CollectionAssert.Contains(r.said, "tree.switch");
            Tree(r, false, 16f);
            Assert.IsTrue(r.run.Done, r.Sum + " held " + r.run.HeldSeconds);
            Assert.AreEqual(30f, r.run.HeldSeconds, 0.1f);
            Assert.IsEmpty(r.run.mistakes, r.Sum);
        }

        [Test]
        public void TreeClockWaitsWhileTheFootIsDown()
        {
            var r = Rig("tree");
            Tree(r, true, 5f);
            float held = r.run.HeldSeconds;
            r.Stand(3f);
            Assert.AreEqual(5.3f, held, 0.6f);
            Assert.AreEqual(held, r.run.HeldSeconds, 0.01f);
            Assert.AreEqual(1, r.Mistakes("tree.foot"), r.Sum);
        }

        [Test]
        public void TreeSecondSideNeedsTheOtherLeg()
        {
            var r = Rig("tree");
            Tree(r, true, 16f); r.Stand(1f);
            float held = r.run.HeldSeconds;
            Tree(r, true, 4f);
            Assert.AreEqual(held, r.run.HeldSeconds, 0.01f);
            Assert.AreEqual(1, r.Mistakes("tree.other"), r.Sum);
        }
    }
}

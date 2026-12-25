using Kinetik.Moves;
using NUnit.Framework;
using UnityEngine;

namespace Kinetik.Tests
{
    /// <summary>Set up screen (round 8): the hint line, the zone box and the count-drift peak, without a screen.</summary>
    public class SetupFlowTests
    {
        static SetupView View()
        {
            var v = new SetupView
            {
                present = true, aspect = 16f / 9f, sw = 0.12f, rawSW = 0.12f, t = 0.2f,
                shoulderMid = new Vector2(0.89f, 0.4f), hipMid = new Vector2(0.89f, 0.6f), center = new Vector2(0.89f, 0.5f),
                nose = new Vector2(0.89f, 0.3f), noseV = true,
                lShoulderV = true, rShoulderV = true, lHipV = true, rHipV = true,
            };
            return v;
        }

        [Test]
        public void HintIsTheFirstCaseThatMatches()
        {
            Assert.AreEqual(SetupHint.Check, SetupFlow.Pick(false, false));
            Assert.AreEqual(SetupHint.Check, SetupFlow.Pick(false, true), "a red check wins over everything");
            Assert.AreEqual(SetupHint.LowerHands, SetupFlow.Pick(true, false));
            Assert.AreEqual(SetupHint.RaiseHands, SetupFlow.Pick(true, true));
        }

        [Test]
        public void HintTextSaysCarryOnAfterAPause()
        {
            Assert.AreEqual("Tilt the camera up", SetupFlow.Text(SetupHint.Check, "Tilt the camera up", false));
            Assert.AreEqual("Lower your hands", SetupFlow.Text(SetupHint.LowerHands, "x", false));
            Assert.AreEqual("Raise both hands to start", SetupFlow.Text(SetupHint.RaiseHands, "x", false));
            Assert.AreEqual("Raise both hands to carry on", SetupFlow.Text(SetupHint.RaiseHands, "x", true));
        }

        [Test]
        public void SubtitleNamesTheZone()
        {
            StringAssert.Contains("head to feet", SetupFlow.Subtitle(BodyZone.Full));
            StringAssert.Contains("3 m", SetupFlow.Subtitle(BodyZone.Full));
            StringAssert.Contains("Sitting is fine", SetupFlow.Subtitle(BodyZone.Upper));
        }

        [Test]
        public void ZoneBoxFollowsTheBodyAndStopsAtTheHipsOrFeet()
        {
            var v = View();
            var upper = Framing.Check(v, BodyZone.Upper, true);
            SetupFlow.ZoneBox(v, upper, out var mn, out var mx);
            Assert.AreEqual(v.center.x, (mn.x + mx.x) * 0.5f, 1e-4f);
            Assert.AreEqual(v.hipMid.y, mx.y, 1e-4f, "Upper ends at the hips");
            Assert.Less(mn.y, v.nose.y, "starts above the head");
            Assert.GreaterOrEqual(mn.y, 0f);

            v.lKneeV = v.rKneeV = v.lAnkleV = v.rAnkleV = true;
            v.lAnkle = v.rAnkle = new Vector2(0.89f, 0.92f);
            var full = Framing.Check(v, BodyZone.Full, true);
            SetupFlow.ZoneBox(v, full, out _, out var mx2);
            Assert.AreEqual(0.92f, mx2.y, 1e-4f, "Full ends at the feet");
            v.center.x += 0.3f;
            SetupFlow.ZoneBox(v, full, out var mn3, out var mx3);
            Assert.AreEqual(v.center.x, (mn3.x + mx3.x) * 0.5f, 1e-4f);
        }

        [Test]
        public void ReachBoxIsTallerAndWiderAndStopsAtTheKneeLine()
        {
            var v = View();
            var reach = Framing.Check(v, BodyZone.Reach, true);
            SetupFlow.ZoneBox(v, reach, out var mn, out var mx, BodyZone.Reach);
            SetupFlow.ZoneBox(v, Framing.Check(v, BodyZone.Upper, true), out var umn, out var umx);
            Assert.AreEqual(v.center.x, (mn.x + mx.x) * 0.5f, 1e-4f);
            Assert.AreEqual(0.5f * v.sw + 1.4f * v.t, (mx.x - mn.x) * 0.5f, 1e-4f, "arm's reach each side");
            Assert.Greater(mx.x - mn.x, umx.x - umn.x);
            Assert.AreEqual(v.hipMid.y + 1.0f * v.t, mx.y, 1e-4f, "hips + 0.9 T + 0.1 T when the knees are not seen");
            Assert.Less(mn.y, umn.y, "more room above for raised hands");
            StringAssert.Contains("knees", SetupFlow.Subtitle(BodyZone.Reach));
            StringAssert.Contains("close", SetupFlow.Subtitle(BodyZone.Upper));
        }

        [Test]
        public void DriftReasonsReadInPlainWords()
        {
            Assert.AreEqual("You stepped out of the box", SetupFlow.DriftText(DriftReason.Moved));
            Assert.AreEqual("You left the view", SetupFlow.DriftText(DriftReason.Gone));
            Assert.AreEqual("", SetupFlow.DriftText(DriftReason.None));
        }

        [Test]
        public void CountDriftRemembersTheLargestChangeEvenWhenItNeverRestarts()
        {
            var v = View();
            var d = new CountDrift();
            d.Begin(0, BodyZone.Upper);
            Assert.IsFalse(d.Update(0.1, v));
            Assert.IsFalse(d.Update(0.6, v));   // the baseline
            var w = v; w.hipMid.x += 0.3f * v.sw; w.shoulderMid.x += 0.3f * v.sw;   // 0.3 SW sideways: under the 0.75 limit
            Assert.IsFalse(d.Update(0.7, w));
            Assert.AreEqual(DriftReason.Moved, d.PeakReason);
            Assert.AreEqual(0.3f, d.PeakValue, 0.01f);
            Assert.AreEqual(CountDrift.MoveSW, d.PeakLimit);
            Assert.IsFalse(d.Update(0.8, v), "back in place; the peak stays");
            Assert.AreEqual(0.3f, d.PeakValue, 0.01f);
        }

        [Test]
        public void EveryZoneSaysHowMuchSpaceItNeeds()
        {
            var labels = new System.Collections.Generic.HashSet<string>();
            foreach (BodyZone z in System.Enum.GetValues(typeof(BodyZone)))
            {
                Assert.IsTrue(labels.Add(SetupFlow.SpaceLabel(z)), $"{z} has its own label");
                StringAssert.StartsWith(SetupFlow.SpaceLabel(z), SetupFlow.SpaceDetail(z));
                StringAssert.Contains(SetupFlow.Distance(z), SetupFlow.SpaceDetail(z));
                StringAssert.Contains(SetupFlow.Distance(z), SetupFlow.Subtitle(z), "Set up names the same distance");
            }
            StringAssert.Contains(SetupFlow.Distance(BodyZone.Full), Framing.Text(HintKind.StepBack, true, true));
            Assert.AreSame(Framing.Text(HintKind.StepBack, true, true), Framing.Text(HintKind.StepBack, true, true), "one cached string: the Set up screen compares by reference");
        }
    }
}

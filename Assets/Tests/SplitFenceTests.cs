using Kinetik.Tracking;
using NUnit.Framework;
using UnityEngine;

namespace Kinetik.Tests
{
    /// <summary>
    /// Two-player tracking (round 7): which half belongs to whom, the blanking rectangles at every
    /// camera rotation, the finder's square, and the fence that drops a half reading the wrong person.
    /// </summary>
    public class SplitFenceTests
    {
        const int W = 1920, H = 1080;

        static float ViewX(float imageX) => (1f - imageX / W) * ((float)W / H);

        [Test]
        public void PlayerOneIsTheLeftOfTheMirroredScreen()
        {
            var p1 = SplitFence.HalfRect(0, W, H);
            var p2 = SplitFence.HalfRect(1, W, H);
            float a = (float)W / H;
            Assert.Less(ViewX(p1.center.x), a * 0.5f, "player 1's half shows on the left of the screen");
            Assert.Greater(ViewX(p2.center.x), a * 0.5f);
            Assert.AreEqual(W * 0.5f, p1.width, 1e-3f);
            Assert.AreEqual(W * 0.5f, p2.width, 1e-3f);
            Assert.AreEqual(p1.xMin, p2.xMax, 1e-3f, "the halves meet in the middle");
        }

        [Test]
        public void TheFinderSquareCoversItsHalf()
        {
            var half = SplitFence.HalfRect(0, W, H);
            var box = SplitFence.DetectBox(half);
            Assert.AreEqual(1080f, box.size, 1e-3f, "a 960×1080 half fits a 1080 square: people 1.78× bigger than in the whole-picture square");
            Assert.AreEqual(half.center, box.center);
            var m = BlazeMath.CropToImage(box, BlazeMath.DetSize);
            var tl = m.Apply(Vector2.zero);
            var br = m.Apply(new Vector2(BlazeMath.DetSize, BlazeMath.DetSize));
            Assert.LessOrEqual(tl.x, half.xMin + 1e-2f);
            Assert.GreaterOrEqual(br.x, half.xMax - 1e-2f);
            Assert.AreEqual(0f, tl.y, 1e-2f);
            Assert.AreEqual(H, br.y, 1e-2f);
        }

        [Test]
        public void TheBodyCropMaySeeOneMarginPastTheMiddle()
        {
            var r0 = SplitFence.LandmarkRect(0, W, H, 100f);
            var r1 = SplitFence.LandmarkRect(1, W, H, 100f);
            Assert.AreEqual(W * 0.5f - 100f, r0.xMin, 1e-3f);
            Assert.AreEqual(W, r0.xMax, 1e-3f);
            Assert.AreEqual(0f, r1.xMin, 1e-3f);
            Assert.AreEqual(W * 0.5f + 100f, r1.xMax, 1e-3f);
            Assert.AreEqual(W, SplitFence.LandmarkRect(0, W, H, 5000f).width, 1e-3f, "a huge margin stops at the image edge");
        }

        static SourceOrientation Orient(int rotation, bool flip) =>
            rotation == 90 || rotation == 270
                ? new SourceOrientation { textureWidth = H, textureHeight = W, rotation = rotation, verticallyMirrored = flip }
                : new SourceOrientation { textureWidth = W, textureHeight = H, rotation = rotation, verticallyMirrored = flip };

        static bool Inside(Vector2 uv, Vector4 c) => uv.x >= c.x && uv.y >= c.y && uv.x <= c.z && uv.y <= c.w;

        [Test]
        public void BlankingMatchesTheHalfAtEveryCameraTurn([Values(0, 90, 180, 270)] int rotation, [Values(false, true)] bool flip)
        {
            var o = Orient(rotation, flip);
            Assert.AreEqual(W, o.UprightWidth);
            Assert.AreEqual(H, o.UprightHeight);
            var toUv = BlazeMath.ImageToUV(o);
            // One player sees everything: the whole image is exactly the old 0..1 test.
            var whole = SplitFence.ClipUv(new Rect(0, 0, W, H), toUv);
            for (int i = 0; i < 4; i++) Assert.AreEqual(SplitFence.Whole[i], whole[i], 1e-5f);
            for (int slot = 0; slot < 2; slot++)
            {
                var half = SplitFence.HalfRect(slot, W, H);
                var clip = SplitFence.ClipUv(half, toUv);
                Assert.IsTrue(Inside(toUv.Apply(half.center), clip), "the middle of the half is seen");
                // 20 px into the other half is blank; 20 px inside this half's middle edge is seen.
                float mid = W * 0.5f, inward = slot == 0 ? 20f : -20f;
                Assert.IsFalse(Inside(toUv.Apply(new Vector2(mid - inward, H * 0.5f)), clip), "the other half is blank");
                Assert.IsTrue(Inside(toUv.Apply(new Vector2(mid + inward, H * 0.5f)), clip));
            }
        }

        [Test]
        public void TheSoloClipIsTheWholeTexture()
        {
            Assert.AreEqual(new Vector4(0f, 0f, 1f, 1f), SplitFence.Whole, "one player's crops must sample exactly as before");
        }

        [Test]
        public void OverTheMiddleCountsOnlyPastHalfAShoulderWidth()
        {
            float mid = W * 0.5f, sw = 200f;
            Assert.IsFalse(SplitFence.OverMidline(0, mid - 0.4f * sw, W, sw), "a lean toward the middle is fine");
            Assert.IsTrue(SplitFence.OverMidline(0, mid - 0.6f * sw, W, sw));
            Assert.IsFalse(SplitFence.OverMidline(1, mid + 0.4f * sw, W, sw));
            Assert.IsTrue(SplitFence.OverMidline(1, mid + 0.6f * sw, W, sw));
            Assert.IsFalse(SplitFence.OverMidline(0, W * 0.75f, W, sw), "standing in your own half");
        }

        [Test]
        public void ThreeStrikesInARowDropAHalf()
        {
            var s = new SplitFence.StrikeCounter();
            Assert.IsFalse(s.Add(true));
            Assert.IsFalse(s.Add(true));
            Assert.IsFalse(s.Add(false), "a reading back in your half clears the strikes");
            Assert.IsFalse(s.Add(true));
            Assert.IsFalse(s.Add(true));
            Assert.IsTrue(s.Add(true), "the third in a row drops it");
            Assert.AreEqual(0, s.Count, "and the count starts again");
        }

        [Test]
        public void SamePersonDropsTheHalfThatStrayed()
        {
            float sw = 200f, mid = W * 0.5f;
            Assert.IsTrue(SplitFence.SamePerson(new Vector2(mid + 30, 500), new Vector2(mid - 50, 520), sw));
            Assert.IsFalse(SplitFence.SamePerson(new Vector2(W * 0.75f, 500), new Vector2(W * 0.25f, 500), sw));
            // Player 1's reading has strayed into player 2's half (image left): drop player 1's.
            Assert.AreEqual(0, SplitFence.DropForSame(mid - 40, mid - 10, W));
            // Player 2's reading strayed into player 1's half: drop player 2's.
            Assert.AreEqual(1, SplitFence.DropForSame(mid + 40, mid + 10, W));
            // Someone on the middle line read by both, each in its own half: player 2's goes.
            Assert.AreEqual(1, SplitFence.DropForSame(mid + 5, mid - 5, W));
        }

        [Test]
        public void PlayerTwosEventsCarryTheirNumberAndSoloLinesDontChange()
        {
            var fields = new (string, object)[] { ("n", 1) };
            string solo = Kinetik.Diagnostics.SessionLog.Line("pop", 1.5, 3, "Playing", "poprush", fields);
            string p2 = Kinetik.Diagnostics.SessionLog.Line("pop", 1.5, 3, "Playing", "poprush", fields, 2);
            Assert.AreEqual("{\"type\":\"pop\",\"t\":1.5,\"f\":3,\"s\":\"Playing\",\"g\":\"poprush\",\"n\":1}", solo);
            StringAssert.Contains("\"g\":\"poprush\",\"pl\":2,", p2);
        }

        [Test]
        public void TheFinderKeepsOnlyPeopleInItsOwnHalf()
        {
            Assert.IsTrue(SplitFence.InHalf(0, W * 0.6f, W));
            Assert.IsFalse(SplitFence.InHalf(0, W * 0.4f, W));
            Assert.IsTrue(SplitFence.InHalf(1, W * 0.4f, W));
            Assert.IsFalse(SplitFence.InHalf(1, W * 0.6f, W));
            Assert.AreEqual(0.25, SplitFence.RetrySeconds, 1e-9, "an empty half looks at most 4 times a second");
        }
    }
}

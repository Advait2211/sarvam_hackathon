using Kinetik.Tracking;
using NUnit.Framework;
using UnityEngine;

namespace Kinetik.Tests
{
    public class MathTests
    {
        const float Eps = 1e-3f;

        [Test]
        public void RoiFromPointsPointingUpHasNoRotation()
        {
            var r = BlazeMath.FromPoints(new Vector2(100, 100), new Vector2(100, 50));
            Assert.AreEqual(0f, r.rotation, Eps);
            Assert.AreEqual(125f, r.size, Eps);
            Assert.AreEqual(new Vector2(100, 100), r.center);
        }

        [Test]
        public void RoiFromPointsPointingRightIsQuarterTurn()
        {
            // Body lying to the right: the crop turns so the body points up in the crop.
            var r = BlazeMath.FromPoints(new Vector2(0, 0), new Vector2(10, 0));
            Assert.AreEqual(Mathf.PI / 2f, r.rotation, Eps);
        }

        [Test]
        public void CropCentreMapsToRoiCentre()
        {
            var roi = new Roi { center = new Vector2(300, 200), size = 128, rotation = 0.7f };
            var m = BlazeMath.CropToImage(roi, 256);
            var c = m.Apply(new Vector2(128, 128));
            Assert.AreEqual(300f, c.x, Eps);
            Assert.AreEqual(200f, c.y, Eps);
            // A crop corner lands half a diagonal away.
            var corner = m.Apply(new Vector2(0, 0));
            Assert.AreEqual(64f * Mathf.Sqrt(2f), Vector2.Distance(corner, c), 1e-2f);
        }

        [Test]
        public void ImageToUvUprightTexture()
        {
            var o = new SourceOrientation { textureWidth = 1280, textureHeight = 720 };
            var m = BlazeMath.ImageToUV(o);
            Assert.That(Vector2.Distance(m.Apply(new Vector2(0, 0)), new Vector2(0, 1)), Is.LessThan(Eps));
            Assert.That(Vector2.Distance(m.Apply(new Vector2(1280, 720)), new Vector2(1, 0)), Is.LessThan(Eps));
        }

        [Test]
        public void ImageToUvSidewaysTextureCoversTheWholeTexture()
        {
            foreach (int rot in new[] { 90, 180, 270 })
            {
                var o = new SourceOrientation { textureWidth = 1280, textureHeight = 720, rotation = rot };
                var m = BlazeMath.ImageToUV(o);
                int w = o.UprightWidth, h = o.UprightHeight;
                foreach (var p in new[] { new Vector2(0, 0), new Vector2(w, 0), new Vector2(0, h), new Vector2(w, h) })
                {
                    var uv = m.Apply(p);
                    Assert.That(uv.x, Is.InRange(-Eps, 1 + Eps), $"rot {rot}");
                    Assert.That(uv.y, Is.InRange(-Eps, 1 + Eps), $"rot {rot}");
                }
                var c = m.Apply(new Vector2(w / 2f, h / 2f));
                Assert.That(Vector2.Distance(c, new Vector2(0.5f, 0.5f)), Is.LessThan(Eps), $"rot {rot}");
            }
        }

        [Test]
        public void ComposeAppliesInnerFirst()
        {
            var scale = new Affine2 { a = 2, d = 2 };
            var shift = new Affine2 { a = 1, d = 1, tx = 5 };
            var both = Affine2.Compose(shift, scale);
            Assert.AreEqual(new Vector2(7, 2), both.Apply(new Vector2(1, 1)));
        }

        [Test]
        public void DecodeKeypointAtAnchorCentre()
        {
            var anchors = new float[] { 0.5f, 0.5f, 1f, 1f };
            var boxes = new float[12];
            var p = BlazeMath.DecodeKeypoint(boxes, anchors, 0, 0);
            Assert.AreEqual(112f, p.x, Eps);
            Assert.AreEqual(112f, p.y, Eps);
            boxes[4] = 22.4f; // +0.1 of the input
            p = BlazeMath.DecodeKeypoint(boxes, anchors, 0, 0);
            Assert.AreEqual(134.4f, p.x, Eps);
        }

        [Test]
        public void OneEuroIsSteadyWhenStillAndFollowsMoves()
        {
            var f = new OneEuro(1.2f, 0.7f);
            var rng = new System.Random(1);
            float maxJitter = 0;
            for (int i = 0; i < 120; i++)
            {
                float noisy = 0.5f + (float)(rng.NextDouble() - 0.5) * 0.01f;
                float y = f.Filter(noisy, 1f / 30f);
                if (i > 30) maxJitter = Mathf.Max(maxJitter, Mathf.Abs(y - 0.5f));
            }
            Assert.That(maxJitter, Is.LessThan(0.004f), "still: jitter is damped");
            float v = 0;
            for (int i = 0; i < 9; i++) v = f.Filter(0.8f, 1f / 30f);
            Assert.That(v, Is.GreaterThan(0.77f), "a real move is followed within 0.3 s");
        }
    }
}

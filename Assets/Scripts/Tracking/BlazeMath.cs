using System;
using UnityEngine;

namespace Kinetik.Tracking
{
    /// <summary>A square crop of the upright camera image: centre and side in image pixels, rotation in radians.</summary>
    public struct Roi
    {
        public Vector2 center;
        public float size;
        public float rotation;
    }

    /// <summary>2x3 affine map: (x, y) -> (a x + b y + tx, c x + d y + ty).</summary>
    public struct Affine2
    {
        public float a, b, tx, c, d, ty;

        public Vector2 Apply(Vector2 p) => new Vector2(a * p.x + b * p.y + tx, c * p.x + d * p.y + ty);

        /// <summary>Returns outer ∘ inner (apply inner first).</summary>
        public static Affine2 Compose(Affine2 outer, Affine2 inner) => new Affine2
        {
            a = outer.a * inner.a + outer.b * inner.c,
            b = outer.a * inner.b + outer.b * inner.d,
            tx = outer.a * inner.tx + outer.b * inner.ty + outer.tx,
            c = outer.c * inner.a + outer.d * inner.c,
            d = outer.c * inner.b + outer.d * inner.d,
            ty = outer.c * inner.tx + outer.d * inner.ty + outer.ty,
        };

        public Vector4 Row0 => new Vector4(a, b, tx, 0);
        public Vector4 Row1 => new Vector4(c, d, ty, 0);
    }

    /// <summary>How a camera texture maps to the upright image the model sees.</summary>
    public struct SourceOrientation
    {
        public int textureWidth, textureHeight;
        /// <summary>Clockwise degrees to turn the texture upright (WebCamTexture.videoRotationAngle).</summary>
        public int rotation;
        public bool verticallyMirrored;

        public bool Sideways => rotation == 90 || rotation == 270;
        public int UprightWidth => Sideways ? textureHeight : textureWidth;
        public int UprightHeight => Sideways ? textureWidth : textureHeight;
    }

    /// <summary>
    /// The maths of MediaPipe BlazePose: anchors decode and region-of-interest geometry.
    /// Checked against scripts/pose_reference.py, which matches Google's golden landmarks.
    /// Image coordinates are pixels of the upright camera image, origin top-left, y down.
    /// </summary>
    public static class BlazeMath
    {
        public const int DetSize = 224;
        public const int LmSize = 256;
        public const int AnchorCount = 2254;
        public const int BoxStride = 12;

        public static float Sigmoid(float x) => 1f / (1f + Mathf.Exp(-x));

        public static float NormalizeRadians(float a) =>
            a - 2f * Mathf.PI * Mathf.Floor((a + Mathf.PI) / (2f * Mathf.PI));

        /// <summary>MediaPipe alignment-points rect: centre p0, side 2|p1-p0|·1.25, turned so p0→p1 points up.</summary>
        public static Roi FromPoints(Vector2 p0, Vector2 p1)
        {
            float dx = p1.x - p0.x, dy = p1.y - p0.y;
            float rot = NormalizeRadians(Mathf.PI * 0.5f - Mathf.Atan2(-dy, dx));
            return new Roi { center = p0, size = 2f * Mathf.Sqrt(dx * dx + dy * dy) * 1.25f, rotation = rot };
        }

        /// <summary>The whole image, letterboxed into a square (detector input).</summary>
        public static Roi Letterbox(int w, int h) =>
            new Roi { center = new Vector2(w * 0.5f, h * 0.5f), size = Mathf.Max(w, h), rotation = 0f };

        /// <summary>Crop pixel (continuous, 0..outSize) → image pixel.</summary>
        public static Affine2 CropToImage(Roi r, int outSize)
        {
            float c = Mathf.Cos(r.rotation), s = Mathf.Sin(r.rotation), k = r.size / outSize, h = outSize * 0.5f;
            return new Affine2
            {
                a = c * k, b = -s * k, tx = r.center.x - (c * h - s * h) * k,
                c = s * k, d = c * k, ty = r.center.y - (s * h + c * h) * k,
            };
        }

        /// <summary>Upright image pixel → texture UV (0..1, v up), folding in rotation and flips.</summary>
        public static Affine2 ImageToUV(SourceOrientation o)
        {
            float tw = o.textureWidth, th = o.textureHeight;
            // upright (x, y) -> stored pixel (sx, sy), y down
            Affine2 toStored = o.rotation switch
            {
                90 => new Affine2 { a = 0, b = 1, tx = 0, c = -1, d = 0, ty = th },
                180 => new Affine2 { a = -1, b = 0, tx = tw, c = 0, d = -1, ty = th },
                270 => new Affine2 { a = 0, b = -1, tx = tw, c = 1, d = 0, ty = 0 },
                _ => new Affine2 { a = 1, b = 0, tx = 0, c = 0, d = 1, ty = 0 },
            };
            var toUv = o.verticallyMirrored
                ? new Affine2 { a = 1f / tw, b = 0, tx = 0, c = 0, d = 1f / th, ty = 0 }
                : new Affine2 { a = 1f / tw, b = 0, tx = 0, c = 0, d = -1f / th, ty = 1 };
            return Affine2.Compose(toUv, toStored);
        }

        /// <summary>Index of the highest raw score (scores are logits).</summary>
        public static int ArgMax(ReadOnlySpan<float> scores, out float best)
        {
            int bi = 0;
            best = float.NegativeInfinity;
            for (int i = 0; i < scores.Length; i++)
                if (scores[i] > best) { best = scores[i]; bi = i; }
            return bi;
        }

        /// <summary>Decode a detector keypoint (k = 0..3) of anchor i into detector-input pixels.</summary>
        public static Vector2 DecodeKeypoint(ReadOnlySpan<float> boxes, float[] anchors, int i, int k)
        {
            int o = i * BoxStride + 4 + k * 2;
            float ax = anchors[i * 4], ay = anchors[i * 4 + 1], aw = anchors[i * 4 + 2], ah = anchors[i * 4 + 3];
            return new Vector2((boxes[o] / DetSize * aw + ax) * DetSize, (boxes[o + 1] / DetSize * ah + ay) * DetSize);
        }

        public static float[] ParseAnchors(string csv)
        {
            var lines = csv.Split('\n');
            var list = new System.Collections.Generic.List<float>(AnchorCount * 4);
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                foreach (var part in line.Split(','))
                    list.Add(float.Parse(part, System.Globalization.CultureInfo.InvariantCulture));
            }
            return list.ToArray();
        }
    }
}

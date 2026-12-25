using UnityEngine;

namespace Kinetik.Tracking
{
    /// <summary>
    /// Two-player tracking (round 7): the camera picture is split into a left and a right half, one
    /// player in each. Everything here is in upright image pixels (origin top-left, not mirrored).
    /// The view is mirrored, so player 1 (the left of the screen) is the RIGHT half of the image.
    ///  • The person finder sees only its own half (the rest is blanked).
    ///  • The body crop is blanked from one shoulder width past the middle, so the neighbour never
    ///    pulls tracking across, while your own reaching hand still counts.
    ///  • The fence drops a half whose body centre sits well over the middle for a few readings in a
    ///    row, or that is reading the same person as the other half; it then looks again.
    /// </summary>
    public static class SplitFence
    {
        /// <summary>Over the middle by more than this many shoulder widths counts as a strike.</summary>
        public const float OverSW = 0.5f;
        /// <summary>Strikes in a row that drop the half.</summary>
        public const int Strikes = 3;
        /// <summary>Two body centres closer than this (shoulder widths) are the same person.</summary>
        public const float SameSW = 0.6f;
        /// <summary>An empty half looks for a person at most this often.</summary>
        public const double RetrySeconds = 0.25;
        /// <summary>The body crop may see this many shoulder widths past the middle.</summary>
        public const float MarginSW = 1f;
        /// <summary>Shoulder width as a share of a body crop's side, before a shoulder width is known.</summary>
        public const float SwPerRoi = 0.18f;

        /// <summary>Slot 0 = player 1 = right half of the image (left of the mirrored screen).</summary>
        public static Rect HalfRect(int slot, int w, int h) =>
            slot == 0 ? new Rect(w * 0.5f, 0, w * 0.5f, h) : new Rect(0, 0, w * 0.5f, h);

        /// <summary>The half widened past the middle by <paramref name="marginPx"/>, for the body crop.</summary>
        public static Rect LandmarkRect(int slot, int w, int h, float marginPx)
        {
            float m = Mathf.Clamp(marginPx, 0f, w * 0.5f);
            return slot == 0 ? new Rect(w * 0.5f - m, 0, w * 0.5f + m, h) : new Rect(0, 0, w * 0.5f + m, h);
        }

        /// <summary>The finder's square over a half (the half-image version of BlazeMath.Letterbox).</summary>
        public static Roi DetectBox(Rect half) =>
            new Roi { center = half.center, size = Mathf.Max(half.width, half.height), rotation = 0f };

        /// <summary>An image rectangle as a texture-uv clip (min u, min v, max u, max v). The image→uv map only
        /// turns by quarter turns and flips, so a rectangle stays a rectangle.</summary>
        public static Vector4 ClipUv(Rect r, Affine2 imageToUv)
        {
            var a = imageToUv.Apply(new Vector2(r.xMin, r.yMin));
            var b = imageToUv.Apply(new Vector2(r.xMax, r.yMax));
            return new Vector4(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }

        public static readonly Vector4 Whole = new Vector4(0f, 0f, 1f, 1f);

        /// <summary>Is image x inside this slot's own half?</summary>
        public static bool InHalf(int slot, float x, int w) => slot == 0 ? x >= w * 0.5f : x <= w * 0.5f;

        /// <summary>Is the body centre over the middle, into the other half, by more than <see cref="OverSW"/>?</summary>
        public static bool OverMidline(int slot, float x, int w, float swPx)
        {
            float mid = w * 0.5f, k = OverSW * Mathf.Max(swPx, 1f);
            return slot == 0 ? x < mid - k : x > mid + k;
        }

        /// <summary>Two body centres this close are one person read twice.</summary>
        public static bool SamePerson(Vector2 a, Vector2 b, float swPx) =>
            Vector2.Distance(a, b) < SameSW * Mathf.Max(swPx, 1f);

        /// <summary>
        /// Same person in both halves: which slot to drop. The one whose body centre isn't in its own
        /// half; if both are (someone standing on the middle), player 2's.
        /// </summary>
        public static int DropForSame(float x0, float x1, int w)
        {
            bool in0 = InHalf(0, x0, w), in1 = InHalf(1, x1, w);
            if (!in0 && in1) return 0;
            return 1;
        }

        /// <summary>Counts strikes in a row; true (and starts again) on the one that drops the half.</summary>
        public sealed class StrikeCounter
        {
            public int Count { get; private set; }
            public bool Add(bool strike)
            {
                Count = strike ? Count + 1 : 0;
                if (Count < Strikes) return false;
                Count = 0;
                return true;
            }
            public void Reset() => Count = 0;
        }
    }
}

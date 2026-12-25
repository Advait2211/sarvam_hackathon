using Kinetik.Tracking;
using UnityEngine;

namespace Kinetik.Moves
{
    // Part of BodyTracker (see BodyTracker.cs): the feet, for jump detection (round 8).
    public sealed partial class BodyTracker
    {
        /// <summary>
        /// The lower foot's lowest seen point (view y): per foot the lower of the heel and the toe, then the lower foot.
        /// NaN unless both feet have a heel or toe in view; <paramref name="seen"/> says which.
        /// </summary>
        public float FootY(out bool seen)
        {
            float l = LowestOf(J.LHeel, J.LFoot), r = LowestOf(J.RHeel, J.RFoot);
            seen = !float.IsNaN(l) && !float.IsNaN(r);
            return seen ? Mathf.Max(l, r) : float.NaN;
        }

        /// <summary>Seen in this very frame: a point that blurred keeps its last position for a moment and must not pin the floor line.</summary>
        bool SeenNow(J j) => Visible(j) && SeenAt(j) == Time;

        float LowestOf(J a, J b)
        {
            float y = float.NaN;
            if (SeenNow(a)) y = P(a).y;
            if (SeenNow(b)) y = float.IsNaN(y) ? P(b).y : Mathf.Max(y, P(b).y);
            return y;
        }
    }
}

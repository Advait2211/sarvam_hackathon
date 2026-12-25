using UnityEngine;

namespace Kinetik.Moves
{
    /// <summary>Which line the Set up screen shows: the first case that matches.</summary>
    public enum SetupHint { Check, LowerHands, RaiseHands, HoldStill, HandsOut }

    /// <summary>The pure parts of the Set up screen (round 8): the hint line and the zone outline, so they can be tested without a screen.</summary>
    public static class SetupFlow
    {
        /// <summary>
        /// (a) not all green: the check's hint; (b) green but the hands not yet seen down: lower them; (c) hands up and out of frame:
        /// step back; (d) no fresh quiet measurement yet: hold still; (e) otherwise raise both hands.
        /// </summary>
        public static SetupHint Pick(bool allGreen, bool handsDownSeen, bool raiseAllowed = true, bool handsOut = false) =>
            !allGreen ? SetupHint.Check : !handsDownSeen ? SetupHint.LowerHands : handsOut ? SetupHint.HandsOut
            : !raiseAllowed ? SetupHint.HoldStill : SetupHint.RaiseHands;

        /// <summary>Cached names for the log (no per-frame string building).</summary>
        public static readonly string[] KindNames = System.Enum.GetNames(typeof(HintKind));
        public static readonly string[] HintNames = System.Enum.GetNames(typeof(SetupHint));

        /// <summary>
        /// The Back gesture on Set up: both wrists seen below the shoulders (a hands-up start is never mistaken for it).
        /// The crossing itself is the tracker's forearms-intersect hold.
        /// </summary>
        public static bool WristsBelowShoulders(in SetupView v) =>
            v.present && v.lWristV && v.rWristV && v.lWrist.y > v.shoulderMid.y && v.rWrist.y > v.shoulderMid.y;

        public static string Text(SetupHint h, string checkHint, bool resume) => h switch
        {
            SetupHint.Check => checkHint,
            SetupHint.LowerHands => "Lower your hands",
            SetupHint.HoldStill => "Hands down, hold still",
            SetupHint.HandsOut => "Step back so your raised hands fit",
            _ => resume ? "Raise both hands to carry on" : "Raise both hands to start",
        };

        // How far from the camera each zone needs you, for a laptop camera (estimated from the torso limits, 2026-12-22). The only place
        // the metres are written. Constants, so every text built from them is one cached string (Set up compares its hint by reference).
        const string UpperDistance = "about 1.5 m", ReachDistance = "about 2.5 m", FullDistance = "about 3 m";
        const string UpperSpace = "Close up", ReachSpace = "Some space", FullSpace = "Big space";

        /// <summary>The "Step back" hint of the Full zone.</summary>
        public const string StepBackFull = "Step back, " + FullDistance + " from the camera";

        public static string Subtitle(BodyZone zone) => zone switch
        {
            BodyZone.Full => "Whole body in view, head to feet. Stand " + FullDistance + " from the camera.",
            BodyZone.Reach => "Hands raised down to your knees in view, with room to reach to each side. Stand " + ReachDistance + " from the camera; your feet can be cut off.",
            _ => "Head to hips in view, close to the camera (" + UpperDistance + ") so the screen is readable. Sitting is fine.",
        };

        public static string Distance(BodyZone zone) => zone switch { BodyZone.Full => FullDistance, BodyZone.Reach => ReachDistance, _ => UpperDistance };

        /// <summary>The space a game needs, on its menu card, so you know before you pick it.</summary>
        public static string SpaceLabel(BodyZone zone) => zone switch { BodyZone.Full => FullSpace, BodyZone.Reach => ReachSpace, _ => UpperSpace };

        /// <summary>The same with the distance, on How to play.</summary>
        public static string SpaceDetail(BodyZone zone) => zone switch
        {
            BodyZone.Full => FullSpace + ": stand " + FullDistance + " from the camera",
            BodyZone.Reach => ReachSpace + ": stand " + ReachDistance + " from the camera",
            _ => UpperSpace + ": " + UpperDistance + " from the camera, sitting is fine",
        };

        /// <summary>Why the count went back to Set up, in plain words.</summary>
        public static string DriftText(DriftReason r) => r switch
        {
            DriftReason.Gone => "You left the view",
            DriftReason.PartLost => "Part of you left the view",
            DriftReason.Moved => "You stepped out of the box",
            DriftReason.Size => "You moved closer or further from the camera",
            DriftReason.Height => "You moved up or down",
            _ => "",
        };

        /// <summary>
        /// The box the game needs, in body units (image heights, mirrored, y down), at your current centre and width:
        /// from the top of the head (a little above the nose) to the hips (Upper) or the feet (Full); Reach is taller (room for raised
        /// hands) and wider (arm's reach each side), down to the knee line.
        /// </summary>
        public static void ZoneBox(in SetupView v, in SetupCheck c, out Vector2 min, out Vector2 max, BodyZone zone = BodyZone.Upper, float downT = 0f)
        {
            float T = Mathf.Max(v.t, 1e-3f);
            bool reach = zone == BodyZone.Reach;
            // The same torso the check used for the side room (the hands-down one, when the memory has it).
            float reachT = downT > 0f ? downT : T;
            float halfW = reach ? Framing.ReachHalfWidth(v.sw, reachT) : Mathf.Max(v.sw, 0.05f) * 1.7f;
            float top = c.topMargin - (reach ? Framing.ReachAboveT : 0.4f) * T;
            float bottom = 1f - c.bottomMargin;
            float cx = v.center.x;
            min = new Vector2(cx - halfW, Mathf.Max(0f, top));
            max = new Vector2(cx + halfW, Mathf.Min(1f, bottom));
        }
    }
}

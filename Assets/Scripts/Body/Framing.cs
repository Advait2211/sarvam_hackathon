using Kinetik.Tracking;
using UnityEngine;

namespace Kinetik.Moves
{
    public enum FrameStatus { NoOne, StepBack, StepCloser, MoveLeft, MoveRight, Good }

    /// <summary>
    /// How much of you a game needs in view: Upper = head to hips, close to the camera (sitting is fine); Reach = raised hands down to the
    /// knees with arm's reach to each side, feet may be cut off (Pop Rush); Full = head to feet.
    /// </summary>
    public enum BodyZone { Upper, Reach, Full }

    public enum HintKind { Good, NoOne, StepBack, TiltUp, TiltDown, ComeCloser, MoveLeft, MoveRight, HidingHead, HidingShoulders, HidingHips, HidingFeet, StandUp }

    /// <summary>The set-up check's answer: one tick per part, one hint, and the numbers behind them (for the session log).</summary>
    public struct SetupCheck
    {
        public bool you, head, shoulders, hips, kneesFeet, centred, allGreen;
        public HintKind kind;
        public string hint;
        /// <summary>Space above the nose and below the lowest needed part, in image heights (negative = cut off).</summary>
        public float topMargin, bottomMargin, roomNeeded, bodyHeight;
        /// <summary>Torso length and body centre x as a fraction of the image width.</summary>
        public float t, cx;
    }

    /// <summary>
    /// What the last check decided about each margin limit, so a margin sitting right on a limit does not flicker:
    /// to turn green a margin must pass its limit by <see cref="Framing.Hysteresis"/>, to turn red it must fall short by as much.
    /// A fresh one (default) judges by the plain limit.
    /// </summary>
    public struct FrameMemory
    {
        public bool known, topOk, bottomOk, tiltUp, tiltDown, closeOk, leftOk, rightOk, fits;
        /// <summary>Set by the caller before each check: a both-hands-up hold is in progress.</summary>
        public bool holding;
        /// <summary>Torso length on the last frame with the hands down (0 = none yet): the top margin's room uses it while the hands are up.</summary>
        public float downT;
    }

    /// <summary>Is the player standing where the camera can see what this game needs?</summary>
    public static class Framing
    {
        /// <summary>Tilt hints say "screen" on a laptop and "camera" on a phone.</summary>
        public static readonly bool IsMac =
#if UNITY_STANDALONE_OSX
            true;
#else
            false;
#endif

        public const float MaxBodyHeight = 0.95f, MinT = 0.09f, MinCx = 0.3f, MaxCx = 0.7f, Spare = 0.06f, BottomCut = 0.02f, SeatedKneeT = 0.45f, HipToAnkleT = 1.8f;

        /// <summary>Upper (Rally, cricket) wants the screen readable: a torso at least this long, as a fraction of the image height (round 9).</summary>
        public const float MinTUpper = 0.22f;

        /// <summary>Reach zone (Pop Rush, round 9): room above the nose for raised hands (T), hip to knee (T), margin below the knee (T), and the arm's reach to each side (T, plus half the shoulder width).</summary>
        public const float ReachAboveT = 1.0f, HipToKneeT = 0.9f, KneeMarginT = 0.1f, ReachSideT = 1.4f;

        /// <summary>The torso length a zone needs at least.</summary>
        public static float MinTFor(BodyZone zone) => zone == BodyZone.Upper ? MinTUpper : MinT;

        /// <summary>Half the width the Reach zone needs either side of the body centre, in image heights.</summary>
        public static float ReachHalfWidth(float sw, float t) => 0.5f * sw + ReachSideT * t;

        public const float Hysteresis = 0.015f;

        /// <summary>How far past a limit counts as a gross failure (see <see cref="GrossFail"/>).</summary>
        public const float GrossSlack = 0.06f;

        /// <summary>
        /// A hands-up hold that started from green is cancelled by the check only on a gross failure: the body or its shoulders lost,
        /// a margin more than 0.06 past its limit, or stepping out of the zone (centre or size). Raising both hands moves the head and
        /// shoulders by a few hundredths, which used to turn a borderline top red and cancel the hold (2026-11-29 20:16, 11:28).
        /// </summary>
        public static bool GrossFail(in SetupCheck c) =>
            !c.you || !c.shoulders
            || c.topMargin - c.roomNeeded < -GrossSlack || c.bottomMargin - BottomCut < -GrossSlack
            || c.cx < MinCx - GrossSlack || c.cx > MaxCx + GrossSlack || c.bodyHeight > MaxBodyHeight + GrossSlack;

        /// <summary>The Set up rules' "green": the shown all-green, or, while a hold is under way, anything short of a gross failure.</summary>
        public static bool HoldOk(bool shownGreen, bool holding, in SetupCheck c) => shownGreen || (holding && !GrossFail(c));

        public static SetupCheck Check(in SetupView v, BodyZone zone) => Check(v, zone, IsMac);

        public static SetupCheck Check(in SetupView v, BodyZone zone, bool mac)
        {
            var mem = default(FrameMemory);
            return Check(v, zone, mac, ref mem);
        }

        /// <summary>One side of a limit with a dead band: was <paramref name="on"/> last time; stays put until the value is 0.015 past the limit.</summary>
        static bool Past(bool known, bool on, float value, float limit) =>
            !known ? value >= limit : on ? value > limit - Hysteresis : value > limit + Hysteresis;

        /// <summary>The check with memory: pass the same <paramref name="mem"/> every frame of one Set up screen (a new one when it opens).</summary>
        public static SetupCheck Check(in SetupView v, BodyZone zone, bool mac, ref FrameMemory mem)
        {
            var c = new SetupCheck { you = v.present, t = v.t };
            if (!v.present) { c.kind = HintKind.NoOne; c.hint = "Step into view"; return c; }
            bool full = zone == BodyZone.Full, reach = zone == BodyZone.Reach;
            float T = Mathf.Max(v.t, 1e-3f);
            float shY = v.shoulderMid.y;
            // Raising both hands lifts the shoulders: the torso reads ~16 % longer and the room above the nose grows by ~0.04, more than
            // the dead band, so the hold itself turned the top red and cancelled itself (2026-11-29 20:16, 11:28). While the hands are up
            // (a hold in progress, or a wrist above the shoulders), the room is sized from the torso of the last hands-down frame.
            bool handsUp = mem.holding || (v.lWristV && v.lWrist.y < shY) || (v.rWristV && v.rWrist.y < shY);
            if (!handsUp) mem.downT = T;
            float roomT = handsUp && mem.downT > 0f ? mem.downT : T;
            c.roomNeeded = (full ? 0.5f : reach ? ReachAboveT : 0.7f) * roomT + 0.02f;
            // Unseen parts are guessed from the torso: nose 0.6 T above the shoulders, hip to ankle 1.8 T.
            float noseY = v.noseV ? v.nose.y : shY - 0.6f * T;
            float bottom;
            if (full)
            {
                if (v.lAnkleV || v.rAnkleV) bottom = Mathf.Max(v.lAnkleV ? v.lAnkle.y : -9f, v.rAnkleV ? v.rAnkle.y : -9f);
                else if (v.HipsV) bottom = v.hipMid.y + HipToAnkleT * T;
                else bottom = shY + T + HipToAnkleT * T;
            }
            else if (reach)
            {
                // The lower knee plus a margin; with the knees unseen, a knee line guessed from the hips (or the shoulders).
                if (v.lKneeV || v.rKneeV) bottom = Mathf.Max(v.lKneeV ? v.lKnee.y : -9f, v.rKneeV ? v.rKnee.y : -9f) + KneeMarginT * T;
                else bottom = (v.HipsV ? v.hipMid.y : shY + T) + (HipToKneeT + KneeMarginT) * T;
            }
            else bottom = v.HipsV ? v.hipMid.y : shY + T;
            c.topMargin = noseY;
            c.bottomMargin = 1f - bottom;
            c.bodyHeight = bottom - noseY;
            c.cx = v.center.x / Mathf.Max(v.aspect, 1e-3f);
            bool topOk = Past(mem.known, mem.topOk, c.topMargin, c.roomNeeded);
            bool bottomOk = Past(mem.known, mem.bottomOk, c.bottomMargin, BottomCut);
            bool tiltUp = Past(mem.known, mem.tiltUp, c.bottomMargin, Spare);
            bool tiltDown = Past(mem.known, mem.tiltDown, c.topMargin, c.roomNeeded + Spare);
            // Torso long enough for the zone (Upper: close enough that the HUD is readable), and room to reach to each side (Reach).
            bool closeOk = Past(mem.known, mem.closeOk, v.t, MinTFor(zone));
            float reachW = ReachHalfWidth(v.sw, roomT);   // the hands-down torso while the hands are up (raising them grows T ~16 %)
            bool leftOk = !reach || Past(mem.known, mem.leftOk, v.center.x - reachW, 0f);
            bool rightOk = !reach || Past(mem.known, mem.rightOk, v.aspect - (v.center.x + reachW), 0f);
            // Could any tilt fit this body? The room above, the body and the bottom edge together must be no taller than the picture.
            bool fits = Past(mem.known, mem.fits, 1f - (c.roomNeeded + c.bodyHeight + BottomCut), 0f);
            mem.closeOk = closeOk; mem.leftOk = leftOk; mem.rightOk = rightOk; mem.fits = fits;
            mem.known = true; mem.topOk = topOk; mem.bottomOk = bottomOk; mem.tiltUp = tiltUp; mem.tiltDown = tiltDown;
            bool topCut = !topOk, bottomCut = !bottomOk;
            c.head = v.noseV && !topCut;
            c.shoulders = v.ShouldersV;
            c.hips = v.HipsV;
            bool feetSeen = v.KneesV && v.AnklesV;
            c.kneesFeet = !full || feetSeen;
            c.centred = c.cx >= MinCx && c.cx <= MaxCx && leftOk && rightOk;

            HintKind k;
            if (c.bodyHeight > MaxBodyHeight) k = HintKind.StepBack;
            // Too big for the picture: a tilt would only cut off the other end (2026-12-08: "tilt forward" <-> "step back" once a second,
            // standing still). Asked only when something is cut, so this rule can never turn a green check red.
            else if ((topCut || bottomCut) && !fits) k = HintKind.StepBack;
            else if (topCut && tiltUp) k = HintKind.TiltUp;
            else if (bottomCut && tiltDown) k = HintKind.TiltDown;
            else if (topCut || bottomCut) k = HintKind.StepBack;
            else if (!closeOk) k = HintKind.ComeCloser;
            // View space is mirrored: a body on the screen's left needs to move to its right (same as the old check).
            else if (c.cx < MinCx) k = HintKind.MoveRight;
            else if (c.cx > MaxCx) k = HintKind.MoveLeft;
            else if (!leftOk && !rightOk) k = HintKind.StepBack;
            else if (!leftOk) k = HintKind.MoveRight;
            else if (!rightOk) k = HintKind.MoveLeft;
            else if (!v.noseV) k = HintKind.HidingHead;
            else if (!c.shoulders) k = HintKind.HidingShoulders;
            else if (!c.hips) k = HintKind.HidingHips;
            else if (full && !feetSeen) k = HintKind.HidingFeet;
            else if (full && v.KneesV && (v.lKnee.y + v.rKnee.y) * 0.5f - v.hipMid.y < SeatedKneeT * T) k = HintKind.StandUp;
            else k = HintKind.Good;
            c.kind = k;
            c.allGreen = k == HintKind.Good;
            c.hint = Text(k, full, mac);
            return c;
        }

        public static string Text(HintKind k, bool full, bool mac) => k switch
        {
            HintKind.NoOne => "Step into view",
            HintKind.StepBack => full ? SetupFlow.StepBackFull : "Step back so you fit",
            HintKind.TiltUp => mac ? "Tilt the screen back" : "Tilt the camera up",
            HintKind.TiltDown => mac ? "Tilt the screen forward" : "Tilt the camera down",
            HintKind.ComeCloser => "Come closer",
            HintKind.MoveLeft => "Move left",
            HintKind.MoveRight => "Move right",
            HintKind.HidingHead => "Something's hiding your head",
            HintKind.HidingShoulders => "Something's hiding your shoulders",
            HintKind.HidingHips => "Something's hiding your hips",
            HintKind.HidingFeet => "Something's hiding your feet",
            HintKind.StandUp => "Please stand up",
            _ => "Raise both hands to start",
        };

        /// <summary>The old one-word answer, from the new check (the current screens still use it until the new flow lands).</summary>
        public static FrameStatus Evaluate(BodyTracker b, BodyZone zone)
        {
            switch (Check(SetupView.From(b), zone).kind)
            {
                case HintKind.Good: return FrameStatus.Good;
                case HintKind.NoOne: return FrameStatus.NoOne;
                case HintKind.ComeCloser: return FrameStatus.StepCloser;
                case HintKind.MoveLeft: return FrameStatus.MoveLeft;
                case HintKind.MoveRight: return FrameStatus.MoveRight;
                default: return FrameStatus.StepBack;
            }
        }

        public static string Hint(FrameStatus s) => s switch
        {
            FrameStatus.NoOne => "Step in front of the camera",
            FrameStatus.StepBack => "Step back so your whole body fits",
            FrameStatus.StepCloser => "Come a little closer",
            FrameStatus.MoveLeft => "Move to your left",
            FrameStatus.MoveRight => "Move to your right",
            _ => "Perfect — hold still",
        };
    }
}

using Kinetik.Tracking;
using UnityEngine;

namespace Kinetik.Moves
{
    /// <summary>
    /// Your standing measurements, taken while you stand still, so every game fits your body
    /// (round 5). Why (2026-11-26 log, a tall player): Strike a Pose cut its holes for a 1.45
    /// shoulder-width torso when the player's was 1.65, so they ducked to fit; and Lane Dash Hard
    /// took its standing height in one frame while the player walked back from the laptop (torso
    /// 0.60 of the image instead of 0.33). Now: the median of the last half second of standing
    /// still. All lengths are view units (image heights); ratios are per shoulder width (SW).
    /// </summary>
    public sealed partial class BodyProfile
    {
        /// <summary>Shoulders and hips slower than this (torso lengths per second) count as still.</summary>
        public const float StillSpeedT = 0.3f;
        /// <summary>The window's (p90 - p10) / median of torso and shoulder width must be at most this: a steady body, not a wobbling track.</summary>
        public const float MaxSpread = 0.08f;
        public const int MinSamples = 10;
        /// <summary>Hands count as raised when both wrists are this many torso lengths above the nose, for this long.</summary>
        public const float HandsAboveT = 0.15f, HandsSeconds = 1.0f, HandsDownSeconds = 0.2f, HandsGrace = 0.15f;
        /// <summary>Upper arm + forearm in shoulder widths when nothing better has been seen (Strike a Pose's skeleton: 0.78 + 0.72).</summary>
        public const float DefaultArmPerSW = 1.5f;
        public const float TypicalTorsoPerSW = 1.45f;

        public struct Measure
        {
            public bool valid;
            /// <summary>True when it came from standing still (false: a one-frame fallback).</summary>
            public bool still;
            public double t;
            public float sw, torso, shoulderY, hipY, noseY, centerX;
            /// <summary>The floor line (lower foot, lowest seen point) while standing; NaN when both feet weren't in view.</summary>
            public float floorY;
            public bool hips;

            /// <summary>Torso length in shoulder widths (the typical 1.45 when the hips weren't seen).</summary>
            public float TorsoPerSW => hips && sw > 1e-4f ? torso / sw : TypicalTorsoPerSW;
            /// <summary>Nose height above the shoulder line, in shoulder widths.</summary>
            public float HeadPerSW => sw > 1e-4f ? (shoulderY - noseY) / sw : 0.65f;
        }

        struct Sample { public double t; public float sw, torso, shoulderY, hipY, noseY, centerX, floorY; public bool hips; }

        readonly float[] arms = new float[240];
        int armHead, armCount;
        readonly float[] scratch = new float[256];
        readonly float[] handArms = new float[64];
        int handHead, handCount;
        readonly HoldGesture handsHold = new HoldGesture(HandsSeconds, HandsGrace);
        bool handsOn;

        /// <summary>The measurement this round was sized from (frozen by <see cref="TakeMeasurement"/>).</summary>
        public Measure Taken { get; private set; }
        /// <summary>Both hands have been up long enough.</summary>
        public bool HandsUp { get; private set; }
        public bool HandsOnNow => handsOn;
        /// <summary>Frames each arm was fully seen while both hands were up.</summary>
        public int HandsLSeen { get; private set; }
        public int HandsRSeen { get; private set; }

        /// <summary>A new Get Ready: forget the last one's hands-up arm lengths, the hands rule and the quiet window.</summary>
        public void BeginGetReady()
        {
            handCount = handHead = 0; handCountT = handHeadT = 0;
            HandsUp = false; handsOn = false; HandsLSeen = HandsRSeen = 0;
            handsHold.Reset(); handsDownSeen = false; lowSince = -1;
            BeginStart();
        }

        /// <summary>
        /// A resume after a pause, or a countdown restart: the hands rule and the quiet window start over, but the arm lengths
        /// seen so far stay. <paramref name="handsAlreadyDown"/>: the hands were seen down on this screen already, so only
        /// the hold is needed.
        /// </summary>
        public void BeginResume(bool handsAlreadyDown)
        {
            HandsUp = false; handsOn = false;
            handsHold.Reset(); handsDownSeen = handsAlreadyDown; lowSince = -1;
            BeginStart();
        }

        /// <summary>The hands-up hold starts over (a check went red); "hands seen down" is kept.</summary>
        public void CancelHold()
        {
            HandsUp = false; handsOn = false; handsHold.Reset();
        }

        /// <summary>Freeze <paramref name="m"/> as the measurement the round is sized from (also when it is a live fallback).</summary>
        public void Freeze(in Measure m) { Taken = m; }

        /// <summary>Both wrists below the shoulder line (a wrist out of view counts only when its elbow is seen below the shoulders).</summary>
        public bool HandsDown(BodyTracker b) => HandsLow(SetupView.From(b));

        /// <summary>Somebody else steps in (a 2-player turn): forget the arm and leg lengths seen so far.</summary>
        public void NewPerson() { armHead = armCount = legHead = legCount = 0; }

        public void Reset()
        {
            quietSince = double.NaN; lowSince = -1; handsOn = false;
        }

        /// <summary>Called on every pose: keeps the arm lengths seen (for <see cref="ArmPerSW"/>).</summary>
        public void Update(BodyTracker b) { Arms(b); Legs(b); }

        readonly float[] legs = new float[120];
        int legHead, legCount;

        /// <summary>Enough standing-leg samples to trust <see cref="LegPerT"/>.</summary>
        public bool LegsMeasured => legCount >= 20;

        /// <summary>Hip to ankle (both bones) per torso length, seen standing: the 80th percentile of the last ~4 s of standing legs, else <see cref="Framing.HipToAnkleT"/>. Range 1.2-2.4.</summary>
        public float LegPerT
        {
            get
            {
                if (legCount < 20) return Framing.HipToAnkleT;
                System.Array.Copy(legs, scratch, legCount);
                System.Array.Sort(scratch, 0, legCount);
                return Mathf.Clamp(scratch[Mathf.Min(legCount - 1, (int)(legCount * 0.8f))], 1.2f, 2.4f);
            }
        }

        /// <summary>Called on every pose: a standing leg fully seen (knees below the hips, ankles below the knees) adds a sample.</summary>
        void Legs(BodyTracker b)
        {
            if (!b.Present || !b.HipsVisible) return;
            float T = Mathf.Max(b.T, 1e-3f);
            void One(J h, J k, J a)
            {
                if (!b.Visible(k) || !b.Visible(a)) return;
                Vector2 ph = b.P(h), pk = b.P(k), pa = b.P(a);
                if (pk.y < ph.y + 0.25f * T || pa.y < pk.y + 0.25f * T) return;
                float len = (Vector2.Distance(ph, pk) + Vector2.Distance(pk, pa)) / T;
                if (len < 1.0f || len > 3f) return;
                legs[legHead] = len;
                legHead = (legHead + 1) % legs.Length;
                if (legCount < legs.Length) legCount++;
            }
            One(J.LHip, J.LKnee, J.LAnkle);
            One(J.RHip, J.RKnee, J.RAnkle);
        }

        /// <summary>
        /// Arm length (shoulder to wrist) per torso length: the median of the hands-up samples (shoulder width narrows with raised arms,
        /// the torso doesn't), else the shoulder-width measure over the typical torso.
        /// </summary>
        public float ArmPerT
        {
            get
            {
                if (handCountT >= 6)
                {
                    System.Array.Copy(handArmsT, scratch, handCountT);
                    System.Array.Sort(scratch, 0, handCountT);
                    return Mathf.Clamp(scratch[handCountT / 2], 0.7f, 1.7f);
                }
                float tps = Taken.valid && Taken.hips ? Taken.TorsoPerSW : TypicalTorsoPerSW;
                return ArmPerSW / tps;
            }
        }

        /// <summary>Upper arm + forearm, when the whole arm is seen: the longest ones are the arm lying flat to the camera.</summary>
        void Arms(BodyTracker b)
        {
            if (!b.Present) return;
            float sw = Mathf.Max(b.SW, 1e-3f);
            void One(J s, J e, J w)
            {
                if (!b.Visible(s) || !b.Visible(e) || !b.Visible(w)) return;
                float len = (Vector2.Distance(b.P(s), b.P(e)) + Vector2.Distance(b.P(e), b.P(w))) / sw;
                if (len < 0.6f || len > 3f) return;
                arms[armHead] = len;
                armHead = (armHead + 1) % arms.Length;
                if (armCount < arms.Length) armCount++;
            }
            One(J.LShoulder, J.LElbow, J.LWrist);
            One(J.RShoulder, J.RElbow, J.RWrist);
        }

        /// <summary>
        /// Arm length (shoulder to wrist) in shoulder widths, 1.2-2.2: the median of the Get Ready
        /// hands-up samples when there are at least 6 (arms raised in view, measured on purpose),
        /// else the 90th percentile of every arm seen, else the default.
        /// </summary>
        public float ArmPerSW => Arm(out _);
        /// <summary>Where <see cref="ArmPerSW"/> comes from: hands_up, p90 or default.</summary>
        public string ArmSource { get { Arm(out var src); return src; } }

        float Arm(out string src)
        {
            if (handCount >= 6)
            {
                src = "hands_up";
                System.Array.Copy(handArms, scratch, handCount);
                System.Array.Sort(scratch, 0, handCount);
                return Mathf.Clamp(scratch[handCount / 2], 1.2f, 2.2f);
            }
            if (armCount < 30) { src = "default"; return DefaultArmPerSW; }
            src = "p90";
            System.Array.Copy(arms, scratch, armCount);
            System.Array.Sort(scratch, 0, armCount);
            return Mathf.Clamp(scratch[Mathf.Min(armCount - 1, (int)(armCount * 0.9f))], 1.2f, 2.2f);
        }

    }
}

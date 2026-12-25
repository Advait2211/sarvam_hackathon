using Kinetik.Moves;
using Kinetik.Tracking;
using UnityEngine;

namespace Kasrat.Coach
{
    /// <summary>
    /// How you look standing still: the ruler every exercise measures with, so the same limits fit any height and distance.
    /// All lengths are image heights.
    /// </summary>
    public struct Baseline
    {
        public bool valid;
        /// <summary>Shoulders to hips, shoulder width.</summary>
        public float torso, sw;
        /// <summary>Hips down to the ankles and to the knees; 0 when the legs weren't in view.</summary>
        public float leg, thigh;
        /// <summary>Between the ankles.</summary>
        public float stance;
        /// <summary>Shoulder to wrist along the arm.</summary>
        public float arm;
        public bool Legs => leg > 0f;
    }

    /// <summary>One camera reading, as the exercises see it: the tracker's body plus the standing ruler.</summary>
    public readonly struct BodyRead
    {
        public readonly BodyTracker b;
        public readonly Baseline std;
        public readonly double t;

        public BodyRead(BodyTracker b, in Baseline std) { this.b = b; this.std = std; t = b.Time; }

        public Vector2 P(J j) => b.P(j);
        public bool Seen(J j) => b.Visible(j);
        public bool Seen(J l, J r) => b.Visible(l) && b.Visible(r);

        /// <summary>Upper body: shoulders and hips.</summary>
        public bool Trunk => b.Present && Seen(J.LShoulder, J.RShoulder) && b.HipsVisible;
        /// <summary>Knees and ankles of both legs.</summary>
        public bool LegsSeen => b.HipsVisible && Seen(J.LKnee, J.RKnee) && Seen(J.LAnkle, J.RAnkle);

        /// <summary>How far the hips have sunk toward the ankles: 0 standing, about 0.5 with the thighs level. NaN without the legs.</summary>
        public float Crouch => LegsSeen && std.Legs ? 1f - ((P(J.LAnkle).y + P(J.RAnkle).y) * 0.5f - b.HipMid.y) / std.leg : float.NaN;

        /// <summary>Between the ankles, in shoulder widths.</summary>
        public float StanceSW => LegsSeen ? Mathf.Abs(P(J.LAnkle).x - P(J.RAnkle).x) / std.sw : float.NaN;

        /// <summary>
        /// Height of the hand. The wrist when it is seen, else carried on along the upper arm: with raised arms the hands are often
        /// above the picture (or beside it, on an upright phone) while the elbow is still inside.
        /// </summary>
        public float HandY(bool left)
        {
            J w = left ? J.LWrist : J.RWrist, e = left ? J.LElbow : J.RElbow, s = left ? J.LShoulder : J.RShoulder;
            if (Seen(w)) return P(w).y;
            return Seen(e) && Seen(s) ? P(e).y + 0.85f * (P(e).y - P(s).y) : float.NaN;
        }

        /// <summary>The elbow's inside angle in degrees (180 = straight arm). NaN when part of the arm is out of view.</summary>
        public float ElbowDeg(bool left)
        {
            J w = left ? J.LWrist : J.RWrist, e = left ? J.LElbow : J.RElbow, s = left ? J.LShoulder : J.RShoulder;
            if (!Seen(w) || !Seen(e) || !Seen(s)) return float.NaN;
            return Vector2.Angle(P(s) - P(e), P(w) - P(e));
        }
    }

    /// <summary>
    /// Learns the <see cref="Baseline"/> while you stand still (the 3-2-1), then keeps it honest during the set: stepping nearer or
    /// farther changes every length in the picture, so whenever you stand calmly it follows. A deep squat held still is never
    /// mistaken for standing. No allocation per reading.
    /// </summary>
    public sealed class BaselineLearner
    {
        const int N = 45;                       // about 1.5 s of readings
        const float StandingCrouch = 0.12f, DriftCrouch = 0.28f, CalmSpeedT = 0.35f;
        const float CalmSeconds = 0.6f, DriftSeconds = 2f, FollowSeconds = 0.8f;

        readonly float[] torso = new float[N], sw = new float[N], leg = new float[N], thigh = new float[N], stance = new float[N], sort = new float[N];
        int head, count, legCount;
        double lastT = -1;
        Vector2 lastHip;
        float speed, calm;

        public void Reset() { head = count = legCount = 0; lastT = -1; speed = calm = 0f; }

        static void Lengths(BodyTracker b, out bool legs, out float leg, out float thigh, out float stance)
        {
            legs = b.Visible(J.LKnee) && b.Visible(J.RKnee) && b.Visible(J.LAnkle) && b.Visible(J.RAnkle);
            leg = (b.P(J.LAnkle).y + b.P(J.RAnkle).y) * 0.5f - b.HipMid.y;
            thigh = (b.P(J.LKnee).y + b.P(J.RKnee).y) * 0.5f - b.HipMid.y;
            stance = Mathf.Abs(b.P(J.LAnkle).x - b.P(J.RAnkle).x);
            if (leg < 0.3f * b.T) legs = false;   // sitting, or the ankles were guessed badly
        }

        /// <summary>One reading while you stand still.</summary>
        public void Learn(BodyTracker b)
        {
            if (!b.Present || !b.HipsVisible) return;
            Lengths(b, out bool legs, out float l, out float th, out float st);
            torso[head] = Vector2.Distance(b.ShoulderMid, b.HipMid); sw[head] = b.SW;
            leg[head] = legs ? l : float.NaN; thigh[head] = legs ? th : float.NaN; stance[head] = legs ? st : float.NaN;
            head = (head + 1) % N;
            if (count < N) count++;
        }

        float Median(float[] v)
        {
            int k = 0;
            for (int i = 0; i < count; i++) if (!float.IsNaN(v[i])) sort[k++] = v[i];
            if (k < 3) return 0f;
            System.Array.Sort(sort, 0, k);
            return sort[k / 2];
        }

        /// <summary>The middle value of what was seen, so one bad reading doesn't matter. Not valid with fewer than 5 readings.</summary>
        public Baseline Result(float armPerTorso)
        {
            float T = Median(torso);
            return new Baseline
            {
                valid = count >= 5 && T > 0f, torso = T, sw = Mathf.Max(Median(sw), 1e-3f),
                leg = Median(leg), thigh = Median(thigh), stance = Median(stance), arm = armPerTorso * T,
            };
        }

        /// <summary>During the set: follow slow changes of distance while you stand calmly.</summary>
        public void Follow(BodyTracker b, ref Baseline s)
        {
            if (!s.valid || !s.Legs || !b.Present || !b.HipsVisible) { lastT = -1; calm = 0f; return; }
            double t = b.Time;
            float dt = lastT < 0 ? 0f : (float)(t - lastT);
            var hip = b.HipMid;
            if (dt <= 0f || dt > 0.3f) { lastT = t; lastHip = hip; calm = 0f; return; }
            speed = Mathf.Lerp(speed, (hip - lastHip).magnitude / dt / s.torso, Ema.Rate(0.5f, dt));
            lastT = t; lastHip = hip;
            Lengths(b, out bool legs, out float l, out float th, out _);
            bool level = legs && Mathf.Abs(b.P(J.LAnkle).y - b.P(J.RAnkle).y) < 0.2f * s.torso;   // both feet down
            if (!level || speed > CalmSpeedT) { calm = 0f; return; }
            calm += dt;
            float off = Mathf.Abs(1f - l / s.leg);
            if (!(off < StandingCrouch && calm > CalmSeconds) && !(off < DriftCrouch && calm > DriftSeconds)) return;
            float k = 1f - Mathf.Exp(-dt / FollowSeconds), was = s.leg;
            s.leg = Mathf.Lerp(s.leg, l, k);
            s.thigh = Mathf.Lerp(s.thigh, th, k);
            float grow = s.leg / was;             // the whole body changes size together
            s.torso *= grow; s.sw *= grow; s.arm *= grow;
        }
    }
}

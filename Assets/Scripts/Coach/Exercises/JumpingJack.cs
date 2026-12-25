using System.Collections.Generic;
using Kinetik.Moves;
using Kinetik.Tracking;
using UnityEngine;

namespace Kasrat.Coach
{
    /// <summary>
    /// Jumping jacks: hands above the head while the feet jump apart, then both back together. Arms and legs are measured apart, so the
    /// coach can say which half was missing.
    /// </summary>
    public sealed class JumpingJack : Exercise
    {
        /// <summary>Feet apart: this many times your own stance, kept between these shoulder widths.</summary>
        public const float OpenTimes = 1.6f, OpenMinSW = 0.9f, OpenMaxSW = 1.3f;

        public override string Id => "jack";
        public override int Target => 20;
        public override float DemoSeconds => 1.1f;

        // Full = 1 (hands at nose height, or feet at the open width).
        readonly RepCounter rep = new RepCounter(1f, 0.5f, 0.3f);
        float arms, legs;       // the best of this movement

        protected override void OnBegin() { rep.Reset(); arms = legs = 0f; }
        protected override void OnInterrupt() { rep.Cancel(); arms = legs = 0f; }

        public override bool CanSee(in BodyRead r) => r.Trunk && r.Seen(J.LAnkle, J.RAnkle);

        public static float OpenSW(float stanceSW) => Mathf.Clamp(stanceSW * OpenTimes, OpenMinSW, OpenMaxSW);

        public override void Step(in BodyRead r, List<CoachEvent> said)
        {
            // Hands: 0 at the hips, 1 at the nose; the lower hand decides.
            float hip = r.b.HipMid.y, top = r.P(J.Nose).y;
            float hand = Mathf.Max(r.HandY(true), r.HandY(false));
            float a = float.IsNaN(hand) || hip - top < 1e-3f ? float.NaN : Mathf.Max(0f, (hip - hand) / (hip - top));
            // Feet: 0 at your own stance, 1 at the open width.
            float open = OpenSW(r.std.stance / r.std.sw), closed = Mathf.Min(r.std.stance / r.std.sw * 1.1f, open * 0.75f);
            float l = (Mathf.Abs(r.P(J.LAnkle).x - r.P(J.RAnkle).x) / r.std.sw - closed) / (open - closed);
            if (float.IsNaN(a)) return;   // a hand is out of the picture for longer than the tracker bridges

            if (!rep.Moving) arms = legs = 0f;
            arms = Mathf.Max(arms, a); legs = Mathf.Max(legs, l);
            Progress = Mathf.Clamp01(Mathf.Min(a, Mathf.Max(l, 0f)));
            var res = rep.Step(r.t, Mathf.Max(a, l));
            if (res == RepCounter.Result.None || arms < 0.35f) return;   // feet shuffling with the arms down isn't a jack
            if (arms >= 1f && legs >= 1f) Good(r, said);
            else if (arms < 1f && legs >= 1f) Short("arms", Limb.Arms, r, said);
            else if (arms >= 1f) Short("feet", Limb.Legs, r, said);
            else if (rep.Peak >= 0.7f) Short("bigger", Limb.Arms | Limb.Legs, r, said);
        }

        public override void Demo(SyntheticBody s, float u)
        {
            float k = Swing(u), H = s.height, hip = 0.53f, arm = 0.31f;
            s.jump = 0.02f * H * Mathf.Sin(Mathf.PI * Mathf.Clamp01(k)) * (k is > 0.05f and < 0.95f ? 1f : 0f);
            // Arms sweep out to the side and up: 0 = down, 1 = hands together above the head.
            float deg = Mathf.Lerp(8f, 168f, k) * Mathf.Deg2Rad;
            var ls = s.ShoulderPoint(true); var rs = s.ShoulderPoint(false);
            s.leftHand = ls + new Vector2(-Mathf.Sin(deg), Mathf.Cos(deg)) * arm * H;
            s.rightHand = rs + new Vector2(Mathf.Sin(deg), Mathf.Cos(deg)) * arm * H;
            float half = Mathf.Lerp(0.06f, 0.17f, k) * H, y = s.feetY - s.jump - 0.04f * H;
            // The leg is a fixed length, so wide feet sit a little higher in the picture.
            float legLen = (hip - 0.04f) * H, dx = half - 0.06f * H;
            y -= legLen - Mathf.Sqrt(Mathf.Max(0f, legLen * legLen - dx * dx));
            s.leftFoot = new Vector2(s.centerX - half, y); s.rightFoot = new Vector2(s.centerX + half, y);
        }
    }
}

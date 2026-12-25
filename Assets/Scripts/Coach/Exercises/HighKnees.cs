using System.Collections.Generic;
using Kinetik.Moves;
using Kinetik.Tracking;
using UnityEngine;

namespace Kasrat.Coach
{
    /// <summary>
    /// High knees: march or run on the spot, each knee up to hip height, left and right in turn. A knee is measured against the other
    /// knee as well as the hips, so bending both (a squat) never counts.
    /// </summary>
    public sealed class HighKnees : Exercise
    {
        /// <summary>1 = the knee level with the hips. 0.82 leaves the 0.15 torso lengths a tired knee stays below them.</summary>
        public const float Full = 0.82f, Partial = 0.42f, Rest = 0.22f;

        public override string Id => "knees";
        public override ExerciseKind Kind => ExerciseKind.Alternating;
        public override int Target => 30;
        public override float DemoSeconds => 1.6f;

        readonly RepCounter left = new RepCounter(Full, Partial, Rest), right = new RepCounter(Full, Partial, Rest);
        int last;   // -1 left, 1 right: whose turn was the last counted one

        protected override void OnBegin() { left.Reset(); right.Reset(); last = 0; }
        protected override void OnInterrupt() { left.Cancel(); right.Cancel(); }

        public override void Step(in BodyRead r, List<CoachEvent> said)
        {
            if (r.std.thigh <= 0f) return;
            float ly = r.P(J.LKnee).y, ry = r.P(J.RKnee).y, hip = r.b.HipMid.y, th = r.std.thigh;
            float l = Mathf.Min(1f - (ly - hip) / th, (ry - ly) / th), rr = Mathf.Min(1f - (ry - hip) / th, (ly - ry) / th);
            Progress = Mathf.Clamp01(Mathf.Max(l, rr) / Full);
            Side(left, l, -1, Limb.LLeg, r, said);
            Side(right, rr, 1, Limb.RLeg, r, said);
        }

        void Side(RepCounter c, float x, int side, Limb limb, in BodyRead r, List<CoachEvent> said)
        {
            switch (c.Step(r.t, x))
            {
                case RepCounter.Result.Good:
                    if (side == last) { Short("switch", limb == Limb.LLeg ? Limb.RLeg : Limb.LLeg, r, said); break; }
                    last = side;
                    Good(r, said);
                    break;
                case RepCounter.Result.Partial: Short("higher", limb, r, said); break;
            }
        }

        public override void Demo(SyntheticBody s, float u)
        {
            u = Mathf.Repeat(u, 1f);
            bool first = u < 0.5f;
            float k = Swing(first ? u * 2f : u * 2f - 1f), H = s.height;
            s.leftKneeUp = first ? k : 0f; s.rightKneeUp = first ? 0f : k;
            // The opposite arm swings up, like running.
            var ls = s.ShoulderPoint(true); var rs = s.ShoulderPoint(false);
            float up = Mathf.Lerp(0.2f, 0.02f, k), rest = 0.2f;
            s.leftHand = ls + new Vector2(-0.02f, first ? rest : up) * H;
            s.rightHand = rs + new Vector2(0.02f, first ? up : rest) * H;
        }
    }
}

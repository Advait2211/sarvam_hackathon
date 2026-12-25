using System.Collections.Generic;
using Kinetik.Moves;
using Kinetik.Tracking;
using UnityEngine;

namespace Kasrat.Coach
{
    /// <summary>
    /// Overhead press with a full water bottle in each hand: from the shoulders until the arms are straight above the head, and back.
    /// Only the upper body is judged, so it can be done sitting on a chair.
    /// </summary>
    public sealed class BottlePress : Exercise
    {
        /// <summary>Height of the lower hand above the shoulders, in arm lengths.</summary>
        public const float Full = 0.8f, Partial = 0.5f, Rest = 0.3f;
        public const float StraightDeg = 150f;
        /// <summary>One hand higher than the other by this many torso lengths = pressing unevenly.</summary>
        public const float UnevenT = 0.25f;

        public override string Id => "press";
        public override BodyZone Zone => BodyZone.Upper;
        public override int Target => 12;
        public override float DemoSeconds => 2.4f;

        readonly RepCounter rep = new RepCounter(Full, Partial, Rest);
        readonly FormRule even;
        float straight;     // the straightest both elbows have been in this rep

        public BottlePress() { even = Rule("even", Limb.Arms, 2, 0.35f); }

        protected override void OnBegin() { rep.Reset(); straight = 0f; }
        protected override void OnInterrupt() { rep.Cancel(); straight = 0f; }

        public override bool CanSee(in BodyRead r) => r.Trunk && r.Seen(J.LElbow, J.RElbow);

        public override void Step(in BodyRead r, List<CoachEvent> said)
        {
            float l = (r.b.ShoulderMid.y - r.HandY(true)) / r.std.arm, rr = (r.b.ShoulderMid.y - r.HandY(false)) / r.std.arm;
            float x = Mathf.Min(l, rr);
            if (float.IsNaN(x)) return;
            Progress = Mathf.Clamp01(x / Full);
            Check(even, Mathf.Max(l, rr) > Rest && Mathf.Abs(l - rr) * r.std.arm > UnevenT * r.std.torso, r, said);

            if (!rep.Moving) straight = 0f;
            if (x > Partial)
            {
                float e = Mathf.Min(r.ElbowDeg(true), r.ElbowDeg(false));
                // Hands above the picture: the elbow can't be measured, so it isn't held against you.
                straight = Mathf.Max(straight, float.IsNaN(e) ? 180f : e);
            }
            var res = rep.Step(r.t, x);
            if (rep.Bounced)
            {
                dirty = true;
                said.Add(new CoachEvent { kind = CoachKind.Fault, cue = Id + ".lower", limb = Limb.Arms, priority = 1, t = r.t, count = Count });
            }
            if (res == RepCounter.Result.Good && straight >= StraightDeg) Good(r, said);
            else if (res != RepCounter.Result.None) Short("straight", Limb.Arms, r, said);
        }

        public override void Demo(SyntheticBody s, float u)
        {
            float k = Swing(u), H = s.height;
            var ls = s.ShoulderPoint(true); var rs = s.ShoulderPoint(false);
            // Hands beside the shoulders, then up until the arms are straight.
            s.leftHand = ls + Vector2.Lerp(new Vector2(-0.06f, -0.03f), new Vector2(0.02f, -0.315f), k) * H;
            s.rightHand = rs + Vector2.Lerp(new Vector2(0.06f, -0.03f), new Vector2(-0.02f, -0.315f), k) * H;
        }
    }
}

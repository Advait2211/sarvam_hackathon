using System.Collections.Generic;
using Kinetik.Moves;
using Kinetik.Tracking;
using UnityEngine;

namespace Kasrat.Coach
{
    /// <summary>
    /// Squats, read from the hips sinking toward the ankles (from the front the knee angle itself can't be seen).
    /// 0 = standing, about 0.5 = thighs level with the floor.
    /// </summary>
    public sealed class Squat : Exercise
    {
        public const float Full = 0.36f, Partial = 0.18f, Rest = 0.12f;
        /// <summary>Knees closer together than this share of the ankles' distance = caving in.</summary>
        public const float KneeRatio = 0.75f;
        /// <summary>Shoulders-to-hips height under this share of standing = the chest has dropped forward.</summary>
        public const float ChestRatio = 0.7f;

        public override string Id => "squat";
        public override int Target => 12;
        public override float DemoSeconds => 2.6f;

        readonly RepCounter rep = new RepCounter(Full, Partial, Rest);
        readonly FormRule knees, chest;

        public Squat()
        {
            knees = Rule("knees", Limb.Legs, 3);
            chest = Rule("chest", Limb.Torso, 2);
        }

        protected override void OnBegin() => rep.Reset();
        protected override void OnInterrupt() => rep.Cancel();

        public override void Step(in BodyRead r, List<CoachEvent> said)
        {
            float x = r.Crouch;
            if (float.IsNaN(x)) return;
            Progress = Mathf.Clamp01(x / Full);
            bool down = x > 0.2f;
            float ankles = Mathf.Abs(r.P(J.LAnkle).x - r.P(J.RAnkle).x), kneeGap = Mathf.Abs(r.P(J.LKnee).x - r.P(J.RKnee).x);
            // With the feet almost touching the ratio is mostly noise, so it isn't judged.
            Check(knees, down && ankles > 0.4f * r.std.sw && kneeGap < KneeRatio * ankles, r, said);
            Check(chest, down && r.b.HipMid.y - r.b.ShoulderMid.y < ChestRatio * r.std.torso, r, said);

            switch (rep.Step(r.t, x))
            {
                case RepCounter.Result.Good: Good(r, said); break;
                case RepCounter.Result.Partial: Short("lower", Limb.Legs, r, said); break;
            }
        }

        public override void Demo(SyntheticBody s, float u)
        {
            s.duck = Swing(u);
            // Arms reach forward for balance; from the front the hands come up in front of the chest.
            var sh = (s.ShoulderPoint(true) + s.ShoulderPoint(false)) * 0.5f;
            if (s.duck > 0.02f)
            {
                float y = sh.y + Mathf.Lerp(0.32f, 0.08f, s.duck) * s.height, dx = Mathf.Lerp(0.14f, 0.06f, s.duck) * s.height;
                s.leftHand = new Vector2(sh.x - dx, y); s.rightHand = new Vector2(sh.x + dx, y);
            }
            else s.leftHand = s.rightHand = null;
        }
    }
}

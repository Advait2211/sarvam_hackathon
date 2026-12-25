using System.Collections.Generic;
using Kinetik.Moves;
using Kinetik.Tracking;
using UnityEngine;

namespace Kasrat.Coach
{
    /// <summary>
    /// Tree pose (Vrikshasana): stand on one leg with the other foot against it. A clock runs while the foot is up and waits while it is
    /// down; then the same on the other leg.
    /// </summary>
    public sealed class TreePose : Exercise
    {
        /// <summary>One ankle this many torso lengths above the other = foot up; under the second value = down again.</summary>
        public const float UpT = 0.35f, DownT = 0.25f;
        public const float HipTiltDeg = 14f;
        /// <summary>After "now the other leg", the first foot may stay up this long before it is mentioned.</summary>
        const double ChangeSeconds = 4.0;

        public override string Id => "tree";
        public override ExerciseKind Kind => ExerciseKind.Hold;
        public override int Target => 15;
        public override float DemoSeconds => 6f;

        readonly FormRule foot, hips, other;
        int firstFoot;      // -1 left, 1 right: the foot raised first
        int up;             // the foot that is up now, 0 = none
        double lastT, changeT;
        float held;
        bool second, both, lowered;

        public TreePose()
        {
            foot = Rule("foot", Limb.Legs, 2, 0.4f);
            hips = Rule("hips", Limb.Torso, 1, 0.6f);
            other = Rule("other", Limb.Legs, 2, 0.6f);
        }

        public override bool Finished => both;
        /// <summary>Seconds held on both legs together.</summary>
        public float TotalHeld => second ? Target + held : held;
        public bool SecondSide => second;

        protected override void OnBegin() { firstFoot = up = 0; lastT = -1; held = 0f; second = both = lowered = false; }
        protected override void OnInterrupt() { up = 0; lastT = -1; }

        public override void Step(in BodyRead r, List<CoachEvent> said)
        {
            if (both) return;
            float d = (r.P(J.RAnkle).y - r.P(J.LAnkle).y) / r.std.torso;   // positive = the left foot is higher
            int was = up;
            if (Mathf.Abs(d) >= UpT) up = d > 0f ? -1 : 1;
            else if (Mathf.Abs(d) < DownT) up = 0;

            bool wrongFoot = second && up != 0 && up == firstFoot;
            if (up == 0) lowered = true;
            // The foot that was just up needs a moment to come down; raising the same one again is the mistake.
            Check(other, wrongFoot && (lowered || r.t - changeT > ChangeSeconds), r, said);
            bool on = up != 0 && !wrongFoot;
            Check(foot, up == 0 && held > 0f, r, said);
            Vector2 hl = r.P(J.LHip), hr = r.P(J.RHip);
            Check(hips, on && Mathf.Atan2(Mathf.Abs(hl.y - hr.y), Mathf.Abs(hl.x - hr.x)) * Mathf.Rad2Deg > HipTiltDeg, r, said);

            if (on && firstFoot == 0) firstFoot = up;
            double dt = lastT < 0 ? 0 : r.t - lastT;
            lastT = r.t;
            // Changing feet halfway through the first side starts nothing new: the clock follows whichever foot is up.
            if (on && was == up && dt > 0 && dt <= RepCounter.GapSeconds)
            {
                held = Mathf.Min(Target, held + (float)dt);
                if (!second) firstFoot = up;
            }
            Progress = held / Target;
            int s = Mathf.FloorToInt(held + 1e-4f);
            if (s > Count)
            {
                Count = s;
                said.Add(new CoachEvent { kind = CoachKind.HoldSecond, count = s, t = r.t, clean = !dirty });
            }
            if (held < Target - 1e-4f) return;
            if (second) { both = true; return; }
            second = true; lowered = false; changeT = r.t; held = 0f; Count = 0; Progress = 0f;
            foreach (var rule in rules) rule.Reset();
            said.Add(new CoachEvent { kind = CoachKind.SideDone, cue = Id + ".switch", limb = Limb.Legs, priority = 3, t = r.t });
        }

        public override void Demo(SyntheticBody s, float u)
        {
            u = Mathf.Repeat(u, 1f);
            bool left = u < 0.5f;
            float v = left ? u * 2f : u * 2f - 1f, H = s.height;
            float k = Mathf.SmoothStep(0f, 1f, v < 0.15f ? v / 0.15f : v > 0.9f ? (1f - v) / 0.1f : 1f);
            float side = left ? -1f : 1f;
            Vector2 down = new Vector2(s.centerX + side * 0.06f * H, s.feetY - 0.04f * H), at = new Vector2(s.centerX - side * 0.02f * H, s.feetY - 0.27f * H);
            Vector2? foot = k > 0.01f ? Vector2.Lerp(down, at, k) : null;
            s.leftFoot = left ? foot : null; s.rightFoot = left ? null : foot;
            // Palms together at the chest.
            var mid = (s.ShoulderPoint(true) + s.ShoulderPoint(false)) * 0.5f;
            s.leftHand = mid + new Vector2(-0.015f, 0.09f) * H; s.rightHand = mid + new Vector2(0.015f, 0.09f) * H;
        }
    }
}

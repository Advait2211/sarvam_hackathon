using System.Collections.Generic;
using Kinetik.Moves;
using Kinetik.Tracking;
using UnityEngine;

namespace Kasrat.Coach
{
    /// <summary>
    /// One exercise: what counts, what goes wrong, and how it looks done right. To add one, write a class here and list it in
    /// <see cref="ExerciseList"/>; the screens, the counting, the saved history and the tests pick it up from there.
    /// Its words live in Resources/Cues under "id.name", "id.how" and the ids of its corrections.
    /// </summary>
    public abstract class Exercise
    {
        public abstract string Id { get; }
        /// <summary>How much of you the camera must see.</summary>
        public virtual BodyZone Zone => BodyZone.Full;
        public virtual ExerciseKind Kind => ExerciseKind.Reps;
        /// <summary>Reps, or seconds on each side for a hold.</summary>
        public abstract int Target { get; }
        /// <summary>One turn of the demo figure.</summary>
        public virtual float DemoSeconds => 2f;

        /// <summary>Reps so far, or seconds held on this side.</summary>
        public int Count { get; protected set; }
        public virtual bool Finished => Count >= Target;
        /// <summary>How far into the movement you are, 0..1 (the bar on the screen).</summary>
        public float Progress { get; protected set; }

        protected readonly List<FormRule> rules = new();
        /// <summary>A correction was needed since the last rep.</summary>
        protected bool dirty;

        /// <summary>The limbs being held wrongly right now.</summary>
        public Limb Wrong
        {
            get
            {
                var w = Limb.None;
                foreach (var r in rules) if (r.Active) w |= r.limb;
                return w;
            }
        }

        protected FormRule Rule(string cue, Limb limb, int priority, float hold = 0.3f)
        {
            var r = new FormRule(Id + "." + cue, limb, priority, hold);
            rules.Add(r);
            return r;
        }

        /// <summary>A new set.</summary>
        public void Begin()
        {
            Count = 0; Progress = 0f; dirty = false;
            foreach (var r in rules) r.Reset();
            OnBegin();
        }
        protected abstract void OnBegin();

        /// <summary>A pause or lost tracking: the movement under way is unknown, so it is dropped. The count stays.</summary>
        public void Interrupt()
        {
            Progress = 0f; dirty = false;
            foreach (var r in rules) r.Reset();
            OnInterrupt();
        }
        protected abstract void OnInterrupt();

        /// <summary>Are the points this exercise is judged by in view?</summary>
        public virtual bool CanSee(in BodyRead r) => r.Trunk && r.LegsSeen;

        /// <summary>Judge one camera reading; add what the coach noticed to <paramref name="said"/>.</summary>
        public abstract void Step(in BodyRead r, List<CoachEvent> said);

        /// <summary>Poses the stand-in person at <paramref name="u"/> (0..1) of one good rep: the demo figure, the tests and --demo use it.</summary>
        public abstract void Demo(SyntheticBody s, float u);

        /// <summary>The demo's timing: up, a short stay at the top, down, a short rest.</summary>
        protected static float Swing(float u)
        {
            u = Mathf.Repeat(u, 1f);
            float x = u < 0.35f ? u / 0.35f : u < 0.5f ? 1f : u < 0.85f ? 1f - (u - 0.5f) / 0.35f : 0f;
            return Mathf.SmoothStep(0f, 1f, x);
        }

        // ---- what exercises report ----
        protected void Check(FormRule rule, bool wrong, in BodyRead r, List<CoachEvent> said)
        {
            if (!rule.Step(r.t, wrong)) return;
            dirty = true;
            said.Add(new CoachEvent { kind = CoachKind.Fault, cue = rule.cue, limb = rule.limb, priority = rule.priority, t = r.t, count = Count });
        }

        protected void Good(in BodyRead r, List<CoachEvent> said)
        {
            Count++;
            said.Add(new CoachEvent { kind = CoachKind.Rep, count = Count, clean = !dirty, t = r.t });
            dirty = false;
        }

        protected void Short(string cue, Limb limb, in BodyRead r, List<CoachEvent> said)
        {
            said.Add(new CoachEvent { kind = CoachKind.Partial, cue = Id + "." + cue, limb = limb, priority = 1, t = r.t, count = Count });
            dirty = false;
        }
    }

    public static class ExerciseList
    {
        /// <summary>In menu order. New objects each time: an exercise keeps the state of its set.</summary>
        public static Exercise[] All() => new Exercise[] { new Squat(), new JumpingJack(), new HighKnees(), new BottlePress(), new TreePose() };

        public static Exercise Find(string id)
        {
            foreach (var e in All()) if (e.Id == id) return e;
            return null;
        }
    }
}

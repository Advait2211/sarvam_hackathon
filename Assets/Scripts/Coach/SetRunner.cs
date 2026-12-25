using System;
using System.Collections.Generic;
using Kinetik.Moves;

namespace Kasrat.Coach
{
    /// <summary>
    /// One set of one exercise, from the 3-2-1 to the last rep: feeds camera readings to the exercise, keeps the totals, notices when you
    /// leave the picture, and passes on what the coach should say. No Unity scene and no clock of its own, so a set can be replayed in a test.
    /// </summary>
    public sealed class SetRunner
    {
        /// <summary>What the exercise needs has been out of view this long: say so and wait.</summary>
        public const double LostSeconds = 0.8;
        /// <summary>Every this many clean reps in a row earn a "well done".</summary>
        public const int PraiseEvery = 5;

        public readonly Exercise exercise;
        public readonly CoachQueue queue = new CoachQueue();
        readonly BaselineLearner learner = new BaselineLearner();
        readonly List<CoachEvent> said = new();
        Baseline std;
        double startT, seenT, pausedAt, pausedFor;

        public bool Running { get; private set; }
        public bool Done { get; private set; }
        /// <summary>The camera can't see enough of you; counting waits.</summary>
        public bool Lost { get; private set; }
        public int Good { get; private set; }
        public int Partial { get; private set; }
        /// <summary>Reps in a row without a correction, and the longest such run.</summary>
        public int CleanRun { get; private set; }
        public int BestClean { get; private set; }
        /// <summary>How often each correction was needed, by cue id (fell-short reps included).</summary>
        public readonly Dictionary<string, int> mistakes = new();
        public Baseline Standing => std;

        /// <summary>Everything that happened, as it happens.</summary>
        public event Action<CoachEvent> Happened;
        /// <summary>A line to say now (already filtered by <see cref="queue"/>).</summary>
        public event Action<string, int> Say;

        public SetRunner(Exercise e) { exercise = e; }

        // ---- before the set ----
        public void BeginLearning() => learner.Reset();
        /// <summary>A reading during the 3-2-1, while you stand still.</summary>
        public void Learn(BodyTracker b) => learner.Learn(b);

        /// <summary>GO. False when you were never seen well enough to measure (go back to Set up).</summary>
        public bool Begin(double t, float armPerTorso)
        {
            var m = learner.Result(armPerTorso);
            if (!m.valid || (exercise.Zone == BodyZone.Full && !m.Legs)) return false;
            std = m;
            learner.Reset();
            exercise.Begin();
            queue.Reset();
            mistakes.Clear();
            Good = Partial = CleanRun = BestClean = 0;
            Done = Lost = false; Running = true;
            startT = seenT = t; pausedFor = 0;
            return true;
        }

        /// <summary>Seconds since GO, pauses left out.</summary>
        public double Seconds(double t) => (Running ? t : pausedAt) - startT - pausedFor;

        public void Pause(double t)
        {
            if (!Running) return;
            Running = false; pausedAt = t;
            exercise.Interrupt();
        }

        /// <summary>Carry on after a pause; you may be standing somewhere else, so the ruler is taken again when it was learned.</summary>
        public void Resume(double t, float armPerTorso)
        {
            if (Running || Done) return;
            var m = learner.Result(armPerTorso);
            if (m.valid && (exercise.Zone != BodyZone.Full || m.Legs)) std = m;
            learner.Reset();
            pausedFor += t - pausedAt;
            Running = true; Lost = false; seenT = t;
        }

        // ---- during the set ----
        /// <summary>One camera reading.</summary>
        public void OnPose(BodyTracker b)
        {
            if (!Running) return;
            var r = new BodyRead(b, std);
            if (!exercise.CanSee(r)) return;           // short holes are the rep counter's business, long ones Tick's
            seenT = r.t;
            if (Lost) { Lost = false; Tell(new CoachEvent { kind = CoachKind.Found, t = r.t }); }
            learner.Follow(b, ref std);
            r = new BodyRead(b, std);
            said.Clear();
            exercise.Step(r, said);
            for (int i = 0; i < said.Count; i++) Take(said[i]);
            if (exercise.Finished && !Done) Finish(r.t);
        }

        /// <summary>Once a frame: notices that you left the picture. <paramref name="frameCue"/> says what to do about it.</summary>
        public void Tick(double t, string frameCue)
        {
            queue.Tick(t);
            if (!Running || Lost || t - seenT < LostSeconds) return;
            Lost = true;
            exercise.Interrupt();
            Tell(new CoachEvent { kind = CoachKind.Lost, cue = frameCue, priority = 5, t = t });
        }

        /// <summary>Stop before the target.</summary>
        public void Stop(double t) { if (Running) { Running = false; pausedAt = t; } }

        void Finish(double t)
        {
            Done = true; Running = false; pausedAt = t;
            Tell(new CoachEvent { kind = CoachKind.Done, cue = "set.done", priority = 9, count = Good, t = t });
        }

        void Take(CoachEvent e)
        {
            switch (e.kind)
            {
                case CoachKind.Rep:
                    Good++;
                    CleanRun = e.clean ? CleanRun + 1 : 0;
                    BestClean = Math.Max(BestClean, CleanRun);
                    if (CleanRun > 0 && CleanRun % PraiseEvery == 0) { e.cue = "praise.clean"; e.priority = 0; }
                    break;
                case CoachKind.Partial:
                    Partial++; CleanRun = 0;
                    Miss(e.cue);
                    break;
                case CoachKind.Fault:
                    CleanRun = 0;
                    Miss(e.cue);
                    break;
            }
            Tell(e);
        }

        void Miss(string cue) => mistakes[cue] = mistakes.TryGetValue(cue, out int n) ? n + 1 : 1;

        void Tell(CoachEvent e)
        {
            Happened?.Invoke(e);
            if (queue.Offer(e.t, e.cue, e.priority)) Say?.Invoke(e.cue, e.priority);
        }

        /// <summary>The correction needed most often, or null.</summary>
        public string WorstMistake()
        {
            string worst = null; int n = 0;
            foreach (var kv in mistakes) if (kv.Value > n || (kv.Value == n && string.CompareOrdinal(kv.Key, worst) < 0)) { worst = kv.Key; n = kv.Value; }
            return worst;
        }

        public float HeldSeconds => exercise is TreePose tree ? tree.TotalHeld : 0f;
    }
}

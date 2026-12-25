using System;
using System.Collections.Generic;
using Kasrat.Coach;
using Kinetik.Moves;
using Kinetik.Tracking;
using UnityEngine;

namespace Kasrat.Tests
{
    /// <summary>
    /// A whole set without a camera: the stand-in person moves, the real tracker reads it, the real runner counts.
    /// <see cref="spoil"/> changes the finished camera reading, to make a mistake the stand-in can't pose.
    /// </summary>
    public sealed class SetRig
    {
        public readonly SyntheticBody s;
        public readonly BodyTracker b = new BodyTracker();
        public readonly PoseFrame f = new PoseFrame();
        public readonly Exercise ex;
        public readonly SetRunner run;
        public readonly List<CoachEvent> events = new();
        public readonly List<string> said = new();
        public readonly float fps;
        /// <summary>Random wobble of every point (image heights), like a real model's.</summary>
        public float noise;
        public Action<PoseFrame> spoil;
        /// <summary>The camera sees nobody.</summary>
        public bool blind;
        readonly System.Random rng = new System.Random(5);
        public double t = 100;

        public SetRig(string id, float fps = 30f, float aspect = 16f / 9f, float height = 0.78f)
        {
            this.fps = fps;
            s = new SyntheticBody { aspect = aspect, centerX = aspect * 0.5f, height = height, feetY = 0.95f };
            ex = ExerciseList.Find(id);
            run = new SetRunner(ex);
            run.Happened += e => events.Add(e);
            run.Say += (c, _) => said.Add(c);
        }

        void Frame()
        {
            t += 1.0 / fps;
            if (!blind)
            {
                s.Make(t, f);
                spoil?.Invoke(f);
                if (noise > 0f)
                    for (int i = 0; i < PoseFrame.Count; i++)
                        f.p[i] += new Vector3((float)(rng.NextDouble() - 0.5) * 2f * noise, (float)(rng.NextDouble() - 0.5) * 2f * noise, 0f);
                b.Ingest(f);
                if (learning) run.Learn(b); else run.OnPose(b);
            }
            else b.MarkLost(t);
            run.Tick(t + 0.05, "frame.noone");
        }
        bool learning;

        /// <summary>Stand still for the 3-2-1, then GO.</summary>
        public SetRig Go()
        {
            learning = true;
            run.BeginLearning();
            Stand(2f);
            learning = false;
            if (!run.Begin(t, b.profile.ArmPerT)) throw new Exception("not measured");
            return this;
        }

        public void Stand(float seconds)
        {
            Rest();
            for (int i = 0, n = Mathf.RoundToInt(seconds * fps); i < n; i++) Frame();
        }

        public void Rest()
        {
            s.duck = s.jump = s.leftKneeUp = s.rightKneeUp = 0f;
            s.leftHand = s.rightHand = s.leftFoot = s.rightFoot = null;
        }

        /// <summary>Any movement: <paramref name="pose"/> gets 0..1.</summary>
        public void Move(float seconds, Action<float> pose)
        {
            for (int i = 0, n = Mathf.RoundToInt(seconds * fps); i < n; i++) { pose((i + 1f) / n); Frame(); }
        }

        /// <summary>Good reps, as the demo shows them.</summary>
        public void Demo(int turns, float seconds = 0f)
        {
            if (seconds <= 0f) seconds = ex.DemoSeconds;
            for (int i = 0; i < turns; i++) Move(seconds, u => ex.Demo(s, u));
            Rest();
        }

        /// <summary>0 → 1 → 0, smoothly.</summary>
        public static float Hump(float u) => 0.5f - 0.5f * Mathf.Cos(u * Mathf.PI * 2f);

        public int Count(CoachKind k) { int n = 0; foreach (var e in events) if (e.kind == k) n++; return n; }
        public int Mistakes(string cue) => run.mistakes.TryGetValue(cue, out int n) ? n : 0;
        public string Sum => $"good {run.Good} partial {run.Partial} mistakes [{string.Join(", ", run.mistakes)}]";
    }
}

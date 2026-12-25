using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Kasrat.Coach
{
    /// <summary>One finished (or stopped) set, as saved. Points, levels and badges can be worked out from these later.</summary>
    [Serializable]
    public sealed class SetRecord
    {
        [Serializable] public struct Mistake { public string cue; public int count; }

        /// <summary>Local start time, "2026-12-26T18:05:00".</summary>
        public string start;
        public string exercise;
        public int target, good, partial, bestClean;
        /// <summary>Tree pose: seconds held, both legs together.</summary>
        public float held;
        public float seconds;
        /// <summary>The target was reached.</summary>
        public bool finished;
        public List<Mistake> mistakes = new();

        public static SetRecord From(SetRunner s, DateTime started, double t)
        {
            var r = new SetRecord
            {
                start = started.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture), exercise = s.exercise.Id, target = s.exercise.Target,
                good = s.Good, partial = s.Partial, bestClean = s.BestClean, held = s.HeldSeconds, seconds = (float)s.Seconds(t), finished = s.Done,
            };
            foreach (var kv in s.mistakes) r.mistakes.Add(new Mistake { cue = kv.Key, count = kv.Value });
            r.mistakes.Sort((a, b) => a.count != b.count ? b.count.CompareTo(a.count) : string.CompareOrdinal(a.cue, b.cue));
            return r;
        }

        /// <summary>Nothing was done, so there is nothing worth keeping.</summary>
        public bool Empty => good == 0 && partial == 0 && held < 1f;
        public DateTime Day => DateTime.TryParse(start, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : DateTime.MinValue;
    }

    /// <summary>
    /// Every set you have done: one JSON object per line in workouts.jsonl, on this device only. Only appended to, so a crash can cost at
    /// most the last line; a line that can't be read is skipped.
    /// </summary>
    public sealed class WorkoutLog
    {
        readonly string path;
        public readonly List<SetRecord> sets = new();

        public WorkoutLog(string path)
        {
            this.path = path;
            if (!File.Exists(path)) return;
            foreach (var line in File.ReadAllLines(path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var r = JsonUtility.FromJson<SetRecord>(line);
                    if (r != null && !string.IsNullOrEmpty(r.exercise)) sets.Add(r);
                }
                catch (ArgumentException) { /* a half-written line */ }
            }
        }

        public void Add(SetRecord r)
        {
            if (r.Empty) return;
            sets.Add(r);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                File.AppendAllText(path, JsonUtility.ToJson(r) + "\n");
            }
            catch (IOException e) { Debug.LogWarning("[Kasrat] couldn't save the set: " + e.Message); }
        }

        /// <summary>The most good reps (or seconds held) in one set of this exercise.</summary>
        public int Best(string exercise)
        {
            float best = 0f;
            foreach (var r in sets) if (r.exercise == exercise) best = Mathf.Max(best, Mathf.Max(r.good, r.held));
            return Mathf.FloorToInt(best);
        }

        /// <summary>Days in a row with at least one set, ending today (or yesterday, so the streak isn't lost before today's workout).</summary>
        public int DayStreak(DateTime today)
        {
            var days = new HashSet<DateTime>();
            foreach (var r in sets) days.Add(r.Day);
            var d = days.Contains(today.Date) ? today.Date : today.Date.AddDays(-1);
            int n = 0;
            while (days.Contains(d)) { n++; d = d.AddDays(-1); }
            return n;
        }
    }
}

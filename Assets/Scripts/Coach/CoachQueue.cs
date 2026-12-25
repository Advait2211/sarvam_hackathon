using System.Collections.Generic;

namespace Kasrat.Coach
{
    /// <summary>
    /// Whatever tells the user what the coach noticed. The screen is one; the Sarvam voice (Shell/VoicePlayer) is another. It gets cue ids, so each
    /// can look up its own words or recorded audio.
    /// </summary>
    public interface ICoachVoice
    {
        /// <summary>Say this line now, over whatever was being said.</summary>
        void Say(string cue, int priority);
        /// <summary>The count went up (a rep, or a second held).</summary>
        void Count(int n);
        void Stop();
    }

    /// <summary>
    /// Decides which correction is worth saying: one at a time, never the same one twice within <see cref="SameSeconds"/>, and a new one
    /// interrupts only when it matters more. A coach who comments on everything is ignored. Pure (the caller passes the clock).
    /// </summary>
    public sealed class CoachQueue
    {
        public const double SameSeconds = 4.0, ShowSeconds = 2.4, BreathSeconds = 1.4;

        readonly Dictionary<string, double> saidAt = new();
        double lastT = -100;
        int lastPriority;

        /// <summary>The line on screen now ("" = none).</summary>
        public string Current { get; private set; } = "";
        public int Priority => lastPriority;

        public void Reset() { saidAt.Clear(); Current = ""; lastT = -100; lastPriority = 0; }

        /// <summary>True when the line should be said now.</summary>
        public bool Offer(double t, string cue, int priority)
        {
            if (string.IsNullOrEmpty(cue)) return false;
            if (saidAt.TryGetValue(cue, out double at) && t - at < SameSeconds) return false;
            if (t - lastT < BreathSeconds && priority <= lastPriority) return false;
            saidAt[cue] = t;
            Current = cue; lastT = t; lastPriority = priority;
            return true;
        }

        /// <summary>Clears the line once it has been up long enough.</summary>
        public void Tick(double t)
        {
            if (Current.Length > 0 && t - lastT > ShowSeconds) { Current = ""; lastPriority = 0; }
        }
    }
}

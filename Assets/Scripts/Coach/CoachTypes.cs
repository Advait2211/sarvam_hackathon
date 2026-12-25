using System;

namespace Kasrat.Coach
{
    /// <summary>Reps = count full movements; Alternating = left and right must take turns; Hold = seconds in a pose, each side.</summary>
    public enum ExerciseKind { Reps, Alternating, Hold }

    /// <summary>The person's own left and right. Used to colour the limb a correction is about.</summary>
    [Flags]
    public enum Limb { None = 0, LArm = 1, RArm = 2, LLeg = 4, RLeg = 8, Torso = 16, Arms = LArm | RArm, Legs = LLeg | RLeg }

    public enum CoachKind
    {
        /// <summary>A full rep. <see cref="CoachEvent.count"/> = reps so far.</summary>
        Rep,
        /// <summary>A rep that fell short: not counted, <see cref="CoachEvent.cue"/> says why.</summary>
        Partial,
        /// <summary>Something to correct, now.</summary>
        Fault,
        /// <summary>Another full second held. <see cref="CoachEvent.count"/> = seconds on this side.</summary>
        HoldSecond,
        /// <summary>One side of a hold is finished: change legs.</summary>
        SideDone,
        /// <summary>The camera can't see what this exercise needs; counting waits.</summary>
        Lost,
        Found,
        /// <summary>The target is reached.</summary>
        Done,
    }

    /// <summary>
    /// One thing the coach noticed. <see cref="cue"/> is an id such as "squat.lower", never a sentence: the words (and later the
    /// Sarvam voice) come from the language file, so every language gets the same coaching.
    /// </summary>
    public struct CoachEvent
    {
        public CoachKind kind;
        public string cue;
        public Limb limb;
        public int count;
        /// <summary>Higher wins when two corrections arrive together.</summary>
        public int priority;
        /// <summary>Camera time (seconds).</summary>
        public double t;
        /// <summary>Rep only: no correction was needed during it.</summary>
        public bool clean;
    }
}

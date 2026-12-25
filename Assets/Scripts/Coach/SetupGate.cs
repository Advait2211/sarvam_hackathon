using Kinetik.Moves;

namespace Kasrat.Coach
{
    /// <summary>
    /// The way into a set without touching anything: stand where the camera sees enough of you, hands down and still, then raise both
    /// hands for a second. The rules are Kinetik's (Framing, SetupDebounce, BodyProfile); this joins them and answers with one cue id.
    /// </summary>
    public sealed class SetupGate
    {
        readonly BodyZone zone;
        readonly SetupDebounce calm = new SetupDebounce();
        FrameMemory mem;
        double lastPose = double.NaN;

        public SetupGate(BodyZone zone) { this.zone = zone; }

        /// <summary>What to do next, as a cue id ("frame.back", "setup.raise" ...).</summary>
        public string Cue { get; private set; } = "frame.noone";
        /// <summary>Everything is in view.</summary>
        public bool Green { get; private set; }
        /// <summary>How far the hands-up hold has got, 0..1.</summary>
        public float Hold01 { get; private set; }
        /// <summary>How far standing still has got, 0..1 (1 once done).</summary>
        public float Still01 { get; private set; }
        public bool Done { get; private set; }
        public SetupCheck Check { get; private set; }
        public float DownTorso => mem.downT;

        public void Begin(BodyTracker b) { b.profile.BeginGetReady(); calm.Reset(); mem = default; lastPose = double.NaN; Done = Green = false; Hold01 = Still01 = 0f; }

        /// <summary>Once a frame.</summary>
        public void Step(double t, BodyTracker b)
        {
            if (Done) return;
            var p = b.profile;
            var v = SetupView.From(b);
            mem.holding = p.HoldProgress01 > 0f;
            var c = Framing.Check(v, zone, Framing.IsMac, ref mem);
            Check = c;
            calm.Step(t, c);
            if (b.Time != lastPose) { lastPose = b.Time; p.Feed(t, v, calm.AllGreen, b.Time); }
            Green = Framing.HoldOk(calm.AllGreen, mem.holding, c);
            if (!Green) p.CancelHold();
            var hint = SetupFlow.Pick(Green, p.HandsDownSeen, p.RaiseAllowed, p.HandsOut);
            if (hint == SetupHint.HoldStill) p.CancelHold();   // raised too early: stand still first
            Hold01 = hint == SetupHint.RaiseHands ? p.HoldProgress01 : 0f;
            Still01 = p.StillProgress01;
            Cue = hint switch
            {
                SetupHint.Check => FrameCue(calm.Hint),
                SetupHint.LowerHands => "setup.lower",
                SetupHint.HoldStill => "setup.still",
                SetupHint.HandsOut => "setup.handsout",
                _ => "setup.raise",
            };
            if (p.HandsUpDone && Green && p.RaiseAllowed) { Done = true; p.EndStart(); p.TakeMeasurement(); }
        }

        /// <summary>The line for each framing problem.</summary>
        public static string FrameCue(HintKind k) => k switch
        {
            HintKind.StepBack => "frame.back",
            HintKind.TiltUp => "frame.tiltup",
            HintKind.TiltDown => "frame.tiltdown",
            HintKind.ComeCloser => "frame.closer",
            HintKind.MoveLeft => "frame.left",
            HintKind.MoveRight => "frame.right",
            HintKind.HidingHead => "frame.head",
            HintKind.HidingShoulders => "frame.shoulders",
            HintKind.HidingHips => "frame.hips",
            HintKind.HidingFeet => "frame.feet",
            HintKind.StandUp => "frame.stand",
            HintKind.Good => "frame.hidden",
            _ => "frame.noone",
        };

        /// <summary>Why the exercise can't see you right now.</summary>
        public static string LostCue(BodyTracker b, BodyZone zone) => FrameCue(Framing.Check(SetupView.From(b), zone).kind);
    }
}

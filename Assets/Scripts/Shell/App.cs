using System;
using System.Collections.Generic;
using System.IO;
using Kasrat.Coach;
using Kinetik.Diagnostics;
using Kinetik.Moves;
using Kinetik.Shell;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Kasrat.Shell
{
    /// <summary>
    /// Kasrat starts itself in an empty scene and builds everything in code: tracking, the camera picture, the screens.
    /// The way through: Menu → Setup (stand in view, raise both hands) → Countdown → Playing ⇄ Paused → Summary.
    /// Command line (Mac): --video PATH (exercise from a film), --replay PATH (a recorded body.jsonl), --demo ID (the stand-in person does
    /// a set, no camera), --tour DIR (the stand-in does every exercise, a picture of each screen is saved, then quits), --no-log.
    /// </summary>
    public sealed partial class App : MonoBehaviour
    {
        public enum State { Menu, Setup, Countdown, Playing, Paused, Summary, History }

        const float CountStep = 0.8f;

        public State Current { get; private set; }
        /// <summary>The set under way, or the one just finished.</summary>
        public SetRunner Run { get; private set; }
        public BodyTracker Body => tracking.Body;
        /// <summary>Everyone the coach speaks through: the screen and the Sarvam voice.</summary>
        public readonly List<ICoachVoice> voices = new();

        TrackingService tracking;
        VoicePlayer voice;
        SarvamLink link;
        Listener ears;
        Ui ui;
        CameraView picture;
        WorkoutLog log;
        SetupGate gate;
        bool resuming;
        CountDrift drift;
        double countFrom;
        DateTime setStarted;
        SetRecord record;
        readonly HoldGesture handsUp = new HoldGesture(BodyProfile.HandsSeconds, BodyProfile.HandsGrace);
        bool handsWereDown;

        static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>Set up is waiting for raised hands (the demo player's cue).</summary>
        public bool Raise => Current == State.Setup && gate != null && gate.Cue == "setup.raise";
        public void OpenHistory() => ShowHistory();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var go = new GameObject("Kasrat");
            DontDestroyOnLoad(go);
            go.AddComponent<App>();
        }

        static string Arg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(a, name);
            return i >= 0 && i < a.Length - 1 ? a[i + 1] : null;
        }

        void Awake()
        {
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            string demo = Arg("--demo"), tour = Arg("--tour"), video = Arg("--video"), replay = Arg("--replay");
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--no-log") < 0) SessionLog.Start(SessionLog.DefaultDirs());

            var cam = new GameObject("Camera") { tag = "MainCamera" }.AddComponent<Camera>();
            cam.transform.SetParent(transform, false);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.06f, 0.1f, 0.2f);
            cam.cullingMask = 0;

            Cues.Load(Settings.Language);
            // The stand-in's sets are never mixed with yours.
            log = new WorkoutLog(Path.Combine(Application.persistentDataPath, demo != null || tour != null ? "workouts-demo.jsonl" : "workouts.jsonl"));
            tracking = gameObject.AddComponent<TrackingService>();
            ui = Ui.Create(transform);
            picture = CameraView.Full(ui.Back);
            voices.Add(new ScreenVoice(this));
            voice = VoicePlayer.Create(transform);
            voices.Add(voice);
            link = SarvamLink.Create(transform);
            ears = Listener.Create(transform, link, () => voice.Speaking);
            ears.State = () => Current == State.Countdown ? "setup" : Current.ToString().ToLowerInvariant();
            ears.Language = () => Settings.Language;
            ears.Heard += OnHeard;
            ui.SetLanguage(Languages.Find(Settings.Language));
            voice.SetLanguage(Settings.Language);

            Body.Updated += OnPose;
            Body.CrossedArms += OnCrossedArms;

            if (demo != null || tour != null) { Application.runInBackground = true; tracking.UseSynthetic(); gameObject.AddComponent<DemoPlayer>().Begin(this, tracking, demo, tour); }
            else if (video != null) tracking.UseVideo(video);
            else if (replay != null) tracking.UseReplay(replay);
            else tracking.UseCamera();
            ears.On = Settings.VoiceCommands && demo == null && tour == null;
            ShowMenu();
        }

        void Go(State s)
        {
            if (Current == State.Summary) { link.CancelSummary(); coachClip = null; }
            if (s != Current) SessionLog.Event("screen", ("from", Current.ToString()), ("to", s.ToString()));
            Current = s;
            SessionLog.State = s.ToString();
            bool camera = s is State.Setup or State.Countdown or State.Playing or State.Paused or State.Summary;
            picture.Show(camera);
            picture.ClearOverlay();
            CameraView.MarkWrong(Limb.None);
            handsUp.Reset(); handsWereDown = false;
        }

        // ------------------------------------------------------------------ the way through
        public void Pick(string id)
        {
            var ex = ExerciseList.Find(id);
            if (ex == null) return;
            Run = new SetRunner(ex);
            Run.Happened += OnHappened;
            Run.Say += (cue, priority) => { foreach (var v in voices) v.Say(cue, priority); };
            SessionLog.Game = id;
            resuming = false;
            OpenSetup();
            voice.Say(id + ".how", 1);
        }

        /// <summary>A line that isn't about form; it stays up for a moment before the screen's own lines take over.</summary>
        void Notice(string cue, double seconds)
        {
            noticeUntil = Now + seconds;
            foreach (var v in voices) v.Say(cue, 5);
        }
        double noticeUntil = -1;

        void OpenSetup()
        {
            gate = new SetupGate(Run.exercise.Zone);
            gate.Begin(Body);
            setupCue = setupSaid = "";
            if (!resuming) Body.profile.NewPerson();
            Go(State.Setup);
            ShowSetup();
        }

        void StartCount()
        {
            Body.profile.EndStart();
            Run.BeginLearning();
            drift = new CountDrift();
            drift.Begin(Now, Run.exercise.Zone);
            countFrom = Now;
            foreach (var v in voices) v.Stop();
            Go(State.Countdown);
            ShowCountdown();
        }

        void StartPlaying()
        {
            float arm = Body.profile.ArmPerT;
            if (resuming) Run.Resume(Now, arm);
            else
            {
                if (!Run.Begin(Now, arm)) { SessionLog.Event("not_measured"); OpenSetup(); return; }
                setStarted = DateTime.Now;
            }
            var s = Run.Standing;
            SessionLog.Event("set_start", ("exercise", Run.exercise.Id), ("resumed", resuming), ("torso", s.torso), ("sw", s.sw), ("leg", s.leg), ("thigh", s.thigh), ("stance", s.stance), ("arm", s.arm));
            resuming = false;
            Go(State.Playing);
            ShowPlaying();
            Notice("set.go", 1.0);
        }

        public void Pause(string by)
        {
            if (Current != State.Playing) return;
            SessionLog.Event("pause", ("by", by));
            Run.Pause(Now);
            foreach (var v in voices) v.Stop();
            Go(State.Paused);
            ShowPaused();
        }

        public void CarryOn()
        {
            if (Current != State.Paused) return;
            resuming = true;
            OpenSetup();
        }

        /// <summary>Ends the set (target reached, or stopped by hand), saves it and shows how it went.</summary>
        public void Finish()
        {
            if (Current is not (State.Playing or State.Paused)) return;
            Run.Stop(Now);
            record = SetRecord.From(Run, setStarted, Now);
            bestBefore = log.Best(record.exercise);
            log.Add(record);
            SessionLog.Event("set_end", ("exercise", record.exercise), ("good", record.good), ("partial", record.partial), ("best_clean", record.bestClean),
                ("held", record.held), ("seconds", record.seconds), ("finished", record.finished));
            Go(State.Summary);
            ShowSummary();
            AskCoach();
        }

        public void ToMenu()
        {
            if (Current is State.Playing or State.Paused) { Finish(); return; }
            // Backing out of the set-up after a pause: the reps before it are still yours.
            if (resuming && (Current is State.Setup or State.Countdown)) { resuming = false; Current = State.Paused; Finish(); return; }
            foreach (var v in voices) v.Stop();
            Run = null; SessionLog.Game = "";
            ShowMenu();
        }

        // ------------------------------------------------------------------ Sarvam: language, spoken commands, the coach's own words
        int bestBefore;
        AudioClip coachClip;
        string coachText;
        string setupCue = "", setupSaid = "";
        double setupCueAt, setupSaidAt;

        public void SetLanguage(string code)
        {
            if (code == Settings.Language) return;
            Settings.Language = code; Settings.Save();
            SessionLog.Event("language", ("to", code));
            Cues.Load(code);
            ui.SetLanguage(Languages.Find(code));
            voice.Stop();
            voice.SetLanguage(code);
            switch (Current)
            {
                case State.Menu: ShowMenu(); break;
                case State.Setup: ShowSetup(); setupSaid = ""; break;
                case State.Paused: ShowPaused(); break;
                case State.Summary: link.CancelSummary(); ShowSummary(); AskCoach(); break;
                case State.History: ShowHistory(); break;
            }
        }

        void ToggleListening()
        {
            ears.On = Settings.VoiceCommands = !ears.On;
            Settings.Save();
            if (Current == State.Menu) ShowMenu();
        }

        /// <summary>Says the set-up line that's on the screen: once it has settled, never over another line, and again if nothing changes.</summary>
        void SpeakSetup(double t)
        {
            if (gate.Cue != setupCue) { setupCue = gate.Cue; setupCueAt = t; }
            if (t < noticeUntil || t - setupCueAt < 0.7 || voice.Speaking) return;
            if (setupCue == setupSaid && t - setupSaidAt < 7) return;
            setupSaid = setupCue; setupSaidAt = t;
            voice.Say(setupCue, 1);
        }

        /// <summary>A spoken command. The server only offers the ones that fit the screen; anything that no longer does is ignored.</summary>
        void OnHeard(string action, string heard)
        {
            SessionLog.Event("heard", ("action", action));   // never the words themselves
            if (string.IsNullOrEmpty(action) || action == "none") return;
            if (!string.IsNullOrEmpty(heard)) ui.Toast("“" + heard + "”");
            if (action.StartsWith("lang:", StringComparison.Ordinal)) { SetLanguage(Languages.Find(action.Substring(5)).code); return; }
            bool free = Current is State.Menu or State.Setup or State.Summary or State.History;
            if (action.StartsWith("ex:", StringComparison.Ordinal)) { if (free) Pick(action.Substring(3)); return; }
            switch (action)
            {
                case "start": if (Current is State.Setup or State.Paused or State.Summary) Primary(); break;
                case "again": if (Current == State.Summary) Primary(); break;
                case "pause": Pause("voice"); break;
                case "resume": CarryOn(); break;
                case "finish": Finish(); break;
                case "menu": if (Current != State.Menu) ToMenu(); break;
                case "history": if (free) ShowHistory(); break;
                case "next": if (free && Run != null) Pick(NextExercise(Run.exercise.Id)); break;
            }
        }

        static string NextExercise(string id)
        {
            var all = ExerciseList.All();
            int i = Array.FindIndex(all, e => e.Id == id);
            return all[(i + 1) % all.Length].Id;
        }

        /// <summary>Sarvam 105B says how the set went, in its own words. Without the helper the summary's numbers stand alone.</summary>
        void AskCoach()
        {
            coachText = null; coachClip = null;
            if (record.Empty || !link.Online) { ShowCoachText(""); return; }
            ShowCoachText(T("ui.thinking"));
            link.Summary(Settings.Language, record, bestBefore, log.DayStreak(DateTime.Now), (text, clip) =>
            {
                if (Current != State.Summary) return;
                coachText = text; coachClip = clip;
                ShowCoachText(text ?? "");
            });
        }

        // ------------------------------------------------------------------ what the camera and the coach report
        void OnPose(BodyTracker b)
        {
            if (Current == State.Countdown) Run.Learn(b);
            else if (Current == State.Playing)
            {
                Run.OnPose(b);
                CameraView.MarkWrong(Run.exercise.Wrong);
            }
        }

        void OnHappened(CoachEvent e)
        {
            SessionLog.Event("coach", ("kind", e.kind.ToString()), ("cue", e.cue), ("limb", e.limb.ToString()), ("n", e.count), ("clean", e.clean), ("cap_t", e.t), ("progress", Run.exercise.Progress));
            if (e.kind is CoachKind.Rep or CoachKind.HoldSecond) foreach (var v in voices) v.Count(e.count);
            if (e.kind == CoachKind.Done) doneAt = Now;
        }
        double doneAt = -1;

        void OnCrossedArms()
        {
            if (Current == State.Playing) Pause("crossed arms");
            else if (Current is State.Summary or State.Setup) ToMenu();
        }

        /// <summary>Both hands above the head for a second, after they were seen down.</summary>
        bool RaisedBothHands()
        {
            var v = SetupView.From(Body);
            if (v.present && BodyProfile.HandsLow(v)) handsWereDown = true;
            float line = v.nose.y - BodyProfile.HandsAboveT * v.t;
            return handsUp.Update(Now, handsWereDown && v.present && v.noseV && v.lWristV && v.rWristV && v.lWrist.y < line && v.rWrist.y < line);
        }

        // ------------------------------------------------------------------ every frame
        void Update()
        {
            double t = Now;
            SessionLog.Tick(Time.frameCount, t);
            CameraView.Feed(tracking.Source, Body, false);
            Keys();
            switch (Current)
            {
                case State.Menu: UpdateMenu(); break;
                case State.Setup:
                    gate.Step(t, Body);
                    UpdateSetup();
                    SpeakSetup(t);
                    if (gate.Done) StartCount();
                    break;
                case State.Countdown:
                    if (drift.Update(t, SetupView.From(Body)))
                    {
                        SessionLog.Event("count_restart", ("reason", drift.Reason.ToString()), ("value", drift.Value));
                        OpenSetup();
                        Notice("setup.moved", 2.0);
                        break;
                    }
                    UpdateCountdown(3 - Mathf.FloorToInt((float)(t - countFrom) / CountStep));
                    if (t - countFrom >= 3 * CountStep) StartPlaying();
                    break;
                case State.Playing:
                    Run.Tick(t, SetupGate.LostCue(Body, Run.exercise.Zone));
                    UpdatePlaying(t);
                    // A moment to see the last rep land.
                    if (Run.Done && t - doneAt > 1.2) Finish();
                    break;
                case State.Summary:
                    if (coachClip != null && !voice.Speaking) { voice.Play(coachClip); coachClip = null; }
                    if (RaisedBothHands()) Pick(record.exercise);
                    break;
            }
        }

        void Keys()
        {
            var k = Keyboard.current;
            if (k == null) return;
            if (k.escapeKey.wasPressedThisFrame) { if (Current != State.Menu) ToMenu(); return; }
            if (k.cKey.wasPressedThisFrame) tracking.CycleCamera();
            if (k.vKey.wasPressedThisFrame) ToggleListening();
            if (k.lKey.wasPressedThisFrame && Current != State.Playing)
                SetLanguage(Languages.All[(Array.FindIndex(Languages.All, l => l.code == Settings.Language) + 1) % Languages.All.Length].code);
            if (k.hKey.wasPressedThisFrame && Current == State.Menu) ShowHistory();
            if (k.spaceKey.wasPressedThisFrame || k.enterKey.wasPressedThisFrame) Primary();
            if (Current != State.Menu) return;
            var all = ExerciseList.All();
            for (int i = 0; i < all.Length && i < 9; i++) if (k[Key.Digit1 + i].wasPressedThisFrame) { Pick(all[i].Id); return; }
        }

        /// <summary>Space, or the big button of the screen.</summary>
        public void Primary()
        {
            switch (Current)
            {
                case State.Setup: if (Body.Present) StartCount(); break;
                case State.Playing: Pause("key"); break;
                case State.Paused: CarryOn(); break;
                case State.Summary: Pick(record.exercise); break;
            }
        }

        void OnApplicationPause(bool away) { if (away) Pause("app left"); }
    }
}

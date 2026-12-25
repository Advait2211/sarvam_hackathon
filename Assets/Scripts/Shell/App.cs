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
        /// <summary>Everyone who hears the coach. The screen is one; the Sarvam voice joins here.</summary>
        public readonly List<ICoachVoice> voices = new();

        TrackingService tracking;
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

            Body.Updated += OnPose;
            Body.CrossedArms += OnCrossedArms;

            if (demo != null || tour != null) { Application.runInBackground = true; tracking.UseSynthetic(); gameObject.AddComponent<DemoPlayer>().Begin(this, tracking, demo, tour); }
            else if (video != null) tracking.UseVideo(video);
            else if (replay != null) tracking.UseReplay(replay);
            else tracking.UseCamera();
            ShowMenu();
        }

        void Go(State s)
        {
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
            log.Add(record);
            SessionLog.Event("set_end", ("exercise", record.exercise), ("good", record.good), ("partial", record.partial), ("best_clean", record.bestClean),
                ("held", record.held), ("seconds", record.seconds), ("finished", record.finished));
            Go(State.Summary);
            ShowSummary();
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

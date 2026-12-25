using System;
using System.Globalization;
using Kasrat.Coach;
using Kinetik.Shell;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kasrat.Shell
{
    // Part of App: the screens. Every word comes from the language file (Cues), so a new language needs no code.
    public sealed partial class App
    {
        static string T(string id) => Cues.Text(id);
        static string T(string id, object v) => string.Format(CultureInfo.InvariantCulture, Cues.Text(id), v);

        // ------------------------------------------------------------------ menu
        Label status;
        string statusShown;

        void ShowMenu()
        {
            Go(State.Menu);
            var s = Ui.Box("menu");
            var head = Ui.Box("row");
            var names = Ui.Box("grow");
            names.Add(Ui.Text("Kasrat", "title"));
            int days = log.DayStreak(DateTime.Now);
            names.Add(Ui.Text(days == 0 ? T("ui.tagline") : days == 1 ? T("ui.streak1") : T("ui.streak", days), "h3", days == 0 ? "muted" : "saffron"));
            head.Add(names);
            head.Add(Ui.Button(T("ui.history"), ShowHistory));
            s.Add(head);

            var cards = Ui.Box("cards");
            int i = 0;
            foreach (var ex in ExerciseList.All())
            {
                string id = ex.Id;
                var card = new Button(() => Pick(id)) { focusable = false, name = "card-" + id };
                card.RemoveFromClassList("unity-button");
                card.AddToClassList("card");
                var fig = new DemoFigure(ex, 0.17f * i++);
                fig.AddToClassList("card__figure");
                card.Add(fig);
                card.Add(Ui.Text(T(id + ".name"), "h3", "middle"));
                int best = log.Best(id);
                string goal = T(ex.Kind switch { ExerciseKind.Hold => "ui.hold", ExerciseKind.Alternating => "ui.steps", _ => "ui.reps" }, ex.Target);
                card.Add(Ui.Text(best > 0 ? goal + "  ·  " + T("ui.best", best) : goal, "text", "muted", "middle"));
                cards.Add(card);
            }
            s.Add(cards);

            var foot = Ui.Box("row");
            status = Ui.Text("", "text", "muted", "grow");
            statusShown = null;
            foot.Add(status);
            foot.Add(Ui.Button(T(ears.On ? "ui.micon" : "ui.micoff"), ToggleListening, main: ears.On));
            foot.Add(Ui.Button(T("ui.camera"), tracking.CycleCamera));
            s.Add(foot);

            var langs = Ui.Box("langs");
            foreach (var l in Languages.All)
            {
                string code = l.code;
                var b = Ui.Button(l.name, () => SetLanguage(code), main: code == Settings.Language);
                b.AddToClassList("lang");
                // Every name in its own script, whatever the app's language is.
                if (l.font != null) { b.style.unityFont = Resources.Load<Font>("UI/Fonts/" + l.font); Ui.Shape(b, true); }
                langs.Add(b);
            }
            s.Add(langs);
            ui.Show(s);
        }

        void UpdateMenu()
        {
            string id = tracking.Camera switch
            {
                CameraState.Denied => "cam.denied",
                CameraState.NoCamera => "cam.none",
                CameraState.Running => Body.Present ? "cam.seen" : "cam.ready",
                _ => tracking.Estimator == null && tracking.Source != null ? "cam.loading" : "cam.starting",
            };
            if (ears.On && ears.Problem.Length > 0 && (id is "cam.seen" or "cam.ready")) id = ears.Problem;
            if (id == statusShown) return;
            statusShown = id;
            status.text = T(id);
            status.EnableInClassList("green", id == "cam.seen");
            status.EnableInClassList("saffron", id is "cam.denied" or "cam.none" or "ui.nomic" or "ui.nohelper");
        }

        // ------------------------------------------------------------------ set-up and 3-2-1
        Label cueLine, bigCount, coachLine;
        string countSaid = "";
        VisualElement holdBar, holdFill;
        string cueShown;

        VisualElement CueBand(VisualElement s)
        {
            var band = Ui.Box("band");
            cueLine = Ui.Text("", "cue");
            Ui.Shown(cueLine, false);
            cueShown = null;
            band.Add(cueLine);
            s.Add(band);
            return band;
        }

        enum Look { Plain, Fix, Good }

        /// <summary>Good news is green, a correction during a set is red, instructions are plain.</summary>
        static Look LookOf(string id) =>
            id.StartsWith("praise.", StringComparison.Ordinal) || id is "set.go" or "set.done" or "tree.switch" or "setup.raise" ? Look.Good
            : id.StartsWith("setup.", StringComparison.Ordinal) || id.StartsWith("frame.", StringComparison.Ordinal) ? Look.Plain : Look.Fix;

        /// <summary>Shows one line at the bottom ("" hides it).</summary>
        void ShowCue(string id)
        {
            if (id == cueShown || cueLine == null) return;
            cueShown = id;
            var look = LookOf(id);
            Ui.Shown(cueLine, !string.IsNullOrEmpty(id));
            cueLine.text = T(id);
            cueLine.EnableInClassList("cue--fix", look == Look.Fix);
            cueLine.EnableInClassList("cue--good", look == Look.Good);
        }

        static VisualElement Bar(out VisualElement fill)
        {
            var bar = Ui.Box("bar");
            fill = Ui.Box("bar__fill");
            bar.Add(fill);
            return bar;
        }

        void ShowSetup()
        {
            var s = Ui.Box();
            var top = Ui.Box("hud", "shade");
            top.style.maxWidth = Length.Percent(62);
            top.Add(Ui.Text(T(Run.exercise.Id + ".name"), "h2"));
            top.Add(Ui.Text(T(Run.exercise.Id + ".how"), "text"));
            s.Add(top);
            var band = CueBand(s);
            holdBar = Bar(out holdFill);
            holdBar.style.width = 620;
            band.Add(holdBar);
            var buttons = Ui.Box("hud__buttons");
            buttons.Add(Ui.Button(T("ui.start"), Primary));
            buttons.Add(Ui.Button(T("ui.back"), ToMenu));
            s.Add(buttons);
            ui.Show(s);
        }

        void UpdateSetup()
        {
            if (Now >= noticeUntil) ShowCue(gate.Cue);
            bool still = gate.Cue == "setup.still";
            Ui.Shown(holdBar, still || gate.Hold01 > 0f);
            holdFill.style.width = Length.Percent(100f * (still ? gate.Still01 : gate.Hold01));
            var v = Kinetik.Moves.SetupView.From(Body);
            if (!v.present) { picture.ClearOverlay(); return; }
            var zone = Run.exercise.Zone;
            Kinetik.Moves.SetupFlow.ZoneBox(v, gate.Check, out var min, out var max, zone, gate.DownTorso);
            picture.SetOverlay(zone == Kinetik.Moves.BodyZone.Full ? CameraView.Zone.Full : CameraView.Zone.Upper, min, max, gate.Hold01, gate.Hold01);
        }

        void ShowCountdown()
        {
            var s = Ui.Box();
            var c = Ui.Box("centre");
            countSaid = "";
            bigCount = Ui.Text("3", "count321");
            c.Add(bigCount);
            s.Add(c);
            ui.Show(s);
        }

        void UpdateCountdown(int n)
        {
            string text = Mathf.Clamp(n, 1, 3).ToString(CultureInfo.InvariantCulture);
            if (bigCount.text == text && countSaid == text) return;
            bigCount.text = countSaid = text;
            voice.Count(Mathf.Clamp(n, 1, 3));
        }

        // ------------------------------------------------------------------ the set
        Label count, clean;
        VisualElement barFill;
        int cleanShown;

        void ShowPlaying()
        {
            var ex = Run.exercise;
            var s = Ui.Box();
            var hud = Ui.Box("hud", "shade");
            hud.Add(Ui.Text(T(ex.Id + ".name"), "h3"));
            var row = Ui.Box("row");
            row.style.alignItems = Align.FlexEnd;
            count = Ui.Text(ex.Count.ToString(CultureInfo.InvariantCulture), "hud__count");
            row.Add(count);
            row.Add(Ui.Text("/ " + ex.Target + (ex.Kind == ExerciseKind.Hold ? " " + T("ui.seconds") : ""), "hud__of"));
            hud.Add(row);
            hud.Add(Bar(out barFill));
            clean = Ui.Text("", "h3", "green");
            cleanShown = -1;
            hud.Add(clean);
            s.Add(hud);
            CueBand(s);
            var buttons = Ui.Box("hud__buttons");
            buttons.Add(Ui.Button(T("ui.pause"), () => Pause("button")));
            buttons.Add(Ui.Button(T("ui.finish"), Finish));
            s.Add(buttons);
            var hint = Ui.Text(T("ui.crosshint"), "text", "muted");
            hint.style.position = Position.Absolute; hint.style.left = 40; hint.style.bottom = 24;
            s.Add(hint);
            ui.Show(s);
        }

        void UpdatePlaying(double t)
        {
            float p = Run.exercise.Progress;
            barFill.style.width = Length.Percent(100f * p);
            barFill.EnableInClassList("bar__fill--full", p >= 1f);
            string cue = Run.queue.Current;
            if (cue.Length > 0) ShowCue(cue);
            else if (cueShown != "set.go" || t >= noticeUntil) ShowCue("");
            if (Run.CleanRun != cleanShown)
            {
                cleanShown = Run.CleanRun;
                clean.text = cleanShown >= 2 ? T("ui.clean", cleanShown) : "";
            }
            // The hold's number starts again on the second leg.
            if (Run.exercise.Count == 0 && count.text != "0") count.text = "0";
        }

        /// <summary>The coach's lines and counts, on the screen.</summary>
        sealed class ScreenVoice : ICoachVoice
        {
            readonly App app;
            public ScreenVoice(App app) { this.app = app; }
            public void Say(string cue, int priority) => app.ShowCue(cue);
            public void Stop() { }
            public void Count(int n)
            {
                var l = app.count;
                if (l == null) return;
                l.text = n.ToString(CultureInfo.InvariantCulture);
                l.style.scale = new Scale(new Vector3(1.25f, 1.25f, 1f));
                l.schedule.Execute(() => l.style.scale = new Scale(Vector3.one)).StartingIn(110);
            }
        }

        void ShowPaused()
        {
            var s = Ui.Box("centre");
            var sheet = Ui.Box("sheet");
            sheet.Add(Ui.Text(T("ui.paused"), "h2"));
            var row = Ui.Box("row");
            row.Add(Ui.Button(T("ui.resume"), CarryOn, main: true));
            row.Add(Ui.Button(T("ui.finish"), Finish));
            sheet.Add(row);
            s.Add(sheet);
            ui.Show(s);
        }

        // ------------------------------------------------------------------ afterwards
        static VisualElement Stat(string n, string name)
        {
            var v = Ui.Box("stat");
            v.Add(Ui.Text(n, "stat__n"));
            v.Add(Ui.Text(name, "text", "muted"));
            return v;
        }

        static string Clock(float seconds) { int n = Mathf.RoundToInt(seconds); return n / 60 + ":" + (n % 60).ToString("00", CultureInfo.InvariantCulture); }
        static string Whole(float x) => Mathf.FloorToInt(x + 0.01f).ToString(CultureInfo.InvariantCulture);

        void ShowSummary()
        {
            var r = record;
            var s = Ui.Box("centre");
            var sheet = Ui.Box("sheet");
            sheet.Add(Ui.Text(T(r.finished ? "set.done" : "ui.stopped"), "h2", r.finished ? "green" : "saffron"));
            sheet.Add(Ui.Text(T(r.exercise + ".name"), "h3", "muted"));
            var row = Ui.Box("row");
            row.style.flexWrap = Wrap.Wrap; row.style.justifyContent = Justify.Center;
            if (Run.exercise.Kind == ExerciseKind.Hold) row.Add(Stat(Whole(r.held), T("ui.held")));
            else
            {
                row.Add(Stat(Whole(r.good), T("ui.good")));
                row.Add(Stat(Whole(r.partial), T("ui.short")));
                row.Add(Stat(Whole(r.bestClean), T("ui.bestclean")));
            }
            row.Add(Stat(Clock(r.seconds), T("ui.time")));
            sheet.Add(row);
            string worst = Run.WorstMistake();
            if (worst != null) sheet.Add(Ui.Text(T("ui.worst", T(worst)), "h3", "saffron", "middle"));
            else if (!r.Empty) sheet.Add(Ui.Text(T("ui.perfect"), "h3", "green", "middle"));
            coachLine = Ui.Text("", "h3", "coach");
            sheet.Add(coachLine);
            ShowCoachText(coachText ?? "");
            var buttons = Ui.Box("row");
            buttons.style.marginTop = 24;
            buttons.Add(Ui.Button(T("ui.again"), Primary, main: true));
            buttons.Add(Ui.Button(T("ui.menu"), ToMenu));
            sheet.Add(buttons);
            sheet.Add(Ui.Text(T("ui.againhint"), "text", "muted", "middle"));
            s.Add(sheet);
            ui.Show(s);
        }

        void ShowCoachText(string text)
        {
            if (coachLine == null) return;
            coachLine.text = text;
            Ui.Shown(coachLine, text.Length > 0);
        }

        void ShowHistory()
        {
            Go(State.History);
            var s = Ui.Box("menu");
            var head = Ui.Box("row");
            head.Add(Ui.Text(T("ui.history"), "title", "grow"));
            head.Add(Ui.Button(T("ui.back"), ToMenu));
            s.Add(head);
            var list = new ScrollView(ScrollViewMode.Vertical);
            list.AddToClassList("list");
            if (log.sets.Count == 0) list.Add(Ui.Text(T("ui.nohistory"), "h3", "muted"));
            for (int i = log.sets.Count - 1, n = 0; i >= 0 && n < 60; i--, n++)
            {
                var r = log.sets[i];
                var item = Ui.Box("item");
                var ago = (DateTime.Now.Date - r.Day).Days;
                string day = ago == 0 ? T("ui.today") : ago == 1 ? T("ui.yesterday") : r.Day.ToString("d MMM", CultureInfo.InvariantCulture);
                item.Add(Ui.Text(day + (r.start.Length >= 16 ? "  " + r.start.Substring(11, 5) : ""), "text", "muted", "item__when"));
                item.Add(Ui.Text(T(r.exercise + ".name"), "h3", "grow"));
                item.Add(Ui.Text(r.held > 0f ? Whole(r.held) + " " + T("ui.seconds") : r.good + " / " + r.target, "h3", r.finished ? "green" : "saffron"));
                list.Add(item);
            }
            s.Add(list);
            ui.Show(s);
        }
    }
}

using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Kinetik.Diagnostics
{
    /// <summary>
    /// Flight recorder for play sessions (development builds only). Every session gets a folder:
    ///   events.jsonl  one JSON object per line: what happened, when, on which screen, and the
    ///                 numbers behind each decision (swing timing, dodge windows, button picks...)
    ///   body.jsonl    every body pose in the --replay format, so a session can be replayed
    ///   body2.jsonl   two-player rounds only: player 2's poses, same format (round 7)
    ///   summary.txt   counts and the last performance line, rewritten every 30 s
    /// Only body points and events are written: never camera images or sound, and nothing leaves
    /// the device. The game thread only queues lines; a background thread writes them.
    /// Replay a session with: Kasrat --replay FOLDER/body.jsonl
    /// </summary>
    public static class SessionLog
    {
#if KASRAT_DEV || DEVELOPMENT_BUILD || UNITY_EDITOR
        public const bool Allowed = true;
#else
        public const bool Allowed = false;
#endif
        public const long PoseCapBytes = 300L * 1024 * 1024;

        static volatile bool on;
        public static bool On => on;
        public static string Dir { get; private set; }
        /// <summary>The app screen and the running game, stamped on every line (set by the shell).</summary>
        public static volatile string State = "";
        public static volatile string Game = "";
        /// <summary>Two-player mode: set to 2 while player 2's body is being read, so its events carry
        /// "pl":2. 0 (the default) adds nothing, so one-player lines are unchanged.</summary>
        public static volatile int Player;
        static volatile int frame;

        static readonly ConcurrentQueue<string> events = new(), poses = new(), poses2 = new();
        static readonly Dictionary<string, int> counts = new();
        static readonly Dictionary<string, double> lastUnityLog = new();
        static readonly object countLock = new();
        static Thread writer;
        static volatile bool stopping;
        static AutoResetEvent wake;
        static StreamWriter eventsW, posesW, poses2W;
        static Stopwatch clock;
        static double clock0;
        static long poseBytes, poseLines, eventLines;
        static volatile bool posesCapped;
        static DateTime startedAt;
        static double nextSummary;
        static volatile string pendingSummary;
        static string lastPerf = "";
        static int marks;

        // ------------------------------------------------------------------ lifetime
        /// <summary>A new session folder: the T7 SSD on a Mac when it's mounted, else the app's own folder.</summary>
        public static IEnumerable<string> DefaultDirs()
        {
            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
#if UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            const string ssd = "/Volumes/T7_shield";
            if (Directory.Exists(ssd)) yield return Path.Combine(ssd, "Dev", "kasrat-logs", stamp);
#endif
            var root = Path.Combine(Application.persistentDataPath, "sessions");
            Prune(root, 19);
            yield return Path.Combine(root, stamp);
        }

        /// <summary>Starts logging into the first folder that can be written. Main thread.</summary>
        public static bool Start(IEnumerable<string> dirs)
        {
            if (on || !Allowed) return on;
            foreach (var dir in dirs)
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    eventsW = new StreamWriter(Path.Combine(dir, "events.jsonl"), false, new UTF8Encoding(false), 1 << 16);
                    posesW = new StreamWriter(Path.Combine(dir, "body.jsonl"), false, new UTF8Encoding(false), 1 << 16);
                    Dir = dir;
                    break;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Kinetik] session log: can't write to {dir} ({e.Message})");
                    eventsW?.Dispose(); posesW?.Dispose();
                    eventsW = posesW = null;
                }
            }
            if (Dir == null) return false;

            clock = Stopwatch.StartNew();
            clock0 = Time.realtimeSinceStartupAsDouble;
            startedAt = DateTime.Now;
            nextSummary = clock0 + 30.0;
            poseBytes = poseLines = eventLines = 0;
            posesCapped = false;
            stopping = false;
            wake = new AutoResetEvent(false);
            on = true;
            writer = new Thread(WriteLoop) { IsBackground = true, Name = "Kinetik session log" };
            writer.Start();
            Application.logMessageReceivedThreaded += OnUnityLog;
            TaskScheduler.UnobservedTaskException += OnTaskError;
            Application.quitting += Stop;
            Debug.Log($"[Kinetik] session log → {Dir}");
            return true;
        }

        public static void Stop()
        {
            if (!on) return;
            Event("session_end", ("seconds", Now() - clock0), ("events", eventLines), ("poses", poseLines), ("marks", marks));
            pendingSummary = Summary();
            on = false;
            stopping = true;
            wake?.Set();
            writer?.Join(3000);
            writer = null;
            try { eventsW?.Dispose(); posesW?.Dispose(); poses2W?.Dispose(); } catch { /* the disk went away */ }
            eventsW = posesW = poses2W = null;
            Application.logMessageReceivedThreaded -= OnUnityLog;
            TaskScheduler.UnobservedTaskException -= OnTaskError;
            Application.quitting -= Stop;
            Dir = null;
            lock (countLock) { counts.Clear(); lastUnityLog.Clear(); }
        }

        /// <summary>Once per frame from the shell: frame number, the 30-second summary, a writer nudge.</summary>
        public static void Tick(int frameCount, double now)
        {
            if (!on) return;
            frame = frameCount;
            if (now >= nextSummary)
            {
                nextSummary = now + 30.0;
                pendingSummary = Summary();
                wake.Set();
            }
        }

        /// <summary>Seconds on the same clock as Time.realtimeSinceStartupAsDouble; safe from any thread.</summary>
        public static double Now() => clock == null ? 0 : clock0 + clock.Elapsed.TotalSeconds;

        // ------------------------------------------------------------------ writing
        /// <summary>One event line. Fields are (name, value); values may be numbers, strings, bools,
        /// vectors, arrays or null. Safe from any thread.</summary>
        public static void Event(string type, params (string k, object v)[] fields)
        {
            if (!on) return;
            events.Enqueue(Line(type, Now(), frame, State, Game, fields, Player));
            Interlocked.Increment(ref eventLines);
            lock (countLock) counts[type] = counts.TryGetValue(type, out int n) ? n + 1 : 1;
            if (type == "perf") lastPerf = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        }

        /// <summary>One body-pose line (already formatted by PoseRecording.ToLine).</summary>
        public static void Pose(string line)
        {
            if (!on || posesCapped) return;
            poseBytes += line.Length + 1;
            poseLines++;
            if (poseBytes > PoseCapBytes)
            {
                posesCapped = true;
                Event("body_capped", ("bytes", poseBytes));
                return;
            }
            poses.Enqueue(line);
        }

        /// <summary>Player 2's body-pose line (two-player mode), written to body2.jsonl.</summary>
        public static void Pose2(string line)
        {
            if (!on || posesCapped) return;
            poseBytes += line.Length + 1;
            poseLines++;
            if (poseBytes > PoseCapBytes)
            {
                posesCapped = true;
                Event("body_capped", ("bytes", poseBytes));
                return;
            }
            poses2.Enqueue(line);
        }

        public static void Mark(string note = null)
        {
            marks++;
            Event("mark", ("n", marks), ("note", note));
        }

        /// <summary>Builds one JSON line. Public so the tests can check the format.</summary>
        public static string Line(string type, double t, int f, string state, string game, (string k, object v)[] fields, int player = 0)
        {
            var sb = new StringBuilder(192);
            sb.Append("{\"type\":"); Str(sb, type);
            sb.Append(",\"t\":"); Num(sb, t);
            sb.Append(",\"f\":").Append(f.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(state)) { sb.Append(",\"s\":"); Str(sb, state); }
            if (!string.IsNullOrEmpty(game)) { sb.Append(",\"g\":"); Str(sb, game); }
            if (player != 0) sb.Append(",\"pl\":").Append(player.ToString(CultureInfo.InvariantCulture));
            if (fields != null)
                foreach (var (k, v) in fields)
                {
                    sb.Append(',');
                    Str(sb, k);
                    sb.Append(':');
                    Value(sb, v);
                }
            sb.Append('}');
            return sb.ToString();
        }

        static void Value(StringBuilder sb, object v)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case string s: Str(sb, s); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); break;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); break;
                case float x: Num(sb, x); break;
                case double d: Num(sb, d); break;
                case Vector2 p: sb.Append('['); Num(sb, p.x); sb.Append(','); Num(sb, p.y); sb.Append(']'); break;
                case Vector3 p: sb.Append('['); Num(sb, p.x); sb.Append(','); Num(sb, p.y); sb.Append(','); Num(sb, p.z); sb.Append(']'); break;
                case Enum e: Str(sb, e.ToString()); break;
                case IEnumerable list:
                {
                    sb.Append('[');
                    bool first = true;
                    foreach (var item in list) { if (!first) sb.Append(','); Value(sb, item); first = false; }
                    sb.Append(']');
                    break;
                }
                default: Str(sb, Convert.ToString(v, CultureInfo.InvariantCulture)); break;
            }
        }

        static void Num(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) { sb.Append("null"); return; }
            sb.Append(d.ToString("0.#####", CultureInfo.InvariantCulture));
        }

        static void Str(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        static void WriteLoop()
        {
            while (true)
            {
                wake.WaitOne(250);
                bool last = stopping;
                Drain();
                if (last) break;
            }
        }

        static void Drain()
        {
            try
            {
                while (events.TryDequeue(out var l)) eventsW.WriteLine(l);
                while (poses.TryDequeue(out var p)) posesW.WriteLine(p);
                if (poses2W == null && !poses2.IsEmpty && Dir != null)
                    poses2W = new StreamWriter(Path.Combine(Dir, "body2.jsonl"), false, new UTF8Encoding(false), 1 << 16);
                while (poses2W != null && poses2.TryDequeue(out var p2)) poses2W.WriteLine(p2);
                eventsW.Flush();
                posesW.Flush();
                poses2W?.Flush();
                var summary = pendingSummary;
                if (summary != null && Dir != null)
                {
                    pendingSummary = null;
                    File.WriteAllText(Path.Combine(Dir, "summary.txt"), summary);
                }
            }
            catch (Exception)
            {
                // The SSD was unplugged or is full: stop logging rather than break the game.
                on = false;
            }
        }

        static string Summary()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Kasrat session log");
            sb.AppendLine($"started   {startedAt:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"length    {Now() - clock0:F0} s");
            sb.AppendLine($"folder    {Dir}");
            sb.AppendLine($"lines     {eventLines} events, {poseLines} body poses{(posesCapped ? " (body log capped)" : "")}");
            sb.AppendLine($"marks     {marks}");
            sb.AppendLine($"last perf {lastPerf}");
            sb.AppendLine();
            sb.AppendLine("events by type:");
            lock (countLock)
            {
                var keys = new List<string>(counts.Keys);
                keys.Sort(StringComparer.Ordinal);
                foreach (var k in keys) sb.AppendLine($"  {k,-22} {counts[k]}");
            }
            sb.AppendLine();
            sb.AppendLine("Replay it with:  Kasrat --replay \"" + Dir + "/body.jsonl\"");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ Unity's own log and lost task errors
        static void OnUnityLog(string msg, string stack, LogType type)
        {
            if (!on || msg == null) return;
            // The same message over and over (a warning every frame) is logged once per 2 s.
            double now = Now();
            lock (countLock)
            {
                if (lastUnityLog.TryGetValue(msg, out double last) && now - last < 2.0) return;
                lastUnityLog[msg] = now;
                if (lastUnityLog.Count > 500) lastUnityLog.Clear();
            }
            bool bad = type is LogType.Error or LogType.Exception or LogType.Assert or LogType.Warning;
            Event("log", ("level", type.ToString()), ("msg", msg), ("stack", bad && !string.IsNullOrEmpty(stack) ? stack : null));
        }

        static void OnTaskError(object sender, UnobservedTaskExceptionEventArgs e) =>
            Event("error", ("where", "task"), ("msg", e.Exception?.ToString()));

        static void Prune(string root, int keep)
        {
            try
            {
                if (!Directory.Exists(root)) return;
                var dirs = new List<string>(Directory.GetDirectories(root));
                dirs.Sort(StringComparer.Ordinal);
                for (int i = 0; i < dirs.Count - keep; i++) Directory.Delete(dirs[i], true);
            }
            catch (Exception) { /* old logs are best effort */ }
        }
    }
}

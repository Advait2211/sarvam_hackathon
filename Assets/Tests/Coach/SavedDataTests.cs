using System;
using System.IO;
using Kasrat.Coach;
using NUnit.Framework;

namespace Kasrat.Tests
{
    /// <summary>What is written to disk and read from the language files. These need Unity's own JSON reader.</summary>
    [Category("Unity")]
    public class SavedDataTests
    {
        string path;
        [SetUp] public void SetUp() => path = Path.Combine(Path.GetTempPath(), "kasrat-test-" + Guid.NewGuid().ToString("N") + ".jsonl");
        [TearDown] public void TearDown() { if (File.Exists(path)) File.Delete(path); }

        static SetRecord Rec(string start, string ex, int good) => new SetRecord { start = start, exercise = ex, good = good, target = 12, seconds = 30 };

        [Test]
        public void SetsComeBackAfterARestart()
        {
            var r = new SetRig("squat").Go();
            r.Demo(3); r.Move(2f, u => r.s.duck = 0.6f * SetRig.Hump(u)); r.Stand(1f);
            r.run.Stop(r.t);
            new WorkoutLog(path).Add(SetRecord.From(r.run, new DateTime(2026, 12, 26, 18, 5, 0), r.t));
            File.AppendAllText(path, "{\"start\":\"2026-12-2");   // the app died halfway through a line
            var back = new WorkoutLog(path);
            Assert.AreEqual(1, back.sets.Count);
            var s = back.sets[0];
            Assert.AreEqual(3, s.good); Assert.AreEqual(1, s.partial); Assert.IsFalse(s.finished);
            Assert.AreEqual("squat.lower", s.mistakes[0].cue); Assert.AreEqual(1, s.mistakes[0].count);
            Assert.AreEqual(new DateTime(2026, 12, 26), s.Day);
        }

        [Test]
        public void EmptySetsArentSaved()
        {
            var log = new WorkoutLog(path);
            log.Add(Rec("2026-12-26T10:00:00", "squat", 0));
            Assert.IsEmpty(log.sets); Assert.IsFalse(File.Exists(path));
        }

        [Test]
        public void StreakCountsDaysInARow()
        {
            var log = new WorkoutLog(path);
            foreach (var d in new[] { "2026-12-20", "2026-12-23", "2026-12-24", "2026-12-25" }) log.Add(Rec(d + "T09:00:00", "squat", 5));
            Assert.AreEqual(3, log.DayStreak(new DateTime(2026, 12, 25)));
            Assert.AreEqual(3, log.DayStreak(new DateTime(2026, 12, 26)), "today's workout is still to come");
            Assert.AreEqual(0, log.DayStreak(new DateTime(2026, 12, 27)));
            Assert.AreEqual(5, log.Best("squat")); Assert.AreEqual(0, log.Best("jack"));
        }

        [Test]
        public void EveryExerciseHasItsWords()
        {
            Cues.Load("en");
            foreach (var e in ExerciseList.All()) { Assert.IsTrue(Cues.Has(e.Id + ".name"), e.Id); Assert.IsTrue(Cues.Has(e.Id + ".how"), e.Id); }
        }
    }
}

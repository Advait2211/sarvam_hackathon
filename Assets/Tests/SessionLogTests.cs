using System.IO;
using Kinetik.Diagnostics;
using NUnit.Framework;
using UnityEngine;

namespace Kinetik.Tests
{
    public class SessionLogTests
    {
        [Test]
        public void LineIsCompactJsonWithEscapedTextAndNullForBadNumbers()
        {
            string line = SessionLog.Line("pick", 12.345678, 7, "Menu", "poprush", new (string, object)[]
            {
                ("label", "Say \"hi\"\n\tback\\slash"),
                ("ok", true),
                ("n", 3),
                ("x", 0.1f),
                ("bad", float.NaN),
                ("inf", double.PositiveInfinity),
                ("v", new Vector2(1.5f, -2f)),
                ("list", new[] { 1, 2 }),
                ("none", null),
            });
            Assert.AreEqual(
                "{\"type\":\"pick\",\"t\":12.34568,\"f\":7,\"s\":\"Menu\",\"g\":\"poprush\"," +
                "\"label\":\"Say \\\"hi\\\"\\n\\tback\\\\slash\",\"ok\":true,\"n\":3,\"x\":0.1,\"bad\":null,\"inf\":null," +
                "\"v\":[1.5,-2],\"list\":[1,2],\"none\":null}",
                line);
        }

        [Test]
        public void ControlCharactersAreEscapedAndEmptyScreenIsLeftOut()
        {
            string line = SessionLog.Line("log", 1, 0, "", "", new (string, object)[] { ("msg", "a\u0001b") });
            Assert.AreEqual("{\"type\":\"log\",\"t\":1,\"f\":0,\"msg\":\"a\\u0001b\"}", line);
        }

        [Test]
        public void SessionWritesEventsAndPosesToItsFolderOnStop()
        {
            string dir = Path.Combine(Path.GetTempPath(), "kinetik-log-test-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                Assert.IsTrue(SessionLog.Start(new[] { dir }));
                SessionLog.Event("hello", ("n", 1));
                SessionLog.Event("hello", ("n", 2));
                SessionLog.Pose("{\"t\":1}");
                SessionLog.Stop();
                Assert.IsFalse(SessionLog.On);

                var events = File.ReadAllLines(Path.Combine(dir, "events.jsonl"));
                // The two hellos, in order, then session_end last (Unity's own log lines may sit in between).
                var hellos = System.Array.FindAll(events, l => l.StartsWith("{\"type\":\"hello\""));
                Assert.AreEqual(2, hellos.Length);
                StringAssert.Contains("\"n\":1", hellos[0]);
                StringAssert.Contains("\"n\":2", hellos[1]);
                StringAssert.StartsWith("{\"type\":\"session_end\"", events[events.Length - 1]);
                Assert.AreEqual(new[] { "{\"t\":1}" }, File.ReadAllLines(Path.Combine(dir, "body.jsonl")));
                StringAssert.Contains("hello", File.ReadAllText(Path.Combine(dir, "summary.txt")));

                // Once stopped, nothing more is accepted.
                SessionLog.Event("late");
                Assert.IsFalse(File.ReadAllText(Path.Combine(dir, "events.jsonl")).Contains("late"));
            }
            finally
            {
                SessionLog.Stop();
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}

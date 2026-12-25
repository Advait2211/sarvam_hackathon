using System;
using System.Collections.Generic;
using UnityEngine;

namespace Kasrat.Coach
{
    /// <summary>
    /// The coach's words, one file per language: Resources/Cues/en.json, hi.json, mr.json ... Every line has an id, and
    /// the same id names its recorded Sarvam audio (sarvam/make_voice.py makes both). A line missing in a language falls back to English.
    /// </summary>
    public static class Cues
    {
        [Serializable] class Line { public string id, text; }
        [Serializable] class Pack { public string lang; public Line[] lines; }

        static readonly Dictionary<string, string> lines = new();
        public static string Language { get; private set; } = "";

        public static void Load(string lang)
        {
            lines.Clear();
            Add("en");
            if (lang != "en") Add(lang);
            Language = lang;
        }

        static void Add(string lang)
        {
            var file = Resources.Load<TextAsset>("Cues/" + lang);
            if (file == null) { Debug.LogWarning("[Kasrat] no cue file for " + lang); return; }
            foreach (var l in JsonUtility.FromJson<Pack>(file.text).lines) lines[l.id] = l.text;
        }

        /// <summary>The words for a cue; the id itself when there are none, so a missing line is easy to spot.</summary>
        public static string Text(string id) => string.IsNullOrEmpty(id) ? "" : lines.TryGetValue(id, out var s) ? s : id;
        public static bool Has(string id) => lines.ContainsKey(id);
    }
}

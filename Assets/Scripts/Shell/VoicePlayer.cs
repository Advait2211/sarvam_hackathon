using System.Collections.Generic;
using Kasrat.Coach;
using UnityEngine;

namespace Kasrat.Shell
{
    /// <summary>
    /// The coach's voice: plays the lines Bulbul said ahead of time (Resources/Voice, made by sarvam/make_voice.py), so a correction
    /// arrives while you are still in the rep, with or without a network.
    /// </summary>
    public sealed class VoicePlayer : MonoBehaviour, ICoachVoice
    {
        /// <summary>The sound is still in the room for a moment after it ends; the microphone has to wait that long.</summary>
        const float EchoSeconds = 0.25f;
        /// <summary>A number with only this much left may be followed by the next.</summary>
        const float NearlyOver = 0.12f;

        AudioSource source;
        readonly Dictionary<string, AudioClip> clips = new();
        string language = "";
        /// <summary>The line that is playing (null while it is only a number), and the one waiting for it to end.</summary>
        string line, waiting;
        float soundedAt = -10f;

        public static VoicePlayer Create(Transform parent)
        {
            var go = new GameObject("Voice");
            go.transform.SetParent(parent, false);
            if (FindAnyObjectByType<AudioListener>() == null) go.AddComponent<AudioListener>();
            var v = go.AddComponent<VoicePlayer>();
            v.source = go.AddComponent<AudioSource>();
            v.source.playOnAwake = false;
            v.source.spatialBlend = 0f;
            return v;
        }

        /// <summary>Loads every line of the language at once, so nothing has to load in the middle of a rep.</summary>
        public void SetLanguage(string code)
        {
            if (code == language) return;
            Stop();
            source.clip = null;
            language = code;
            clips.Clear();
            foreach (var c in Resources.LoadAll<AudioClip>("Voice/" + code)) clips[c.name] = c;
            Resources.UnloadUnusedAssets();
        }

        /// <summary>A line missing in the language is said in English; a missing number is left out, since two languages in one count confuse.</summary>
        AudioClip Find(string name, bool isLine)
        {
            if (clips.TryGetValue(name, out var c)) return c;
            if (isLine && language != "en") c = Resources.Load<AudioClip>("Voice/en/" + name);
            clips[name] = c;
            return c;
        }

        AudioClip Line(string cue) => string.IsNullOrEmpty(cue) ? null : Find(cue.Replace('.', '_'), true);

        public void Say(string cue, int priority)
        {
            waiting = null;
            var c = Line(cue);
            if (c != null) Sound(c, cue);
        }

        /// <summary>Says this line once the voice is quiet. Only one waits; the newest is the one that matters.</summary>
        public void SayWhenQuiet(string cue)
        {
            if (source.isPlaying) waiting = cue;
            else Say(cue, 0);
        }

        public void Count(int n)
        {
            if (source.isPlaying)
            {
                if (line != null) return;   // what to fix matters more than the number, which is on the screen
                // Fast knees come quicker than numbers can be said: finish the one being said, and keep the fives.
                if (n % 5 != 0 && source.clip != null && source.clip.length - source.time > NearlyOver) return;
            }
            var c = Find("n" + n, false);
            if (c != null) Sound(c, null);
        }

        /// <summary>Plays a voice made just now (the summary after a set).</summary>
        public void Play(AudioClip clip)
        {
            waiting = null;
            if (clip != null) Sound(clip, "");
        }

        public void Stop() { waiting = null; line = null; source.Stop(); }

        void Sound(AudioClip c, string cue)
        {
            source.Stop();
            line = cue;
            source.clip = c;
            source.Play();
            soundedAt = Time.realtimeSinceStartup;
        }

        /// <summary>The coach can be heard, or could be a moment ago.</summary>
        public bool Speaking => source.isPlaying || Time.realtimeSinceStartup - soundedAt < EchoSeconds;
        public bool Saying(string cue) => source.isPlaying && line == cue;

        void Update()
        {
            if (source.isPlaying) { soundedAt = Time.realtimeSinceStartup; return; }
            line = null;
            if (waiting != null) Say(waiting, 0);
        }
    }
}

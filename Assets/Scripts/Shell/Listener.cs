using System;
using System.Collections;
using Kasrat.Coach;
using UnityEngine;

namespace Kasrat.Shell
{
    /// <summary>
    /// Listens for "start", "stop", "next one" from across the room. Off until you turn it on, and the microphone is only open while it is on.
    /// Only the moments someone speaks leave the device, never the coach's own voice.
    /// </summary>
    public sealed class Listener : MonoBehaviour
    {
        const int RingSeconds = 4;

        SarvamLink link;
        Func<bool> coachSpeaking;
        readonly SpeechGate gate = new();
        Resampler resampler;
        AudioClip ring;
        float[] block;
        float[] mono;
        int readAt;
        bool on, opening, refused, missing;
        float retryAt;

        /// <summary>The screen we are on, so "again" can mean the right thing; and the coach's language.</summary>
        public Func<string> State, Language;
        /// <summary>What to do ("none" when it wasn't meant for the app) and the words that were heard.</summary>
        public event Action<string, string> Heard;

        public static Listener Create(Transform parent, SarvamLink link, Func<bool> coachSpeaking)
        {
            var go = new GameObject("Listener");
            go.transform.SetParent(parent, false);
            var l = go.AddComponent<Listener>();
            l.link = link; l.coachSpeaking = coachSpeaking;
            return l;
        }

        public bool On
        {
            get => on;
            set
            {
                if (value == on) return;
                on = value; refused = missing = false;
                if (on) Open(); else Close();
            }
        }

        /// <summary>Why it can't hear you, as a line to show ("" when it can, or is off).</summary>
        public string Problem => !on ? "" : refused || missing ? "ui.nomic" : link != null && !link.Online ? "ui.nohelper" : "";

        // ---- opening and closing
        void Open() { if (on && !opening && ring == null && isActiveAndEnabled) StartCoroutine(OpenWhenAllowed()); }

        IEnumerator OpenWhenAllowed()
        {
            opening = true;
            bool allowed;
#if UNITY_ANDROID && !UNITY_EDITOR
            allowed = UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone);
            if (!allowed)
            {
                bool answered = false;
                var ask = new UnityEngine.Android.PermissionCallbacks();
                ask.PermissionGranted += _ => { allowed = true; answered = true; };
                ask.PermissionDenied += _ => answered = true;
                ask.PermissionRequestDismissed += _ => answered = true;
                UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Microphone, ask);
                while (!answered) yield return null;
            }
#else
            if (!Application.HasUserAuthorization(UserAuthorization.Microphone)) yield return Application.RequestUserAuthorization(UserAuthorization.Microphone);
            allowed = Application.HasUserAuthorization(UserAuthorization.Microphone);
#endif
            opening = false;
            if (!on) yield break;   // turned off while the question was on the screen
            refused = !allowed;
            missing = allowed && !Begin();
            retryAt = Time.realtimeSinceStartup + 3f;
        }

        bool Begin()
        {
            if (Microphone.devices.Length == 0) return false;
            Microphone.GetDeviceCaps(null, out int least, out int most);   // both 0: any rate will do
            int rate = most == 0 ? SpeechGate.Rate : Mathf.Clamp(SpeechGate.Rate, least, most);
            ring = Microphone.Start(null, true, RingSeconds, rate);
            if (ring == null) return false;
            int n = ring.frequency / 50;
            block = new float[n * ring.channels]; mono = new float[n];
            resampler = ring.frequency == SpeechGate.Rate ? null : new Resampler(ring.frequency);
            readAt = 0;
            gate.Reset();
            return true;
        }

        void Close()
        {
            if (ring == null) return;
            Microphone.End(null);
            Destroy(ring);
            ring = null;
            gate.Reset();
        }

        void OnApplicationPause(bool away) { if (away) Close(); else Open(); }
        void OnEnable() => Open();
        void OnDisable() { opening = false; Close(); }   // the question's coroutine ends with us

        // ---- listening
        void Update()
        {
            if (!on || opening || refused) return;   // a refusal isn't asked about again until you turn it off and on
            if (ring == null || !Microphone.IsRecording(null))
            {
                // Unplugged, or taken by a call: look again now and then.
                if (Time.realtimeSinceStartup < retryAt) return;
                retryAt = Time.realtimeSinceStartup + 3f;
                Close(); Open();
                return;
            }
            int at = Microphone.GetPosition(null);
            if (at < 0 || at >= ring.samples) return;
            if (coachSpeaking != null && coachSpeaking() || !link.Online) { readAt = at; gate.Reset(); return; }
            // Whole blocks only. One that reaches past the end of the ring is read on from its start by Unity.
            for (int left = (at - readAt + ring.samples) % ring.samples; left >= mono.Length; left -= mono.Length)
            {
                ring.GetData(block, readAt);
                readAt = (readAt + mono.Length) % ring.samples;
                int c = ring.channels;
                for (int i = 0; i < mono.Length; i++) { float x = 0; for (int k = 0; k < c; k++) x += block[i * c + k]; mono[i] = x / c; }
                var ready = mono;
                int n = resampler == null ? mono.Length : resampler.Convert(mono, mono.Length, out ready);
                if (gate.Add(ready, n, out var phrase)) Send(phrase);
            }
        }

        void Send(float[] phrase)
        {
            link.Hear(Wav.Write(phrase, SpeechGate.Rate), Language?.Invoke() ?? "en", State?.Invoke() ?? "", (action, heard) =>
            {
                if (on && !string.IsNullOrEmpty(heard)) Heard?.Invoke(string.IsNullOrEmpty(action) ? "none" : action, heard);
            });
        }
    }
}

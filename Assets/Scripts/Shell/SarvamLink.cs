using System;
using System.Collections;
using System.Collections.Generic;
using Kasrat.Coach;
using UnityEngine;
using UnityEngine.Networking;

namespace Kasrat.Shell
{
    /// <summary>
    /// Talks to the helper on your computer (sarvam/server.py), which holds the Sarvam key and makes the live calls: what did they say, and
    /// how did the set go. The only file in the app that uses the network, and it never sees the camera. Without the helper all the rest works.
    /// </summary>
    public sealed class SarvamLink : MonoBehaviour
    {
        [Serializable] class HearReply { public string heard, action; public float sure; }
        [Serializable] class SummaryReply { public string text, wav; }
        [Serializable] class SummaryAsk
        {
            public string lang, exercise;
            public int target, good, partial, bestClean;
            public float held, seconds;
            public bool finished;
            public List<SetRecord.Mistake> mistakes;
            public int bestBefore, streak;
        }

        string address = "http://127.0.0.1:8787", token = "";
        UnityWebRequest hearing, asking;
        AudioClip lastSummary;

        /// <summary>The helper answered last time we looked.</summary>
        public bool Online { get; private set; }
        /// <summary>A phrase is on its way; another one would be dropped.</summary>
        public bool Hearing => hearing != null;

        public static SarvamLink Create(Transform parent)
        {
            var go = new GameObject("Sarvam");
            go.transform.SetParent(parent, false);
            return go.AddComponent<SarvamLink>();
        }

        void Awake()
        {
            // The phone build writes this file: the computer's address in the house, and a password for it.
            var file = Resources.Load<TextAsset>("server");
            if (file == null) return;
            var lines = file.text.Split('\n');
            if (lines[0].Trim().Length > 0) address = lines[0].Trim().TrimEnd('/');
            if (lines.Length > 1) token = lines[1].Trim();
        }

        void OnEnable() => StartCoroutine(Watch());

        IEnumerator Watch()
        {
            while (true)
            {
                using (var r = UnityWebRequest.Get(address + "/health"))
                {
                    Sign(r, 2);
                    yield return r.SendWebRequest();
                    Online = r.result == UnityWebRequest.Result.Success;
                }
                for (float t = Time.realtimeSinceStartup; Time.realtimeSinceStartup - t < (Online ? 30f : 5f);) yield return null;
            }
        }

        void Sign(UnityWebRequest r, int seconds)
        {
            r.timeout = seconds;
            if (token.Length > 0) r.SetRequestHeader("X-Kasrat-Token", token);
        }

        UnityWebRequest Post(string path, byte[] body, string kind, int seconds)
        {
            var r = new UnityWebRequest(address + path, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(body) { contentType = kind }, downloadHandler = new DownloadHandlerBuffer(),
            };
            Sign(r, seconds);
            return r;
        }

        /// <summary>The reply, or null when there was none to use.</summary>
        T Reply<T>(UnityWebRequest r) where T : class
        {
            if (r.result == UnityWebRequest.Result.ConnectionError) Online = false;
            if (r.result != UnityWebRequest.Result.Success) { Debug.LogWarning($"[Kasrat] helper: {r.error}"); return null; }
            try { return JsonUtility.FromJson<T>(r.downloadHandler.text); }
            catch (ArgumentException) { Debug.LogWarning("[Kasrat] helper: a reply that isn't JSON"); return null; }
        }

        /// <summary>What did they say, and what do they want? done(action, words), or done(null, null) when it failed. One at a time: a phrase during another is dropped.</summary>
        public void Hear(byte[] wav, string lang, string state, Action<string, string> done)
        {
            if (hearing != null) return;
            hearing = Post($"/hear?lang={Uri.EscapeDataString(lang)}&state={Uri.EscapeDataString(state)}", wav, "audio/wav", 10);
            StartCoroutine(Hear(hearing, done));
        }

        IEnumerator Hear(UnityWebRequest r, Action<string, string> done)
        {
            yield return r.SendWebRequest();
            var a = Reply<HearReply>(r);
            r.Dispose();
            hearing = null;
            done?.Invoke(a?.action, a?.heard);
        }

        /// <summary>A few words about the set, written and spoken just now. done(null, null) when it failed; not called at all once cancelled.</summary>
        public void Summary(string lang, SetRecord s, int bestBefore, int streak, Action<string, AudioClip> done)
        {
            CancelSummary();
            var ask = new SummaryAsk
            {
                lang = lang, exercise = s.exercise, target = s.target, good = s.good, partial = s.partial, bestClean = s.bestClean, held = s.held,
                seconds = s.seconds, finished = s.finished, mistakes = s.mistakes, bestBefore = bestBefore, streak = streak,
            };
            asking = Post("/summary", System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(ask)), "application/json", 20);
            StartCoroutine(Summary(asking, done));
        }

        IEnumerator Summary(UnityWebRequest r, Action<string, AudioClip> done)
        {
            yield return r.SendWebRequest();
            if (asking != r) { r.Dispose(); yield break; }   // cancelled: that screen is gone
            var a = Reply<SummaryReply>(r);
            r.Dispose();
            asking = null;
            if (string.IsNullOrEmpty(a?.text)) { done?.Invoke(null, null); yield break; }
            done?.Invoke(a.text, Clip(a.wav));
        }

        public void CancelSummary()
        {
            var r = asking;
            asking = null;
            r?.Abort();
        }

        /// <summary>Null when there is no sound in it; the words still show.</summary>
        AudioClip Clip(string base64)
        {
            byte[] wav;
            try { wav = Convert.FromBase64String(base64 ?? ""); } catch (FormatException) { return null; }
            if (!Wav.Read(wav, out var samples, out int rate, out int channels)) return null;
            if (lastSummary != null) Destroy(lastSummary);
            lastSummary = AudioClip.Create("summary", samples.Length / channels, channels, rate, false);
            lastSummary.SetData(samples, 0);
            return lastSummary;
        }

        void OnDisable()
        {
            // Coroutines end here, so nobody else would let go of these.
            StopAllCoroutines();
            hearing?.Dispose(); asking?.Dispose();
            hearing = asking = null;
            Online = false;
        }
    }
}

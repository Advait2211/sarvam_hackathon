"""The Sarvam calls Kasrat makes, in one place. Plain Python, nothing to install.

The key is read from SARVAM_API_KEY, or from the .env file next to this folder (which git ignores). It is only ever used here, on your
computer: it is not in the app, not in the repository and never printed.
"""
import base64, json, os, time, urllib.error, urllib.request, uuid

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BASE = "https://api.sarvam.ai"
SPEECH, HEAR, TRANSLATE, CHAT, DECIDE = "bulbul:v4-flash", "saaras:v4", "mayura:v1", "sarvam-105b", "sarvam-prism"


class SarvamError(Exception):
    def __init__(self, code, message):
        super().__init__(f"Sarvam {code}: {message}")
        self.code = code


def key():
    k = os.environ.get("SARVAM_API_KEY", "")
    path = os.path.join(REPO, ".env")
    if not k and os.path.exists(path):
        for line in open(path, encoding="utf-8"):
            if line.startswith("SARVAM_API_KEY="):
                k = line.split("=", 1)[1].strip().strip("'\"")
    if not k:
        raise SystemExit("No Sarvam key. Put SARVAM_API_KEY=... in a file called .env in the project folder.")
    return k


def _post(path, body, kind="application/json", tries=5, timeout=40):
    """Tries again only when that can help: too many requests, or a fault on their side. A bad key or empty credits stops at once."""
    for n in range(tries):
        req = urllib.request.Request(BASE + path, body, {"api-subscription-key": key(), "Content-Type": kind, "User-Agent": "kasrat/0.1"})
        try:
            with urllib.request.urlopen(req, timeout=timeout) as r:
                return json.load(r)
        except urllib.error.HTTPError as e:
            text = e.read().decode("utf-8", "replace")[:300]
            if (e.code != 429 and e.code < 500) or n == tries - 1:
                raise SarvamError(e.code, text) from None
        except (urllib.error.URLError, TimeoutError) as e:
            if n == tries - 1:
                raise SarvamError(0, f"no connection ({e})") from None
        time.sleep(min(20, 1.5 * 2 ** n))


def _json(path, data, **k):
    return _post(path, json.dumps(data).encode(), **k)


def translate(text, lang, mode="modern-colloquial"):
    """Mayura: English to a spoken, everyday style."""
    return _json("/translate", {"input": text, "source_language_code": "en-IN", "target_language_code": lang, "model": TRANSLATE, "mode": mode})["translated_text"]


def speak(text, lang, speaker, pace=1.0, rate=24000, **k):
    """Bulbul: words to a WAV file (bytes)."""
    r = _json("/text-to-speech", {"text": text, "language_code": lang, "model": SPEECH, "speaker": speaker, "pace": pace, "speech_sample_rate": rate}, **k)
    return base64.b64decode("".join(r["audios"]))


def hear(wav, lang="unknown", mode="transcribe", keyterms=(), **k):
    """Saaras: a WAV file (bytes) to words. Returns (words, language code)."""
    b = uuid.uuid4().hex
    fields = {"model": HEAR, "mode": mode, "language_code": lang}
    if keyterms:
        fields["keyterms"] = json.dumps(list(keyterms), ensure_ascii=False)
    body = b"".join(f'--{b}\r\nContent-Disposition: form-data; name="{n}"\r\n\r\n{v}\r\n'.encode() for n, v in fields.items())
    body += f'--{b}\r\nContent-Disposition: form-data; name="file"; filename="voice.wav"\r\nContent-Type: audio/wav\r\n\r\n'.encode() + wav + f"\r\n--{b}--\r\n".encode()
    r = _post("/speech-to-text", body, f"multipart/form-data; boundary={b}", **k)
    return r.get("transcript") or "", r.get("language_code") or lang


def chat(system, user, max_tokens=700, schema=None, think="none", temperature=0.4, **k):
    """Sarvam 105B, through Token Factory."""
    data = {"model": CHAT, "messages": [{"role": "system", "content": system}, {"role": "user", "content": user}],
            "max_tokens": max_tokens, "temperature": temperature, "reasoning_effort": think}
    if schema:
        data["response_format"] = {"type": "json_schema", "json_schema": {"name": "answer", "strict": True, "schema": schema}}
    c = _json("/v2/chat/completions", data, **k)["choices"][0]
    text = (c["message"].get("content") or "").strip()
    if c.get("finish_reason") == "length" or not text:
        raise SarvamError(200, f"the answer was cut off ({c.get('finish_reason')})")
    return json.loads(text) if schema else text


def decide(state, question, options, **k):
    """Prism: which one of these options fits? Returns (option, how sure 0..1)."""
    a = _json("/v2/systemone", {"model": DECIDE, "state": state, "questions": {"q": {"type": "choice", "instructions": question, "criteria": options}}}, **k)["answers"]["q"]
    return a["choice"], float(a.get("confidence") or a.get("probabilities", {}).get(a["choice"], 0))


def yes(state, questions, **k):
    """Prism: many yes/no questions at once, {id: question} -> {id: how likely yes, 0..1}."""
    a = _json("/v2/systemone", {"model": DECIDE, "state": state, "questions": {f"q{n}": {"type": "noul", "instructions": q} for n, q in enumerate(questions.values())}}, **k)["answers"]
    return {i: float(a[f"q{n}"]["noul"]) for n, i in enumerate(questions)}

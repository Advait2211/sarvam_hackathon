"""Tries the helper (server.py) for real: Bulbul speaks commands, and Saaras and Prism have to get them right.

  python3 sarvam/test_live.py           everything; uses Sarvam credits, well under ₹2 a run
  python3 sarvam/test_live.py --free    only the checks that cost nothing

The spoken commands are kept in the temp folder, so they are paid for once.
"""
import base64, concurrent.futures as cf, hashlib, io, json, os, random, struct, sys, tempfile, threading, time, urllib.error, urllib.request, wave
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import api, server
from languages import LANGS

CLIPS = os.path.join(tempfile.gettempdir(), "kasrat-test-voice")
# spoken in, app's language, screen, words, what it must do
SPOKEN = [
    ("hi", "hi", "setup", "शुरू करो", "start"), ("hi", "hi", "playing", "रुको ज़रा", "pause"), ("hi", "hi", "menu", "स्क्वैट्स करना है", "ex:squat"),
    ("hi", "hi", "menu", "मराठी में बोलो", "lang:mr"), ("mr", "mr", "summary", "पुन्हा करूया", "again"), ("mr", "mr", "summary", "पुढचा व्यायाम", "next"),
    ("en", "en", "playing", "Stop, I'm done", "finish"), ("en", "en", "menu", "Show my past workouts", "history"), ("en", "en", "playing", "Stop", "finish pause"),
    ("ta", "ta", "menu", "ஜம்பிங் ஜாக்ஸ்", "ex:jack"), ("ta", "ta", "paused", "தொடரலாம்", "resume"),
    ("en", "hi", "setup", "Start", "start"), ("en", "hi", "menu", "Bottle press", "ex:press"), ("hi", "en", "setup", "शुरू करो", "start"), ("hi", "en", "playing", "रुको ज़रा", "pause"),
    ("hi", "hi", "playing", "माँ, खाना कब बनेगा?", "none"), ("en", "en", "menu", "Did you see the match yesterday?", "none"),
]
SQUATS = {"lang": "hi", "exercise": "squat", "target": 12, "good": 10, "partial": 2, "bestClean": 6, "held": 0, "seconds": 48, "finished": True,
          "mistakes": [{"cue": "squat.knees", "count": 3}, {"cue": "squat.lower", "count": 2}], "bestBefore": 8, "streak": 3}
TREE = {"lang": "en", "exercise": "tree", "target": 15, "good": 0, "partial": 0, "bestClean": 0, "held": 27.4, "seconds": 41, "finished": False,
        "mistakes": [], "bestBefore": 20, "streak": 1}
failed = []


def result(ok, name, took=None, note=""):
    if not ok: failed.append(name)
    print(f"{'ok  ' if ok else 'FAIL'} {'' if took is None else f'{took:4.1f}s':5} {name}{'  ' + note if note else ''}", flush=True)


def start(word=None):
    srv = server.ThreadingHTTPServer(("127.0.0.1", 0), type("H", (server.Handler,), {"word": word}))
    srv.daemon_threads = True
    threading.Thread(target=srv.serve_forever, daemon=True).start()
    return srv


def ask(srv, path, body=None, **headers):
    req = urllib.request.Request(f"http://127.0.0.1:{srv.server_address[1]}{path}", body, {k.replace("_", "-"): v for k, v in headers.items()})
    t = time.time()
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            return r.status, json.load(r), time.time() - t
    except urllib.error.HTTPError as e:
        return e.code, json.load(e), time.time() - t


def sound(samples):
    b = io.BytesIO()
    with wave.open(b, "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(16000); w.writeframes(struct.pack(f"<{len(samples)}h", *samples))
    return b.getvalue()


def clip(lang, text):
    os.makedirs(CLIPS, exist_ok=True)
    p = os.path.join(CLIPS, hashlib.sha1(f"{lang}|{text}".encode()).hexdigest()[:12] + ".wav")
    if not os.path.exists(p):
        wav = api.speak(text, LANGS[lang][0], LANGS[lang][2], 1.0, 16000)
        with open(p, "wb") as f: f.write(wav)
    with open(p, "rb") as f: return f.read()


def free(srv, locked):
    quiet, good = sound([0] * 8000), json.dumps(SQUATS).encode()
    for name, want, got in (
        ("health", 200, ask(srv, "/health")),
        ("no token", 401, ask(locked, "/summary", good)),
        ("wrong token", 401, ask(locked, "/summary", good, X_Kasrat_Token="guess")),
        ("right token gets through", 400, ask(locked, "/summary", b"{}", X_Kasrat_Token="secret")),
        ("another site's address", 403, ask(srv, "/summary", good, Host="evil.example")),
        ("a web page", 403, ask(srv, "/summary", good, Origin="http://evil.example")),
        ("sound too big", 413, ask(srv, "/hear?lang=hi&state=menu", b"0" * 1_200_000)),
        ("not a sound", 400, ask(srv, "/hear?lang=hi&state=menu", b"hello")),
        ("unknown language", 400, ask(srv, "/hear?lang=xx&state=menu", quiet)),
        ("unknown screen", 400, ask(srv, "/hear?lang=hi&state=xx", quiet)),
        ("summary: words for a number", 400, ask(srv, "/summary", json.dumps({**SQUATS, "good": "10"}).encode())),
        ("summary: made-up mistake", 400, ask(srv, "/summary", json.dumps({**SQUATS, "mistakes": [{"cue": "../x", "count": 1}]}).encode())),
        ("summary: not JSON", 400, ask(srv, "/summary", b"[")),
    ):
        result(got[0] == want, name, note="" if got[0] == want else f"{got[0]} instead of {want}")
    code, r, _ = ask(srv, "/hear?lang=hi&state=summary", quiet)
    result(code == 200 and r["action"] == "none", "silence is not sent or paid for")
    facts = server.set_facts(SQUATS)
    result(server.refused("आपने 99 स्क्वैट्स किए।", "hi", facts[1]) and server.refused("आपने ९९ स्क्वैट्स किए।", "hi", facts[1]) and not server.refused("आपने 10 स्क्वैट्स किए।", "hi", facts[1]), "an invented number is refused")
    result(all(server.set_facts({**SQUATS, "lang": l})[1] == {10} for l in LANGS), "only the numbers in the facts are allowed, in every language")
    result(bool(server.refused("हा तुझा विक्रम आहे.", "mr", {10})) and not server.refused("तुम्ही छान केले.", "mr", {10}), "the familiar 'you' is refused")
    # When Sarvam 105B is away, or keeps inventing, the ready lines are used; empty credits are reported.
    real = api.chat
    try:
        def away(*a, **k): raise api.SarvamError(0, "test")
        api.chat = away
        for lang in LANGS:
            text = server.write_summary(lang, *server.set_facts({**SQUATS, "lang": lang}))
            result("10" in text and "{0}" not in text, f"summary without the writer, {lang}", note=text)
        api.chat = lambda *a, **k: "आपने 99 किए।"
        result("99" not in server.write_summary("hi", *facts), "a writer who keeps inventing is not used")
        def broke(*a, **k): raise api.SarvamError(402, "test")
        api.chat = broke
        code, body, _ = ask(srv, "/summary", good)
        result(code == 402 and "credits" in body["error"], "empty credits are reported", note=body["error"])
    finally:
        api.chat = real


def paid(srv):
    def command(c):
        spoken, lang, screen, words, want = c
        return c, ask(srv, f"/hear?lang={lang}&state={screen}", clip(spoken, words))
    with cf.ThreadPoolExecutor(5) as pool:
        for (spoken, lang, screen, words, want), (code, r, took) in pool.map(command, SPOKEN):
            result(code == 200 and r["action"] in want.split(), f"app in {lang}, {screen}: {words}", took, f"-> {r}")
    rnd = random.Random(1)
    # On the summary screen a false "again" would start a set by itself.
    noises = {"footsteps": [int(rnd.gauss(0, 6000) * max(0, 1 - (i % 6400) / 900)) for i in range(24000)], "fan": [int(rnd.gauss(0, 700)) for _ in range(24000)],
              "loud noise": [int(max(-32000, min(32000, rnd.gauss(0, 5000)))) for _ in range(24000)]}
    jobs = [(n, s, lang, screen) for n, s in noises.items() for lang, screen in (("hi", "summary"), ("ta", "setup"), ("en", "playing"))]
    with cf.ThreadPoolExecutor(5) as pool:
        for (n, _, lang, screen), (code, r, took) in pool.map(lambda j: (j, ask(srv, f"/hear?lang={j[2]}&state={j[3]}", sound(j[1]))), jobs):
            result(code == 200 and r["action"] == "none", f"{n}, app in {lang}, {screen}", took, f"-> {r}")
    for text, tip in (("Your 27 seconds of balance is great. Keep breathing steadily.", True), ("మీ మోకాళ్లను నిటారుగా ఉంచండి.", True), ("20 correct repetitions, very good! Keep it up.", False), ("आपके 20 जंपिंग जैक्स सही हुए। बहुत बढ़िया, ऐसे ही करते रहें!", False)):
        result(bool(server.advice(text)) == tip, f"{'a made-up tip' if tip else 'plain praise'}: {text}")
    for name, d in (("summary in Hindi", SQUATS), ("summary in English, tree pose", TREE)):
        code, r, took = ask(srv, "/summary", json.dumps(d).encode())
        ok, secs = code == 200 and bool(r.get("wav")), 0
        if ok:
            with wave.open(io.BytesIO(base64.b64decode(r["wav"]))) as w:
                secs = w.getnframes() / w.getframerate()
                ok = (w.getnchannels(), w.getsampwidth(), w.getframerate()) == (1, 2, 24000) and 1 < secs < 25
        result(ok, name, took, f"{secs:.1f} s of speech: {r.get('text') or r}")


if __name__ == "__main__":
    a, b = start(), start("secret")
    try:
        free(a, b)
        if "--free" not in sys.argv: paid(a)
    finally:
        a.shutdown(); b.shutdown()
    print(f"\n{len(failed)} failed" if failed else "\nall passed")
    sys.exit(bool(failed))

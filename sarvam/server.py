"""The live half of the coach: a small helper that runs on your computer and holds the Sarvam key, so the app never has it.
The app works without it; with it you can talk to the coach and get a spoken summary after each set.

  python3 sarvam/server.py            for the app on this computer
  python3 sarvam/server.py --phone    also for a phone on the same Wi-Fi (asks every request for the token in .env)

  GET  /health
  POST /hear?lang=hi&state=menu       a WAV of someone speaking -> what they want: Saaras writes it down, Prism picks the command
  POST /summary                       how the set went (JSON) -> two sentences and their audio: Sarvam 105B writes, Bulbul speaks

Nothing is stored, and no words are logged.
"""
import array, base64, hmac, io, json, os, re, secrets, socket, sys, wave
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, urlsplit
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import api
from languages import LANGS

PORT = 8787
MAX_SOUND, MAX_JSON = 1_000_000, 16_000
SURE = 0.55      # below this, Prism is guessing: do nothing
ENV = os.path.join(api.REPO, ".env")
CUES = os.path.join(api.REPO, "Assets/Resources/Cues")

# ---------------------------------------------------------------- what can be said, and on which screen
EXERCISES = {"squat": "squats", "jack": "jumping jacks", "knees": "high knees, running on the spot", "press": "bottle press, pressing water bottles overhead", "tree": "tree pose, Vrikshasana, balancing on one leg"}
EX = {"ex:" + i: f"They name or ask for this exercise: {n}" for i, n in EXERCISES.items()}
LANG = {"lang:" + i: f"They ask the app to speak {v[1]}" for i, v in LANGS.items()}
START = {"start": "Start, begin, go, I'm ready"}
MENU = {"menu": "Go back, or show all exercises"}
NEXT = {"next": "The next exercise, or a different one without naming it"}
HISTORY = {"history": "Show my past workouts, history or progress"}
AGAIN = {"again": "Do the same exercise again, once more, repeat"}
FINISH = {"finish": "Finish, end or stop the exercise for good: I'm done, that's enough"}
SAY = {
    "menu": {**START, **EX, **HISTORY, **LANG},
    "setup": {**START, **MENU, **NEXT, **EX, **LANG},
    "playing": {"pause": "Pause, wait, hold on, a short break", **FINISH, **NEXT, **MENU},
    "paused": {"resume": "Carry on, continue, resume, start again from here", **FINISH, **NEXT, **MENU, **LANG},
    "summary": {**AGAIN, **NEXT, **MENU, **HISTORY, **EX, **LANG},
    "history": {**MENU, **EX, **LANG},
}
NONE = "Anything else: talking to another person, small talk, a question that isn't a command, background speech, or unclear words"


def understand(wav, lang, state):
    # No keyterms (word hints) here on purpose: with them Saaras hears commands such as "again" in silence and footsteps.
    heard, _ = api.hear(wav, hear_as(lang), tries=2, timeout=8)
    heard = heard.strip()
    if not any(c.isalnum() for c in heard):
        return {"heard": "", "action": "none", "sure": 1.0}
    action, sure = api.decide(f'The screen is: {state}. The microphone heard: "{heard}"',
                              "A hands-free fitness app hears one phrase, in any Indian language or English. Which command is it?",
                              {**SAY[state], "none": NONE}, tries=2, timeout=8)
    return {"heard": heard, "action": action if sure >= SURE else "none", "sure": round(sure, 2)}


def hear_as(lang):
    """Saaras is told the app's language: English words said in Hindi still come through, and short phrases aren't taken for a neighbouring
    language. Only the English app lets it find out, because people there may well answer in their own language."""
    return "unknown" if lang == "en" else LANGS[lang][0]


# ---------------------------------------------------------------- the summary after a set
WRITER = """You are a warm fitness coach in India, speaking {name} to one person who has just finished a set. You get the facts of the set.
Say 2 short sentences, together at most 20 words, to be read aloud:
First "what went well", with its number if it has one. Then "second sentence". Where it says praise only, give no tip and no instruction at all.
Rules: only {name}, in {name} script{latin}. Everyday spoken words. Polite{polite}, and right for a man or a woman. Don't number the sentences. Write numbers as digits, and only numbers from the facts.
Never invent a tip, a mistake or anything else that is not in the facts. No medical advice, no promises about weight or health, no emoji, no lists, no quotation marks."""
POLITE = {"hi": "आप", "mr": "तुम्ही", "bn": "আপনি", "ta": "நீங்கள்", "te": "మీరు", "kn": "ನೀವು"}
FAMILIAR = {"hi": r"(?<!\w)(तुम|तुम्हारा|तुम्हारी|तुम्हारे|तू|तेरा|तेरी)(?!\w)", "mr": r"(?<!\w)(तू|तुझा|तुझी|तुझे|तुझ्या|तुला)(?!\w)", "bn": r"তুমি|তোমা"}
SCRIPT = {"hi": "\u0900-\u097f", "mr": "\u0900-\u097f", "bn": "\u0980-\u09ff", "ta": "\u0b80-\u0bff", "te": "\u0c00-\u0c7f", "kn": "\u0c80-\u0cff", "en": "A-Za-z"}


def lines(lang):
    with open(os.path.join(CUES, lang + ".json"), encoding="utf-8") as f:
        return {l["id"]: l["text"] for l in json.load(f)["lines"]}


class Bad(Exception):
    """The request is wrong; the app's fault, not Sarvam's."""


def number(d, k, top=100_000):
    v = d.get(k, 0)
    if isinstance(v, bool) or not isinstance(v, (int, float)) or not 0 <= v <= top:
        raise Bad(f"{k} must be a number")
    return int(v)


def set_facts(d):
    """Checks the app's numbers and puts them into words for the writer."""
    if not isinstance(d, dict) or d.get("lang") not in LANGS or d.get("exercise") not in EXERCISES or not isinstance(d.get("finished", False), bool):
        raise Bad("lang, exercise or finished is wrong")
    n = {k: number(d, k) for k in ("target", "good", "partial", "bestClean", "held", "seconds", "bestBefore", "streak")}
    en, own = lines("en"), {**lines("en"), **lines(d["lang"])}
    worst, times, found = None, 0, d.get("mistakes") or []
    if not isinstance(found, list) or len(found) > 20:
        raise Bad("mistakes must be a short list")
    for m in found:
        if not isinstance(m, dict) or not isinstance(m.get("cue"), str) or m["cue"] not in en:
            raise Bad("unknown mistake")
        c = number(m, "count", 10_000)
        if c > times:
            worst, times = m["cue"], c
    hold = d["exercise"] == "tree"
    done = n["held"] if hold else n["good"]
    # The one thing to praise is chosen here, not by the writer: given all the numbers, it mixes them up ("6 in a row, your new record").
    what = f"{done} seconds of balance in total" if hold else f"{done} correct repetitions"
    if done and n["bestBefore"] and done > n["bestBefore"]: what += ", your new personal best"
    elif done and d.get("finished"): what += ", you completed the whole set"
    elif not done: what = "you made a start (don't mention a count)"
    facts = {"exercise": f"{en[d['exercise'] + '.name']} (say it as: {own[d['exercise'] + '.name']})", "what went well": what}
    if worst: facts["second sentence"] = {"for next time, in English": en[worst], "wording to use": own[worst]}
    elif n["streak"] > 1: facts["second sentence"] = f"praise only: you have exercised {n['streak']} days in a row"
    else: facts["second sentence"] = "praise only, such as: very good, keep it up"
    return facts, {int(x) for x in re.findall(r"\d+", json.dumps(facts, ensure_ascii=False))}, own, worst, done, hold, d.get("finished", False)


def refused(text, lang, allowed):
    """Why this text can't be said, or None."""
    extra = [x for x in re.findall(r"\d+", text) if int(x) not in allowed]
    if extra:
        return f"the number {extra[0]} is not in the facts"
    if len(text) > 320 or "\n" in text.strip():
        return "it is too long"
    if lang != "en" and re.search("[A-Za-z]", text) or not re.search(f"[{SCRIPT[lang]}]", text):
        return "it is not all in the right script"
    if lang in FAMILIAR and re.search(FAMILIAR[lang], text):
        return "it uses the familiar form of 'you'"


def advice(text):
    """With nothing to correct, a tip can only be made up. Prism spots those. If it can't be asked, the text is not used."""
    try:
        tip = api.yes(f'A fitness coach says after a set: "{text}"', {"tip": "Does the coach tell the person how to move, breathe or hold their body? Plain praise or 'keep it up' is not that."}, tries=1, timeout=4)["tip"]
    except api.SarvamError as e:
        if e.code in (402, 403): raise
        tip = 1
    return "it gives a tip, and there was nothing to correct" if tip > 0.5 else None


def write_summary(lang, facts, allowed, own, worst, done, hold, finished):
    system = WRITER.format(name=LANGS[lang][1], latin="" if lang == "en" else ", also for English words; no English letters",
                           polite=f" (you = {POLITE[lang]}, never the familiar form)" if lang in POLITE else "")
    ask = json.dumps(facts, ensure_ascii=False)
    for _ in range(2):
        try:
            text = " ".join(api.chat(system, ask, 400, think="none", tries=1, timeout=9).split()).strip('"“”')
        except api.SarvamError as e:
            if e.code in (402, 403):
                raise
            break
        why = refused(text, lang, allowed) or (None if worst else advice(text))
        if not why:
            return text
        ask = json.dumps(facts, ensure_ascii=False) + f"\n\nYour last answer was refused because {why}. Write it again."
    # Without the writer: the coach's own ready lines.
    end = "।" if lang in ("hi", "bn") else "."
    said = [own["set.done"] if finished else own["praise.clean"] if done else ""]
    if done: said.append(f"{done} {own['ui.held']}" if hold else own["ui.reps"].replace("{0}", str(done)))
    if worst: said.append(own["ui.worst"].replace("{0}", own[worst]))
    return " ".join(s if s[-1] in ".!।?" else s + end for s in said if s)


def summary(d):
    facts = set_facts(d)
    text = write_summary(d["lang"], *facts)
    code, _, voice = LANGS[d["lang"]]
    try:
        sound = base64.b64encode(api.speak(text, code, voice, 1.0, tries=2, timeout=10)).decode()
    except api.SarvamError:
        sound = ""      # the words are still worth showing
    return {"text": text, "wav": sound}


# ---------------------------------------------------------------- the server
def token():
    """The word a phone has to send. Made once and kept in .env, next to the key."""
    t = os.environ.get("KASRAT_TOKEN", "")
    old = open(ENV, encoding="utf-8").read() if os.path.exists(ENV) else ""
    for line in old.splitlines():
        if not t and line.startswith("KASRAT_TOKEN="):
            t = line.split("=", 1)[1].strip().strip("'\"")
    if not t:
        t = secrets.token_urlsafe(12)
        with os.fdopen(os.open(ENV, os.O_WRONLY | os.O_APPEND | os.O_CREAT, 0o600), "a", encoding="utf-8") as f:
            f.write(("" if not old or old.endswith("\n") else "\n") + f"KASRAT_TOKEN={t}\n")
    return t


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    timeout = 20                # a caller who goes quiet is dropped
    word = None                 # the token, in --phone mode

    def log_message(self, *a):  # paths and times would be harmless, but quiet is simpler
        pass

    def reply(self, code, data):
        body = json.dumps(data, ensure_ascii=False).encode()
        self.send_response(code)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def welcome(self):
        """Only the app: no web page (they send Origin), and without --phone nothing but this computer."""
        host = (self.headers.get("Host") or "").rsplit(":", 1)[0]
        if self.headers.get("Origin") or (self.word is None and host not in ("127.0.0.1", "localhost")):
            self.close_connection = True
            self.reply(403, {"error": "not allowed"})
            return False
        return True

    def do_GET(self):
        if self.welcome():
            ok = urlsplit(self.path).path == "/health"
            self.reply(200 if ok else 404, {"ok": True} if ok else {"error": "not found"})

    def body(self, most):
        try:
            size = int(self.headers.get("Content-Length") or "")
        except ValueError:
            size = -1
        if size <= 0 or size > most:
            self.close_connection = True
            left = min(max(size, 0), 4 * MAX_SOUND)      # let the caller finish sending, or it never sees the answer
            while left > 0 and (got := self.rfile.read(min(left, 65536))):
                left -= len(got)
            self.reply(413 if size > most else 400, {"error": "too big" if size > most else "nothing was sent"})
            return None
        return self.rfile.read(size)

    def do_POST(self):
        if not self.welcome():
            return
        if self.word is not None and not hmac.compare_digest((self.headers.get("X-Kasrat-Token") or "").encode(), self.word.encode()):
            self.close_connection = True
            return self.reply(401, {"error": "wrong token"})
        url = urlsplit(self.path)
        if url.path not in ("/hear", "/summary"):
            self.close_connection = True
            return self.reply(404, {"error": "not found"})
        data = self.body(MAX_SOUND if url.path == "/hear" else MAX_JSON)
        if data is None:
            return
        try:
            if url.path == "/hear":
                q = {k: v[0] for k, v in parse_qs(url.query).items()}
                if q.get("lang") not in LANGS or q.get("state") not in SAY:
                    raise Bad("lang or state is wrong")
                if silent(data):
                    self.reply(200, {"heard": "", "action": "none", "sure": 1.0})
                else:
                    self.reply(200, understand(data, q["lang"], q["state"]))
            else:
                try:
                    d = json.loads(data)
                except ValueError:
                    raise Bad("not JSON") from None
                self.reply(200, summary(d))
        except Bad as e:
            self.reply(400, {"error": str(e)})
        except api.SarvamError as e:
            words = {402: "Sarvam credits have run out", 403: "Sarvam refused the key", 429: "too many requests, try again soon", 0: "no connection to Sarvam"}
            print(f"Sarvam said {e.code}", flush=True)
            self.reply(402 if e.code == 402 else 502, {"error": words.get(e.code, "Sarvam had a problem")})
        except (BrokenPipeError, ConnectionResetError, TimeoutError):
            self.close_connection = True      # the app stopped waiting
        except Exception as e:
            print(f"fault: {type(e).__name__}", flush=True)
            self.reply(502, {"error": "the helper had a problem"})


def silent(data):
    """Refuses anything but the WAV we asked for; true when there is nothing in it to listen to, so it isn't paid for."""
    try:
        with wave.open(io.BytesIO(data)) as w:
            ok = w.getnchannels() == 1 and w.getsampwidth() == 2 and w.getframerate() == 16000 and w.getnframes() >= 1600
            loud = array.array("h", w.readframes(w.getnframes())) if ok else ()
    except (wave.Error, EOFError):
        ok = False
    if not ok:
        raise Bad("the sound must be a WAV, 16 kHz, one channel, 16 bits, at least 0.1 s")
    return max(max(loud), -min(loud)) < 200


def address():
    """This computer's address on the Wi-Fi. Nothing is sent: it only asks which way out would be used."""
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as s:
        try:
            s.connect(("192.0.2.1", 9))
            return s.getsockname()[0]
        except OSError:
            return socket.gethostname()


def main(args):
    port, phone = PORT, "--phone" in args
    if "--port" in args:
        port = int(args[args.index("--port") + 1])
    api.key()           # stops here with a clear message when there is none
    if phone:
        Handler.word = token()
    try:
        srv = ThreadingHTTPServer(("0.0.0.0" if phone else "127.0.0.1", port), Handler)
    except OSError:
        sys.exit(f"Port {port} is in use. Is the helper already running?")
    srv.daemon_threads = True
    print(f"Kasrat's Sarvam helper: http://{address() if phone else '127.0.0.1'}:{port}   (Ctrl+C stops it)", flush=True)
    try:
        srv.serve_forever()
    except KeyboardInterrupt:
        print()


if __name__ == "__main__":
    main(sys.argv[1:])

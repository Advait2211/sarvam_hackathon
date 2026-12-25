"""Makes the coach's words and voice for a language, once, ahead of time. The results are part of the app, so corrections are instant,
work offline, and no key is in the app.

  python3 sarvam/make_voice.py words hi mr     Mayura translates the lines, Sarvam 105B proofreads them -> Resources/Cues/<lang>.json
  python3 sarvam/make_voice.py review hi mr    checks the meaning: 105B puts each line back into English, Prism compares it
  python3 sarvam/make_voice.py speech hi mr    Bulbul says every line and the numbers 1 to 30 -> Resources/Voice/<lang>/*.mp3
  python3 sarvam/make_voice.py check hi mr     Saaras listens to every clip and reports the ones it doesn't understand

Lines that haven't changed are never paid for again (sarvam/made.json remembers them). Edit a line in Resources/Cues/<lang>.json by hand
and run "speech" to have just that one said again. "words" keeps lines that are already there; add --redo to replace them.
Needs ffmpeg.
"""
import concurrent.futures as cf, difflib, hashlib, json, os, re, subprocess, sys, threading, time, unicodedata
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import api
from languages import LANGS

CUES = os.path.join(api.REPO, "Assets/Resources/Cues")
VOICE = os.path.join(api.REPO, "Assets/Resources/Voice")
MADE = os.path.join(api.REPO, "sarvam/made.json")
NUMBERS = range(1, 31)
PACE = 1.1
# Numbers are sent as digits; these came out clipped or unclear that way, so they are written out.
WRITTEN = {"en": {10: "Ten!"}, "mr": {7: "सात", 10: "दहा", 14: "चौदा"}, "bn": {1: "এক", 2: "দুই", 3: "তিন", 15: "পনেরো", 16: "ষোলো", 18: "আঠারো"}}
SURE = 0.5       # below this, Prism doubts that a line still means the same
# What the short English really means, for lines that are easy to get wrong.
MEANS = {
    "squat.how": "squat until the thighs are parallel to the floor, then stand up straight",
    "squat.knees": "the knees are falling inward; press them outward", "squat.chest": "lift the chest, don't bend forward",
    "jack.how": "jump the feet apart while raising both hands over the head, then jump the feet back together", "jack.arms": "raise your hands fully overhead",
    "jack.feet": "land with your feet further apart", "jack.bigger": "make the movement bigger, open both arms and feet more",
    "knees.higher": "raise the knee higher", "tree.how": "yoga tree pose: the sole of the lifted foot rests on the calf (lower leg) or thigh, never on the knee; join the palms",
    "tree.foot": "the foot came down; lift it again", "tree.switch": "you held the balance well; now do the other leg", "set.done": "the set is finished, well done",
    "set.go": "start now", "setup.moved": "you moved during the countdown, so stand still while it counts", "setup.handsout": "move away from the camera so your raised hands are in the picture",
    "frame.noone": "come in front of the camera", "frame.back": "move a little away from the camera", "ui.clean": "{0} correct repetitions in a row",
    "ui.bestclean": "most correct repetitions in a row", "ui.good": "repetitions done correctly", "ui.short": "incomplete repetitions", "ui.held": "seconds the balance was held",
    "ui.best": "personal best: {0}", "ui.steps": "{0} knee raises", "ui.stopped": "the exercise was stopped early", "ui.worst": "the thing to improve: {0}",
    "ui.crosshint": "cross both arms over the chest to pause", "cam.seen": "you are visible in the camera",
}
ABOUT = {"squat": "said during squats", "jack": "said during jumping jacks", "knees": "said during high knees (running on the spot)",
         "press": "said during an overhead press with two water bottles", "tree": "said during tree pose, a yoga balance on one leg",
         "praise": "praise", "set": "start or end of a set", "setup": "said before the set, getting the person ready",
         "frame": "said before the set, to get the person's whole body into the camera picture", "ui": "a short button or label on the screen",
         "cam": "a camera message on the screen"}
RULES = """You write the lines of a fitness coach app in {name}. You get each English line, where it is used, and sometimes a machine draft.
Give the best {name} line for each id:
- What a friendly gym trainer in India would really say: short, everyday spoken {name}, a polite instruction to one person.
- {name} script only. No English letters. An English word everyone uses in {name} is fine when written in {name} script.
- Keep the exact meaning, direction (left/right, up/down) and body part. Fix the draft where it is wrong, stiff or unclear.
- The person may be a man or a woman: use wording that fits both.
- Keep {{0}} exactly as it is wherever the English has it. Buttons and labels stay as short as the English."""
SCHEMA = {"type": "object", "additionalProperties": False, "required": ["lines"], "properties": {"lines": {"type": "array", "items": {
    "type": "object", "additionalProperties": False, "required": ["id", "text"], "properties": {"id": {"type": "string"}, "text": {"type": "string"}}}}}}


class Pacer:
    """Keeps under Sarvam's requests-per-minute limit."""
    def __init__(self, per_minute):
        self.gap, self.next, self.lock = 60 / per_minute, 0, threading.Lock()

    def wait(self):
        with self.lock:
            at = max(time.time(), self.next)
            self.next = at + self.gap
        time.sleep(max(0, at - time.time()))


speak_pace, hear_pace, translate_pace = Pacer(130), Pacer(130), Pacer(50)


def read(lang):
    p = os.path.join(CUES, lang + ".json")
    return {l["id"]: l["text"] for l in json.load(open(p, encoding="utf-8"))["lines"]} if os.path.exists(p) else {}


def spoken(i):
    return not i.startswith(("ui.", "cam."))


SCRIPTS = {"hi": 0x900, "mr": 0x900, "bn": 0x980, "pa": 0xA00, "gu": 0xA80, "od": 0xB00, "ta": 0xB80, "te": 0xC00, "kn": 0xC80, "ml": 0xD00}


def wrong(english, text, lang=None):
    if not text.strip():
        return "empty"
    if re.search("[A-Za-z]", text):
        return "English letters"
    if english.count("{0}") != text.count("{0}"):
        return "{0} missing"
    start = SCRIPTS.get(lang, 0)
    if start and any(0x900 <= ord(c) < 0xE00 and not start <= ord(c) < start + 0x80 and c not in "।॥" for c in text):
        return "letters of another script"
    if len(text) > 2.6 * len(english) + 24:
        return "too long"


def drafts(lines, code):
    """Mayura takes 1,000 letters at a time, so lines go together; if they come back joined up, one at a time."""
    out, batch = {}, []
    def send():
        if not batch:
            return
        translate_pace.wait()
        back = [x.strip() for x in api.translate("\n".join(t for _, t in batch), code).split("\n") if x.strip()]
        if len(back) != len(batch):
            back = []
            for _, t in batch:
                translate_pace.wait(); back.append(api.translate(t, code).strip())
        out.update({i: b for (i, _), b in zip(batch, back)})
        batch.clear()
    for i, t in lines.items():
        if sum(len(x) + 1 for _, x in batch) + len(t) > 700:
            send()
        batch.append((i, t))
    send()
    return out


def ask_words(name, part, todo, draft, why):
    """Sarvam 105B writes one handful of lines. Thinking helps; when it thinks for too long, it answers straight away instead."""
    ask = [{"id": i, "english": todo[i], "where": ABOUT[i.split(".")[0]] + (", the exercise's name" if i.endswith(".name") else ""),
            **({"meaning": MEANS[i]} if i in MEANS else {}), **({"draft": draft[i]} if i in draft else {}),
            **({"your last answer was refused": why[i]} if i in why else {})} for i in part]
    for think in ("low", "none"):
        try:
            lines = api.chat(RULES.format(name=name), json.dumps(ask, ensure_ascii=False), 4000, SCHEMA, think=think, timeout=90)["lines"]
            return {l["id"]: l["text"].strip() for l in lines}
        except (api.SarvamError, ValueError) as e:
            if getattr(e, "code", 200) != 200:
                raise
    return {}


def meanings(name, english, lines):
    """The check: 105B puts the lines back into English without seeing the original, then Prism judges whether each still says the same.
    Returns {id: (what it says now, how likely it is right)}."""
    ask = json.dumps([{"id": i, "text": t} for i, t in lines.items()], ensure_ascii=False)
    back = api.chat(f"Translate each {name} line to English word for word. Translate mistakes as they are; never repair or guess the meaning.", ask, 4000, SCHEMA, timeout=90)["lines"]
    back = {l["id"]: l["text"] for l in back if l["id"] in lines}
    sure = api.yes("Checking the translated lines of a fitness coach app. A wrong body part, direction or action could hurt someone.",
                   {i: f'The coach should say: "{english[i]}"' + (f" ({MEANS[i]})" if i in MEANS else "") + f'. The translation says: "{b}". Does it give the same instruction or information?' for i, b in back.items()})
    return {i: (back[i], sure[i]) for i in back}


def parts(ids, n=12):
    ids = list(ids)
    return [ids[k:k + n] for k in range(0, len(ids), n)]


def words(lang, redo):
    code, name, _ = LANGS[lang]
    english, have = read("en"), {} if redo else read(lang)
    todo = {i: t for i, t in english.items() if i not in have}
    if not todo:
        return print(f"{lang}: every line is there")
    draft = drafts({i: t for i, t in todo.items() if spoken(i)}, code)
    done, why, doubt, ids = dict(have), {}, {}, list(todo)
    with cf.ThreadPoolExecutor(4) as pool:
        for attempt in range(3):
            def handful(part):
                got, ok = ask_words(name, part, todo, draft, why), {}
                for i in part:
                    w = wrong(todo[i], got.get(i, ""), lang)
                    if w: why[i] = w
                    else: ok[i] = got[i]
                return ok, meanings(name, english, ok) if ok else {}
            for ok, says in pool.map(handful, parts(ids)):
                done.update(ok)
                for i in ok:
                    back, sure = says.get(i, ("", 1))
                    doubt.pop(i, None)
                    if sure < SURE: doubt[i] = (back, sure); why[i] = f"it means '{back}'"
            ids = [i for i in todo if i not in done or i in doubt]
            if not ids:
                break
    save(lang, english, done)
    print(f"{lang}: {len(done)} of {len(english)} lines" + "".join(f"\n  look at {i}: {done[i]} = {b} ({s:.2f})" for i, (b, s) in doubt.items()))


def save(lang, english, done):
    with open(os.path.join(CUES, lang + ".json"), "w", encoding="utf-8") as f:
        f.write('{"lang":"%s","lines":[\n' % lang + ",\n".join(json.dumps({"id": i, "text": done[i]}, ensure_ascii=False) for i in english if i in done) + "\n]}\n")


def review(lang):
    """Checks the meaning of every line there is, also the ones changed by hand."""
    english, have = read("en"), read(lang)
    with cf.ThreadPoolExecutor(4) as pool:
        says = {}
        for m in pool.map(lambda p: meanings(LANGS[lang][1], english, {i: have[i] for i in p}), parts(have)):
            says.update(m)
    low = {i: v for i, v in says.items() if v[1] < SURE}
    print(f"{lang}: {len(says) - len(low)} of {len(have)} lines mean the right thing" + "".join(f"\n  look at {i}: {have[i]} = {b} ({s:.2f})" for i, (b, s) in low.items()))


def clips(lang):
    """What has to be said: file name -> words."""
    out = {i.replace(".", "_"): t for i, t in read(lang).items() if spoken(i) and not i.endswith(".name")}
    out.update({f"n{n}": WRITTEN.get(lang, {}).get(n, str(n)) for n in NUMBERS})
    return out


def trim(wav, out):
    """Cuts the silence at both ends (a correction has to start at once), evens the loudness, saves a small mp3."""
    cut = "silenceremove=start_periods=1:start_threshold=-42dB:start_silence=0.02"
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", "pipe:0", "-af", f"{cut},areverse,{cut},areverse,loudnorm=I=-16:TP=-1.5", "-ar", "24000", "-ac", "1", "-b:a", "56k", out], input=wav, check=True)


def speech(langs, force=()):
    made = json.load(open(MADE)) if os.path.exists(MADE) else {}
    lock, letters = threading.Lock(), [0]

    def one(job):
        lang, name, text = job
        code, _, who = LANGS[lang]
        tag, out = hashlib.sha1(f"{api.SPEECH}|{who}|{PACE}|{text}".encode()).hexdigest()[:12], os.path.join(VOICE, lang, name + ".mp3")
        if made.get(f"{lang}/{name}") == tag and os.path.exists(out) and f"{lang}/{name}" not in force:
            return 0
        speak_pace.wait()
        trim(api.speak(text, code, who, PACE), out)
        with lock:
            made[f"{lang}/{name}"] = tag; letters[0] += len(text)
        return 1

    jobs = []
    for lang in langs:
        os.makedirs(os.path.join(VOICE, lang), exist_ok=True)
        want = clips(lang)
        jobs += [(lang, n, t) for n, t in want.items()]
        for f in os.listdir(os.path.join(VOICE, lang)):      # clips of lines that no longer exist
            if f.endswith(".mp3") and f[:-4] not in want:
                os.remove(os.path.join(VOICE, lang, f)); made.pop(f"{lang}/{f[:-4]}", None)
    try:
        with cf.ThreadPoolExecutor(6) as pool:
            n = sum(pool.map(one, jobs))
        print(f"speech: {n} new clips of {len(jobs)}, {letters[0]} letters, about ₹{letters[0] * 0.002:.1f}")
    finally:
        json.dump(dict(sorted(made.items())), open(MADE, "w"), indent=0)


def plain(s):
    return "".join(c for c in s.lower() if unicodedata.category(c)[0] in "LMN")


def check(langs):
    """Sounds like the text? Not proof of a good voice, but it finds broken clips."""
    def one(job):
        lang, name, text = job
        hear_pace.wait()
        wav = subprocess.run(["ffmpeg", "-v", "error", "-i", os.path.join(VOICE, lang, name + ".mp3"), "-ar", "16000", "-ac", "1", "-af", "apad=pad_dur=0.3,adelay=200", "-f", "wav", "pipe:1"], capture_output=True, check=True).stdout
        got, _ = api.hear(wav, LANGS[lang][0])
        return lang, name, text, got, difflib.SequenceMatcher(None, plain(text), plain(got)).ratio()
    jobs = [(l, n, t) for l in langs for n, t in clips(l).items()]
    with cf.ThreadPoolExecutor(6) as pool:
        res = list(pool.map(one, jobs))
    bad = [r for r in res if r[4] < 0.7]
    for lang in langs:
        s = [r[4] for r in res if r[0] == lang]
        print(f"{lang}: {sum(x >= 0.7 for x in s)} of {len(s)} clips understood")
    for r in bad:
        print(f"  {r[0]}/{r[1]}: said \"{r[2]}\", heard \"{r[3]}\"")
    return [f"{r[0]}/{r[1]}" for r in bad]


if __name__ == "__main__":
    what, langs = sys.argv[1] if len(sys.argv) > 1 else "", [a for a in sys.argv[2:] if not a.startswith("--")]
    if what not in ("words", "review", "speech", "check") or not langs or any(l not in LANGS for l in langs):
        sys.exit(__doc__ + "\nLanguages: " + " ".join(LANGS))
    if what == "words":
        with cf.ThreadPoolExecutor(4) as pool:
            list(pool.map(lambda l: words(l, "--redo" in sys.argv), [l for l in langs if l != "en"]))
    elif what == "review":
        with cf.ThreadPoolExecutor(3) as pool:
            list(pool.map(review, [l for l in langs if l != "en"]))
    elif what == "speech":
        speech(langs)
    else:
        bad = check(langs)
        if bad and "--fix" in sys.argv:
            speech(langs, force=bad)

"""Quick checks that need no Unity, and a short reading of Unity's test results.
  checks.py                        every coach line the code uses exists in every language file; only SarvamLink uses the network; every
                                   language is complete and has its voice; scripts parse
  checks.py --results XML LOG      pass/fail summary of a Unity test run
"""
import glob, json, os, re, subprocess, sys
import xml.etree.ElementTree as ET

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
os.chdir(REPO)
NET = re.compile(r"\b(UnityWebRequest|HttpClient|WebClient|System\.Net|TcpClient|UdpClient|WebSocket|OpenURL)\b")
ID = re.compile(r'"((?:squat|jack|knees|press|tree|praise|set|setup|frame|ui|cam)\.[a-z0-9]+)"')


def used_cues():
    """Ids written out in the code, plus the ones exercises build as Id + ".word"."""
    ids = set()
    for p in glob.glob("Assets/Scripts/**/*.cs", recursive=True):
        text = open(p, encoding="utf-8").read()
        ids |= set(ID.findall(text))
        if "/Exercises/" in p:
            ex = re.search(r'Id => "(\w+)"', text).group(1)
            words = re.findall(r'(?:Rule|Short)\("(\w+)"', text) + re.findall(r'Id \+ "\.(\w+)"', text)
            ids |= {f"{ex}.{w}" for w in words + ["name", "how"]}
    return ids


def languages():
    """The app's list, the server's list, the word files and the voices have to agree."""
    fails = []
    code = open("Assets/Scripts/Shell/Languages.cs", encoding="utf-8").read()
    app = dict(re.findall(r'new Language\("(\w+)", "[^"]+", (?:"([\w-]+)"|null)\)', code))
    server = set(re.findall(r'^    "(\w+)": \(', open("sarvam/languages.py", encoding="utf-8").read(), re.M))
    if set(app) != server:
        fails.append(f"languages differ: app {sorted(app)}, sarvam {sorted(server)}")
    for lang, font in app.items():
        if font and not os.path.exists(f"Assets/Resources/UI/Fonts/{font}.ttf"):
            fails.append(f"{lang}: no font {font}")
        path = f"Assets/Resources/Cues/{lang}.json"
        if not os.path.exists(path):
            fails.append(f"{lang}: no words"); continue
        ids = [l["id"] for l in json.load(open(path, encoding="utf-8"))["lines"]]
        want = [i.replace(".", "_") for i in ids if not i.startswith(("ui.", "cam.")) and not i.endswith(".name")] + [f"n{n}" for n in range(1, 31)]
        gone = [w for w in want if not os.path.exists(f"Assets/Resources/Voice/{lang}/{w}.mp3")]
        if gone:
            fails.append(f"{lang}: {len(gone)} lines have no voice, e.g. {gone[0]} (python3 sarvam/make_voice.py speech {lang})")
    return fails


def fast():
    fails = []
    used = used_cues()
    for p in sorted(glob.glob("Assets/Resources/Cues/*.json")):
        lines = [l["id"] for l in json.load(open(p, encoding="utf-8"))["lines"]]
        fails += [f"{p}: no line for {i}" for i in sorted(used - set(lines))]
        fails += [f"{p}: {i} is there twice" for i in sorted({i for i in lines if lines.count(i) > 1})]
        if p.endswith("/en.json"):
            fails += [f"{p}: {i} is never used" for i in sorted(set(lines) - used)]
    for p in glob.glob("Assets/Scripts/**/*.cs", recursive=True):
        if p.endswith("/SarvamLink.cs"):
            continue
        for n, l in enumerate(open(p, encoding="utf-8"), 1):
            if NET.search(l) and not l.lstrip().startswith("//"):
                fails.append(f"network code at {p}:{n} (only Shell/SarvamLink.cs may use the network, so it is easy to see what leaves the device)")
    fails += languages()
    for p in glob.glob("scripts/*.sh"):
        r = subprocess.run(["zsh", "-n", p], capture_output=True, text=True)
        if r.returncode:
            fails.append(r.stderr.strip())
    print(f"quick checks: {'FAIL' if fails else 'ok'} ({len(used)} coach lines)")
    return fails


def results(xml, log):
    if not os.path.exists(xml):
        text = open(log, errors="replace").read() if os.path.exists(log) else ""
        errors = sorted(set(re.findall(r"^.*error CS\d+.*$", text, re.M)))
        return errors[:20] or [f"Unity wrote no results; see {log}"]
    root = ET.parse(xml).getroot()
    print(f"unit tests: {root.get('passed')} of {root.get('total')} passed")
    fails = []
    for c in root.iter("test-case"):
        if c.get("result") != "Passed":
            m = c.find(".//message")
            fails.append(f"{c.get('fullname')}: {' '.join((m.text or '').split())[:200] if m is not None else c.get('result')}")
    if not int(root.get("total", 0)):
        fails.append("no tests ran")
    return fails


fails = results(*sys.argv[2:4]) if sys.argv[1:2] == ["--results"] else fast()
for f in fails[:25]:
    print("  " + f)
sys.exit(1 if fails else 0)

# Kasrat

**A fitness coach that watches you exercise, counts only the reps you do properly, and tells you what to fix, out loud, in your language.**
*Kasrat* (कसरत) means exercise in Hindi and Marathi. Built for the Sarvam hackathon.

- Speaks **English, हिन्दी, मराठी, தமிழ், తెలుగు, ಕನ್ನಡ and বাংলা**.
- No wearables and no equipment: a laptop or phone camera, and two water bottles for one of the exercises.
- Hands-free: raise both hands to start, cross your arms to pause, or say so.
- Body tracking runs on the device. Video is never saved and never leaves it.

> **Status (December 2026).** Tracking, counting, form correction, the voices and the Sarvam helper are written. The counting passes its
> automatic tests with a simulated person, and the helper is tested against Sarvam's live services. The app itself has not yet been
> built in Unity with these changes, or tuned with real people on a real camera.

## What Sarvam does here

| Sarvam product | Its job in Kasrat | Where |
|---|---|---|
| **Mayura** | first translation of the coach's lines, in everyday style | `sarvam/make_voice.py` |
| **Sarvam 105B** (on **Token Factory**) | proofreads those lines, and after each set says how it went in two sentences | `make_voice.py`, `server.py` |
| **Bulbul v4** | the coach's voice: 71 clips in each of 7 languages, and the spoken summary | `make_voice.py`, `server.py` |
| **Saaras v4** | understands what you say from across the room; also listens back to the clips to find bad ones | `server.py`, `make_voice.py` |
| **Sarvam Prism** | decides which command you meant; also judges whether a translated line still means the same | `server.py`, `make_voice.py` |

**Why corrections are instant.** "Push your knees out" is only useful while you are still in the squat. So every fixed line is spoken once,
ahead of time, and shipped with the app: no waiting, no internet, no key in the app. Only the open-ended parts (your spoken commands and
the summary) go to Sarvam live.

**Why the translations are checked.** One early draft of tree pose told people to put their heel below their *ear*. So 105B puts every line
back into English without seeing the original, and Prism compares the two. Lines that fail are written again. Fluent speakers should
still read them: they are plain text in `Assets/Resources/Cues`.

## The exercises

| Exercise | A rep counts when | What it corrects |
|---|---|---|
| Squats | your hips sink far enough, and you stand back up | not low enough, knees falling in, chest dropping |
| Jumping jacks | hands go above your head *and* feet jump apart | arms too low, feet too narrow |
| High knees | each knee reaches hip height, left and right in turn | knee too low, same leg twice |
| Bottle press | both arms go straight overhead, then back to the shoulders | bent arms, one hand ahead, not lowering fully |
| Tree pose (Vrikshasana) | the clock runs while your foot is up, 15 seconds each leg | foot down, hips tilted, wrong leg |

The limb being corrected turns red on your picture. Bottle press only needs your upper body, so it can be done on a chair.

## How it works

```
camera ─► 33 body points ─► steady body ─► exercise rules ─► coach events ─► screen, saved history
          (BlazePose, GPU)   (smoothing,    (Scripts/Coach)    "squat.knees"  └► Bulbul's voice (on the device)
                              body units)
microphone ─► helper on your computer ─► Saaras (words) ─► Prism (which command?) ─► app
end of set ─► helper on your computer ─► Sarvam 105B (what to say) ─► Bulbul (says it) ─► app
```

- **Fits any body and distance.** During the 3-2-1 it measures you standing still. Every limit is a share of your own legs, arms or
  torso, not a number of pixels, and it follows you if you step closer or farther away.
- **Never guesses a rep.** If the camera loses you halfway through, that rep is dropped. One glitchy frame can't count.
- **Doesn't nag.** One correction at a time, the same one at most every 4 seconds, and risky mistakes (knees) go first.

## Run it

You need Unity **6000.6.7f1** and a Mac. The scripts look for Unity in Unity Hub's usual folder.

```sh
scripts/fetch-models.sh      # once: downloads the body-tracking models (33 MB)
scripts/test.sh              # quick checks and unit tests (--fast skips Unity)
scripts/build.sh mac         # builds and installs /Applications/Kasrat.app
scripts/build.sh android     # Kasrat.apk
APPLE_TEAM_ID=... scripts/build.sh ios
```

**For spoken commands and the spoken summary**, put your Sarvam key in a file called `.env` in this folder (git ignores it) and keep the
helper running. Everything else works without it.

```sh
echo "SARVAM_API_KEY=your-key" > .env
python3 sarvam/server.py             # for the Mac app
python3 sarvam/server.py --phone     # for a phone on the same Wi-Fi; build the phone app on this computer
```

Then switch on *Voice commands* in the menu and say things like "start", "रुको", "पुन्हा" or "next exercise".

Stand where your whole body fits: about 3 m away, or 1.5 m for the bottle press.

| Key | Does |
|---|---|
| 1 to 5 | pick an exercise |
| Space | start, pause, carry on |
| Esc | back |
| C | next camera |
| H | past workouts |
| L | next language |
| V | voice commands on or off |

Without a camera: `Kasrat --demo squat` lets a simulated person do a set, `--tour FOLDER` saves a picture of every screen, and
`--video FILE` uses a film of someone exercising.

## Adding a language

Bulbul speaks four more: Gujarati, Malayalam, Odia and Punjabi. Add one line to `sarvam/languages.py` and one to
`Assets/Scripts/Shell/Languages.cs`, then:

```sh
python3 sarvam/make_voice.py words gu      # Mayura, 105B and Prism write and check the lines
python3 sarvam/make_voice.py speech gu     # Bulbul says them (needs ffmpeg)
python3 sarvam/make_voice.py check gu      # Saaras listens back
```

Lines that haven't changed are never paid for again.

## Privacy

- The camera picture never leaves the device, and only `Assets/Scripts/Shell/SarvamLink.cs` may use the network (the quick checks enforce it).
- Voice commands are off until you switch them on. Then short clips of speech go to Sarvam to be understood. They are not saved here.
- The summary sends the set's numbers (reps, time, mistakes), not who you are.

## Next

Points, levels and badges worked out from the saved history, and more exercises.

## Where things are

| Folder | What's in it |
|---|---|
| `Assets/Scripts/Coach` | rep counter, form rules, the set, saved history; `Exercises/` has one file per exercise |
| `Assets/Scripts/Tracking` | camera and the pose model |
| `Assets/Scripts/Body` | smoothing, body measurements, the "step back" checks, the simulated person |
| `Assets/Scripts/Shell` | the app, its screens, the voice and the microphone |
| `Assets/Resources/Cues`, `Voice` | the coach's words and voice, one per language |
| `sarvam` | everything that talks to Sarvam |
| `Assets/Tests` | tests; `Coach/` does every exercise right and wrong, at 15 and 30 frames a second, on wide and tall pictures |

**Adding an exercise:** write a class in `Coach/Exercises`, list it in `ExerciseList`, add its lines to `en.json`, then run
`make_voice.py` for the other languages. The menu, counting, history and demo figure pick it up from there.

## Credits

- `Tracking`, `Body` and the start flow come from Kinetik, my earlier camera games console.
- Pose model: MediaPipe BlazePose by Google (Apache-2.0), in Unity's converted version.
- Fonts: Fredoka, Outfit and Baloo 2 (SIL Open Font License, texts in `Assets/Resources/UI/Fonts`).

Kasrat gives general exercise tips, not medical advice. Stop if something hurts.

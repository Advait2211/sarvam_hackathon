# Kasrat

**A fitness coach that watches you exercise, counts only the reps you do properly, and tells you what to fix.**
*Kasrat* (कसरत) means exercise in Hindi and Marathi. Built for the Sarvam hackathon.

- No wearables and no equipment: a laptop or phone camera, and two water bottles for one of the exercises.
- Body tracking runs on the device. Video is never saved and never leaves it.
- Hands-free: raise both hands to start, cross your arms to pause.

> **Status (December 2026): the tracking base.** Counting, form correction, screens and saved history are written.
> The counting passes its automatic tests with a simulated person. It has not yet been tuned with real people on a real camera,
> and the phone builds are untested. The Sarvam voice is the next step (see [below](#next-the-sarvam-voice)).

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
camera ─► 33 body points ─► steady body ─► exercise rules ─► coach events
          (BlazePose, GPU)   (smoothing,    (Scripts/Coach)    "squat.lower", rep 7
                              body units)                        │
                                      ┌──────────────────────────┼──────────────┐
                                      ▼                          ▼              ▼
                                 on the screen             saved history   Sarvam voice (next)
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

Stand where your whole body fits: about 3 m away, or 1.5 m for the bottle press.

| Key | Does |
|---|---|
| 1 to 5 | pick an exercise |
| Space | start, pause, carry on |
| Esc | back |
| C | next camera |
| H | past workouts |

Without a camera: `Kasrat --demo squat` lets a simulated person do a set, `--tour FOLDER` saves a picture of every screen, and
`--video FILE` uses a film of someone exercising.

## Next: the Sarvam voice

The coach never holds sentences in code. It sends ids such as `squat.knees`, and
[`Resources/Cues/en.json`](Assets/Resources/Cues/en.json) holds the words. That is the place Sarvam plugs in:

1. **Languages:** one file per language (`hi.json`, `mr.json`, `ta.json`, ...). No code changes.
2. **Live corrections:** speech for the fixed lines is made ahead of time with Sarvam text-to-speech and shipped with the app, so
   "push your knees out" arrives while you are still in the squat, works offline, and no API key is in the app.
3. **Talking back:** Sarvam speech-to-text for "start", "stop" or "next exercise", and a spoken summary after each set.

A voice is one class that implements `ICoachVoice` (`Say`, `Count`, `Stop`), added to `App.voices`.

After that: points, levels and streaks, worked out from the saved history.

## Where things are

| Folder | What's in it |
|---|---|
| `Assets/Scripts/Coach` | rep counter, form rules, the set, saved history; `Exercises/` has one file per exercise |
| `Assets/Scripts/Tracking` | camera and the pose model |
| `Assets/Scripts/Body` | smoothing, body measurements, the "step back" checks, the simulated person |
| `Assets/Scripts/Shell` | the app and its screens |
| `Assets/Tests` | tests; `Coach/` does every exercise right and wrong, at 15 and 30 frames a second, on wide and tall pictures |

**Adding an exercise:** write a class in `Coach/Exercises`, list it in `ExerciseList`, and add its lines to `en.json`. The menu,
counting, history and demo figure pick it up from there.

## Credits

- `Tracking`, `Body` and the start flow come from Kinetik, my earlier camera games console.
- Pose model: MediaPipe BlazePose by Google (Apache-2.0), in Unity's converted version.
- Fonts: Fredoka and Outfit (SIL Open Font License, texts in `Assets/Resources/UI/Fonts`).

Kasrat gives general exercise tips, not medical advice. Stop if something hurts.

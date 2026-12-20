# openWakeWord maker

Type a phrase, get a ready-to-use [openWakeWord](https://github.com/dscripka/openWakeWord) wake word model (`.tflite`). No coding.

## Before you start
Fork this repo (**Fork** button, top right). In your fork open **Actions** and press the green button to turn them on (first time only).

## Step 1: Listen first (≈ 5 min)
Made-up voices learn your phrase, and they may say it differently from you. Check that first; a wrong one wastes hours.

1. **Actions** › **Make a wake word** › **Run workflow**.
2. Type your phrase (e.g. `Hey Destroyer`), pick size **listen**, press **Run workflow**.
3. When it's done, open **Releases** › **Listen #…** and download `<phrase>-voice-samples.zip`. Play the clips.
4. Sounds wrong? Run it again with the phrase spelled the way it sounds (e.g. `Hey Gladdos` instead of `Hey GLaDOS`). Repeat until it sounds right.

To try several spellings at once, put commas between them: `Hey Gladdos, Hey Glad oss`. The samples take turns (the release notes say which is which).

## Step 2: Make the wake word
1. **Run workflow** again with **exactly the spelling that sounded right**. If two or more sounded right, give them all (commas between): the model learns every one, so it copes better with how you really say it.
2. Optional, **Don't wake up for**: words that sound close but shouldn't wake it (e.g. `Gladys, hey glad`). Leave it empty if you're not sure.
3. Pick a size: **normal** (≈ 1.5 hours) is fine, **best** (≈ 3 hours, a bigger model) wakes up more reliably, **quick** (≈ 20 min) is only for trying.
4. When it's done, open **Releases** › **Wake word #…** and download `<phrase>.tflite` (e.g. `hey_destroyer.tflite`). The notes show how well it did.

## Tips
- 2–4 syllables work best ("Hey Destroyer" beats "Destroyer").
- Release names show only a number, not your phrase (the file names and notes still do).

## For app makers
Use the `.tflite` in place of openWakeWord's `hey_jarvis_v0.1.tflite`, with its v0.5.1 `melspectrogram.tflite` and `embedding_model.tflite`: input `[1, 16, 96]`, output `[1, 1]`, score 0.5 or more = wake word.

## License
- This repo's code: Apache 2.0. It runs openWakeWord's training code (Apache 2.0, © David Scripka), downloaded at run time.
- Training uses openWakeWord's pre-computed training features (CC BY-NC-SA 4.0, non-commercial), plus AudioSet sounds, MIT room echoes and Piper voices. Keep the models you make free and non-commercial.

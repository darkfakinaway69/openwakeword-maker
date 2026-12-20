# openWakeWord maker

Type a phrase, get a ready-to-use [openWakeWord](https://github.com/dscripka/openWakeWord) wake word model (`.tflite`). No coding.

## How
1. Fork this repo, open **Actions** (first time: press the green button to turn them on) › **Make a wake word** › **Run workflow**.
2. Type your phrase (e.g. `Hey Destroyer`), pick a size (normal is fine), press **Run workflow**.
3. Wait (quick ≈ 20 min, normal ≈ 1.5 hours, best ≈ 3 hours on GitHub's free machine).
4. Download `<phrase>.tflite` from **Releases** (e.g. `hey_destroyer.tflite`). The `<phrase>-voice-samples.zip` there lets you hear how it was said.

Use it in place of openWakeWord's `hey_jarvis_v0.1.tflite`, with its v0.5.1 `melspectrogram.tflite` and `embedding_model.tflite`: input `[1, 16, 96]`, output `[1, 1]`, score 0.5 or more = wake word.

Check the pronunciation first: pick size **listen** (≈ 5 min, nothing trained) and play `<phrase>-voice-samples.zip` from **Releases**. If it sounds wrong, type it the way it sounds (e.g. `Hey Gladdos`) and listen again; then run that spelling with normal or best.

Tips: 2–4 syllables work best ("Hey Destroyer" beats "Destroyer"). The release notes show how well it did.

## License
- This repo's code: Apache 2.0. It runs openWakeWord's training code (Apache 2.0, © David Scripka), downloaded at run time.
- Training uses openWakeWord's pre-computed training features (CC BY-NC-SA 4.0, non-commercial), plus AudioSet sounds, MIT room echoes and Piper voices. Keep the models you make free and non-commercial.

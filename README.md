# openWakeWord maker

Type a phrase, get a ready-to-use [openWakeWord](https://github.com/dscripka/openWakeWord) wake word model (`.tflite`). Runs entirely on GitHub Actions—no coding or local setup needed.

[![ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/darkfakinaway69)

## Before you start
Fork this repo (**Fork** button, top right). In your fork open **Actions** and press the green button to turn them on (first time only).

## Step 1: Listen first (≈ 10 min)
Made-up voices learn your phrase, and they may say it differently from you. Check that first; a wrong one wastes hours.

1. **Actions** › **Make a wake word** › **Run workflow**.
2. Type your phrase (e.g. `Hey Destroyer`), pick size **listen**, press **Run workflow**.
3. When it's done, open **Releases** › **Listen #…** and download `<phrase>-voice-samples.zip`. Play the clips.
4. Sounds wrong? Run it again with the phrase spelled the way it sounds (e.g. `Hey Gladdos` instead of `Hey GLaDOS`). Repeat until it sounds right.

To try several spellings at once, put commas between them: `Hey Gladdos, Hey Glad oss`. The samples take turns (the release notes say which is which).

### What could wake it up by mistake
The same **Listen #…** release notes list everyday words and phrases that sound close enough to wake it up, with a line to copy into **Don't wake up for** in Step 2. The zip has some of them to listen to, in `might-wake-it-up`.

- **No model yet:** the list is a prediction from how the phrase sounds.
- **Already made this wake word?** Run **listen** again with the same (first) spelling. It tests the sound-alikes on your newest model and shows how many of 6 voices woke it up. Something in your house keeps waking it? Type it in **Don't wake up for** and listen tests that too.

Then make the wake word again with those phrases filled in. Leave out anything you'd say yourself to wake it up.

## Step 2: Make the wake word
1. **Run workflow** again with **exactly the spelling that sounded right**. If two or more sounded right, give them all (commas between): the model learns every one, so it copes better with how you really say it.
2. Optional, **Don't wake up for**: words that sound close but shouldn't wake it (e.g. `Gladys, hey glad`). Copy the line from your Listen release, or leave it empty if you're not sure.
3. Pick a size: **normal** (≈ 1.5 hours) is fine, **best** (≈ 3 hours, a bigger model) wakes up more reliably, **quick** (≈ 20 min) is only for trying.
4. When it's done, open **Releases** › **Wake word #…** and download `<phrase>.tflite` (e.g. `hey_destroyer.tflite`). The notes show how well it did.

## Optional: train on your own voice
Your recordings make the model extra good at hearing **you**. Because your repo is public, upload them in a **password-protected** file:

1. **Record** yourself saying the wake word **30–50 times** (any phone voice recorder). Vary it: normal, fast, tired, louder, quieter, in the car with the fan on. One file per saying, or one long recording with a short pause between each.
2. On your PC, put the recordings in a folder **named like the wake word**, e.g. `Hey Gladdos`.
3. **Lock it** with the free [7-Zip](https://www.7-zip.org/): right-click the folder › **7-Zip › Add to archive…** › Archive format **7z** › type a **password** in both boxes › tick **Encrypt file names** › **OK**. You get `Hey Gladdos.7z`.
4. **Upload it**: on your repo's GitHub page › **Add file › Upload files** › drop `Hey Gladdos.7z` in › **Commit changes**.
5. **Tell GitHub the password** (once): your repo › **Settings › Secrets and variables › Actions › New repository secret** › Name `VOICE_PASSWORD`, Secret = your password › **Add secret**.
6. Run **Step 2** as usual with that wake word.

Notes:
- Several wake words: one `.7z` per wake word, all with the **same password**. Each run only uses the one whose name matches its phrase.
- About 1 in 5 recordings is kept aside to test it: the release notes then say "heard you in X of Y".
- More recordings later? Make the `.7z` again and upload it with the same name (it replaces the old one).
- A `.zip` with a password works too. Without a password the run warns you: anyone could download your voice.
- Comfortable with Git? `tools\lock-my-voice.ps1` does steps 3 and 5 for you and makes `my-voice.locked` (commit and push it).

---

## Tips
- 2–4 syllables work best ("Hey Destroyer" beats "Destroyer").
- Release names show only a number, not your phrase (the file names and notes still do).

## For app makers
Use the `.tflite` in place of openWakeWord's `hey_jarvis_v0.1.tflite`, with its v0.5.1 `melspectrogram.tflite` and `embedding_model.tflite`: input `[1, 16, 96]`, output `[1, 1]`, score 0.5 or more = wake word.

## License
- This repo's code: Apache 2.0. It runs openWakeWord's training code (Apache 2.0, © David Scripka), downloaded at run time.
- Training uses openWakeWord's pre-computed training features (CC BY-NC-SA 4.0, non-commercial), plus AudioSet sounds, MIT room echoes and Piper voices. Keep the models you make free and non-commercial.

# openWakeWord maker

Type a phrase and get an [openWakeWord](https://github.com/dscripka/openWakeWord) model (`.tflite`), free and made on GitHub. Nothing to install.

[![ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/darkfakinaway69)

## Make a wake word

1. **Fork** this repo. In your fork, open **Actions** and turn them on.
2. **Listen first (about 10 minutes):** **Actions → Make a wake word → Run workflow**, type your phrase and pick **listen**.
3. Open **Releases → Listen: your phrase**, download the voice samples and play them. Sounds wrong? Run it again, spelled the way it sounds (`Hey Gladdos` instead of `Hey GLaDOS`).
4. **Make it:** run it again with the spelling that sounded right, and pick a size.
5. Open **Releases → Wake word: your phrase** and download the `.tflite`.

| Size | Time | |
|---|---|---|
| quick | about 20 minutes | Only for trying |
| normal | about 1.5 hours | Fine for most |
| best | about 3 hours | Wakes up more reliably |

## Tips

- 2 to 4 syllables work best: "Hey Destroyer" beats "Destroyer".
- Several spellings sounded right? Use them all, with commas between.
- Doesn't always hear you? The Listen release suggests phrases that sound just like your wake word. Copy them into **Wake word** and make it again.
- Wakes up by mistake? The Listen release also lists similar words. Copy them into **Don't wake up for** and make it again.

<details>
<summary><b>Train it on your own voice</b></summary>

Your repo is public, so lock your recordings with a password.

1. Record the wake word 30 to 50 times: normal, fast, tired, louder, quieter, and in the car.
2. Put the recordings in a folder named like the wake word, such as `Hey Gladdos`.
3. With [7-Zip](https://www.7-zip.org/), add the folder to a **7z** archive, set a password and tick **Encrypt file names**.
4. Upload `Hey Gladdos.7z` to your repo: **Add file → Upload files**.
5. Under **Settings → Secrets and variables → Actions**, add a secret named `VOICE_PASSWORD` with that password.
6. Make the wake word as usual.

Use one `.7z` per wake word, all with the same password. With Git, `tools\lock-my-voice.ps1` does steps 3 and 5 for you.

</details>

<details>
<summary><b>For app makers</b></summary>

Use the `.tflite` in place of openWakeWord's `hey_jarvis_v0.1.tflite`, with its v0.5.1 `melspectrogram.tflite` and `embedding_model.tflite`. Input `[1, 16, 96]`, output `[1, 1]`, and a score of 0.5 or more means it heard the wake word.

</details>

## Credits

This repo's code: Apache 2.0. It runs openWakeWord's training code (Apache 2.0, © David Scripka) with its training features (CC BY-NC-SA 4.0), AudioSet sounds, MIT room echoes and Piper voices. Keep the models you make free and non-commercial.

More apps and patches: [darkfakinaway69](https://github.com/darkfakinaway69).

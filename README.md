# openWakeWord maker

Type a phrase, get a ready-to-use [openWakeWord](https://github.com/dscripka/openWakeWord) wake word model (`.tflite`). No coding.

## Pick one of 2 choices

| | **Choice 1: Windows app** | **Choice 2: On GitHub** |
|---|---|---|
| Where it runs | Your own PC | GitHub's computers (free) |
| You need | A Windows PC, ideally with an NVIDIA graphics card | A free GitHub account; any PC, Mac or phone browser |
| Setup | Once: about 30 GB download | None |
| Time for a *best* wake word | About 1 hour with an NVIDIA card (estimate) | About 3 hours |
| Your own voice | Record it in the app | Upload a password-protected file |

Both make the same kind of `.tflite` file. Not sure? Strong PC with NVIDIA: **Choice 1**. Anything else: **Choice 2**.

---

## Choice 1: Windows app
1. Download [WakeWordMaker.exe](https://github.com/darkfakinaway69/openwakeword-maker/releases/download/windows-app/WakeWordMaker.exe) and open it (if Windows warns about an unknown publisher: **More info › Run anyway**).
2. **Setup** page › **Set up everything**. Once only: it installs WSL (Windows' Linux part; asks for permission and a restart), its own Ubuntu, the training tools and about 19 GB of training data. You can close it during the download; it carries on next time.
3. **Make a wake word** page: type the phrase, press **Listen first** and play the samples. Sounds wrong? Change the spelling and listen again.
4. Press **Make the wake word**. The `.tflite` and a report land in `Documents\Wake Word Maker`.
5. Optional, **Record my voice** page: record yourself saying it 40 times; the next wake word you make learns your voice too. The recordings never leave your PC.

### Recommended PC
| | Minimum | Recommended |
|---|---|---|
| Windows | 10 (version 2004) or 11, 64-bit | 11 |
| Graphics | none (uses the processor: a *best* run can take 12+ hours) | **NVIDIA** card with 6 GB or more (e.g. RTX 3060) |
| Memory | 16 GB | 32 GB |
| Free disk | 30 GB | 50 GB |
| Other | Virtualization turned on in the BIOS (SVM on AMD, VT-x on Intel) | |

The **Setup** page's **Remove** button deletes the app's Ubuntu and its 30 GB again (your wake words and recordings stay).

---

## Choice 2: On GitHub

### Before you start
Fork this repo (**Fork** button, top right). In your fork open **Actions** and press the green button to turn them on (first time only).

### Step 1: Listen first (≈ 5 min)
Made-up voices learn your phrase, and they may say it differently from you. Check that first; a wrong one wastes hours.

1. **Actions** › **Make a wake word** › **Run workflow**.
2. Type your phrase (e.g. `Hey Destroyer`), pick size **listen**, press **Run workflow**.
3. When it's done, open **Releases** › **Listen #…** and download `<phrase>-voice-samples.zip`. Play the clips.
4. Sounds wrong? Run it again with the phrase spelled the way it sounds (e.g. `Hey Gladdos` instead of `Hey GLaDOS`). Repeat until it sounds right.

To try several spellings at once, put commas between them: `Hey Gladdos, Hey Glad oss`. The samples take turns (the release notes say which is which).

### Step 2: Make the wake word
1. **Run workflow** again with **exactly the spelling that sounded right**. If two or more sounded right, give them all (commas between): the model learns every one, so it copes better with how you really say it.
2. Optional, **Don't wake up for**: words that sound close but shouldn't wake it (e.g. `Gladys, hey glad`). Leave it empty if you're not sure.
3. Pick a size: **normal** (≈ 1.5 hours) is fine, **best** (≈ 3 hours, a bigger model) wakes up more reliably, **quick** (≈ 20 min) is only for trying.
4. When it's done, open **Releases** › **Wake word #…** and download `<phrase>.tflite` (e.g. `hey_destroyer.tflite`). The notes show how well it did.

### Optional: train on your own voice
Your recordings make the model extra good at hearing **you**. Easiest: use the **Windows app** (its **Record my voice** page, nothing to upload). On GitHub it's all clicks too, but your repo is public, so the recordings go up in a **password-protected** file:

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

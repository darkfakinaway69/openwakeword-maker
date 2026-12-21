"""Adds the owner's own recordings of the wake word to the training clips.

The unlocked recordings hold one folder per wake word (named like the phrase: "Hey Gladdos", hey_gladdos...).
Only the folder matching one of the typed spellings is used. Any audio format ffmpeg reads works (phone .m4a
too); each file can be one saying of the phrase, or one long recording of many sayings with pauses between.

About 1 in 5 sayings is kept aside (never trained on) so check_audio.py can report how well it hears you.
The rest are copied many times into positive_train: augmentation gives every copy different noise and echo,
and together they make about 10% of the phrase clips.

Usage: my_voice.py VOICE_DIR "hey gladdos[, other spelling]" OUTPUT_DIR/MODEL_NAME MODEL_YML
"""
import os
import re
import shutil
import subprocess
import sys

import numpy as np
import scipy.io.wavfile
import yaml

voice_dir, phrase, model_dir, model_yml = sys.argv[1:5]
RATE = 16000
SHARE = 0.10          # part of the phrase clips that are your recordings (copies)
MAX_COPIES = 300
FRAME = 320           # 20 ms


def key(text):  # "Hey Gladdos" / "hey_gladdos" / "hey-gladdos" -> "hey_gladdos"
    return re.sub(r"[^a-z0-9]+", "_", text.lower().replace("'", "")).strip("_")


wanted = {key(p) for p in phrase.split(",") if p.strip()}
folders = []
for root, dirs, _ in os.walk(voice_dir):
    dirs.sort()
    for d in dirs:
        if key(d) in wanted:
            folders.append(os.path.join(root, d))
if not folders:
    found = sorted({d for _, dirs, _ in os.walk(voice_dir) for d in dirs})
    print(f"No recordings for this wake word (folders found: {', '.join(found) or 'none'}); training without them.")
    sys.exit(0)
if len(folders) > 1:
    print(f"Found {len(folders)} matching recording folders; using all of them: {', '.join(os.path.basename(f) for f in folders)}")


def load(path):  # any audio file -> 16 kHz mono float32, via ffmpeg
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", path, "-ac", "1", "-ar", str(RATE), "-f", "f32le", "-"],
                         capture_output=True, check=True).stdout
    return np.frombuffer(raw, dtype=np.float32)


def sayings(audio):
    """Cuts the quiet off; a long recording (over 5 s) is split at pauses of 0.5 s or more."""
    n = len(audio) // FRAME
    if n < 5:
        return []
    rms = np.sqrt(np.mean(audio[: n * FRAME].reshape(n, FRAME) ** 2, axis=1))
    loud = rms > max(3 * np.percentile(rms, 10), 0.1 * np.percentile(rms, 99), 1e-4)
    on = np.flatnonzero(loud)
    if len(on) == 0:
        return []
    if len(audio) <= 5 * RATE:
        parts = [(on[0], on[-1])]
    else:
        parts, start = [], on[0]
        for a, b in zip(on[:-1], on[1:]):
            if b - a > 25:  # 25 frames = 0.5 s of quiet
                parts.append((start, a))
                start = b
        parts.append((start, on[-1]))
    pad = int(0.25 * RATE)
    out = []
    for a, b in parts:
        clip = audio[max(0, a * FRAME - pad): min(len(audio), (b + 1) * FRAME + pad)]
        if 0.4 * RATE <= len(clip) <= 4 * RATE:  # shorter is a click, longer isn't one saying
            out.append(clip / max(np.abs(clip).max(), 1e-6) * 0.7)
    return out


clips = []
for folder in folders:
    for name in sorted(os.listdir(folder)):
        path = os.path.join(folder, name)
        if name.startswith(".") or not os.path.isfile(path):
            continue
        try:
            found = sayings(load(path))
        except subprocess.CalledProcessError:
            print(f"Skipped a file that isn't audio: {name}")
            continue
        clips.extend(found)
if not clips:
    sys.exit("Your recordings folder for this wake word has no usable sayings (each should be 0.4-4 s of speech).")

rng = np.random.default_rng(0)
order = rng.permutation(len(clips))
test = [clips[i] for k, i in enumerate(order) if len(clips) >= 5 and k % 5 == 0]
train = [clips[i] for k, i in enumerate(order) if not (len(clips) >= 5 and k % 5 == 0)]

with open(model_yml, encoding="utf-8") as f:
    n_samples = yaml.safe_load(f)["n_samples"]
copies = int(min(MAX_COPIES, max(1, round(SHARE * n_samples / len(train)))))


def save(path, clip):
    scipy.io.wavfile.write(path, RATE, (clip * 32767).astype(np.int16))


def link_or_copy(src, dst):
    try:
        os.link(src, dst)
    except OSError:
        shutil.copy2(src, dst)


train_dir = os.path.join(model_dir, "positive_train")
os.makedirs(train_dir, exist_ok=True)
for i, clip in enumerate(train):
    first = os.path.join(train_dir, f"my_voice_{i:03d}_000.wav")
    save(first, clip)
    for c in range(1, copies):
        link_or_copy(first, os.path.join(train_dir, f"my_voice_{i:03d}_{c:03d}.wav"))
test_dir = os.path.join(model_dir, "my_voice_test")
os.makedirs(test_dir, exist_ok=True)
for i, clip in enumerate(test):
    save(os.path.join(test_dir, f"my_voice_{i:03d}.wav"), clip)
with open(os.path.join(model_dir, "my_voice_count.txt"), "w") as f:
    f.write(str(len(train)))

print(f"Your recordings: {len(clips)} sayings found, {len(train)} used for training ({copies} copies each), "
      f"{len(test)} kept aside to test.")
if len(clips) < 20:
    msg = "Fewer than 20 sayings of the wake word in your recordings; 30-50 help much more."
    print(f"::warning::{msg}" if os.environ.get("GITHUB_ACTIONS") else f"Warning: {msg}")

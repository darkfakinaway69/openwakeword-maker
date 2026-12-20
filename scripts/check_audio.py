"""Plays real audio through the finished model the way an app does: openWakeWord v0.5.1 melspectrogram.tflite ->
embedding_model.tflite -> the new wake word .tflite, one window at a time. Fails if the model never wakes up.

Usage: check_audio.py OUTPUT_DIR MODEL_NAME FEATURE_MODELS_DIR
"""
import glob
import os
import sys
from math import gcd

import numpy as np
import scipy.io.wavfile
import scipy.signal
import tensorflow as tf

out_dir, name, models_dir = sys.argv[1:4]
CLIPS = 60


def interpreter(path):
    i = tf.lite.Interpreter(model_path=path)
    i.allocate_tensors()
    return i


mel = tf.lite.Interpreter(model_path=os.path.join(models_dir, "melspectrogram.tflite"))
emb = interpreter(os.path.join(models_dir, "embedding_model.tflite"))
wake = interpreter(os.path.join(out_dir, name + ".tflite"))
frames = wake.get_input_details()[0]["shape"][1]


def run(i, x):
    i.set_tensor(i.get_input_details()[0]["index"], x)
    i.invoke()
    return i.get_tensor(i.get_output_details()[0]["index"])


def best_score(path):
    rate, audio = scipy.io.wavfile.read(path)
    audio = audio.astype(np.float32)
    if audio.ndim > 1:
        audio = audio.mean(axis=1)
    if rate != 16000:
        g = gcd(16000, rate)
        audio = scipy.signal.resample_poly(audio, 16000 // g, rate // g)
    # 2 s of quiet before (fills the 16-embedding history), 0.5 s after
    audio = np.concatenate([np.zeros(32000), audio, np.zeros(8000)]).astype(np.float32)[None]
    mel.resize_tensor_input(0, list(audio.shape), strict=True)
    mel.allocate_tensors()
    spec = np.squeeze(run(mel, audio)) / 10 + 2                       # [mel frames, 32]
    embeddings = [run(emb, spec[i:i + 76][None, :, :, None].astype(np.float32)).reshape(96)
                  for i in range(0, spec.shape[0] - 76 + 1, 8)]         # one every 80 ms
    embeddings = np.array(embeddings, dtype=np.float32)
    return max(float(run(wake, embeddings[j - frames:j][None])[0, 0]) for j in range(frames, len(embeddings) + 1))


def rate_heard(folder):
    clips = sorted(glob.glob(os.path.join(out_dir, name, folder, "*.wav")))[:CLIPS]
    if not clips:
        sys.exit(f"No clips found in {folder}")
    return float(np.mean([best_score(c) >= 0.5 for c in clips])), len(clips)


heard, n_pos = rate_heard("positive_test")
false, n_neg = rate_heard("negative_test")
report = (f"Real-audio check (same steps as an app): woke up for {heard:.0%} of {n_pos} clean clips of the phrase, "
          f"and for {false:.0%} of {n_neg} sound-alike phrases.")

# your own recordings kept aside by my_voice.py (never trained on), if there were any
mine = sorted(glob.glob(os.path.join(out_dir, name, "my_voice_test", "*.wav")))
count_file = os.path.join(out_dir, name, "my_voice_count.txt")
if os.path.exists(count_file):
    used = open(count_file).read().strip()
    report += f"\nYour own recordings: trained with {used}"
    if mine:
        you = sum(best_score(c) >= 0.5 for c in mine)
        report += f"; heard you in {you} of the {len(mine)} kept aside to test ({you / len(mine):.0%})."
    else:
        report += " (too few to keep some aside to test)."
print(report)
with open(os.path.join(out_dir, "report.txt"), "a") as f:
    f.write(report + "\n")
if heard < 0.1:
    sys.exit("The model hardly ever wakes up on clean clips of the phrase, so it was not published. "
             "Try again with a longer phrase or the normal size.")

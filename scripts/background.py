"""Downloads room echoes and background sounds and saves them as 16 kHz 16-bit wav files.

Usage: background.py WORK_DIR
"""
import io
import os
import shutil
import sys
from concurrent.futures import ThreadPoolExecutor
from math import gcd

import numpy as np
import pyarrow.parquet as pq
import scipy.io.wavfile
import scipy.signal
import soundfile
from huggingface_hub import hf_hub_download, snapshot_download

work = sys.argv[1]
AUDIOSET_PARTS = ["data/bal_train/00.parquet", "data/bal_train/01.parquet"]


def save16k(path, audio, rate):
    if audio.ndim > 1:
        audio = audio.mean(axis=1)
    if rate != 16000:
        g = gcd(16000, rate)
        audio = scipy.signal.resample_poly(audio, 16000 // g, rate // g)
    audio = np.clip(audio, -1, 1)
    scipy.io.wavfile.write(path, 16000, (audio * 32767).astype(np.int16))


# Room impulse responses (MIT), already 16 kHz
rir_dir = os.path.join(work, "mit_rirs")
if not os.path.isdir(rir_dir) or not os.listdir(rir_dir):
    src = snapshot_download("davidscripka/MIT_environmental_impulse_responses", repo_type="dataset",
                            allow_patterns=["16khz/*.wav"], local_dir=os.path.join(work, "mit_download"))
    os.makedirs(rir_dir, exist_ok=True)
    for name in os.listdir(os.path.join(src, "16khz")):
        audio, rate = soundfile.read(os.path.join(src, "16khz", name), dtype="float32")
        save16k(os.path.join(rir_dir, name), audio, rate)
    shutil.rmtree(os.path.join(work, "mit_download"), ignore_errors=True)
print("room echoes:", len(os.listdir(rir_dir)))

# Background sounds: parts of AudioSet (balanced train set)
bg_dir = os.path.join(work, "background")
os.makedirs(bg_dir, exist_ok=True)
done = os.path.join(work, "background.done")  # (outside the folder: training reads every file in it)
def process_clip(item):
    vid, cell = item
    try:
        audio, rate = soundfile.read(io.BytesIO(cell["bytes"]), dtype="float32")
    except Exception as e:  # skip a broken clip
        print("skipped", vid, e)
        return
    if len(audio) >= rate:  # at least 1 second
        save16k(os.path.join(bg_dir, f"{vid}.wav"), audio, rate)


if not os.path.exists(done):  # a cut-off download (the Windows app can be closed mid-way) starts again
    workers = min(8, os.cpu_count() or 2)
    for part in AUDIOSET_PARTS:
        path = hf_hub_download("agkphysics/AudioSet", part, repo_type="dataset", local_dir=os.path.join(work, "audioset"))
        table = pq.read_table(path, columns=["video_id", "audio"])
        items = zip(table.column("video_id").to_pylist(), table.column("audio").to_pylist())
        with ThreadPoolExecutor(max_workers=workers) as pool:
            list(pool.map(process_clip, items))
        os.remove(path)
    shutil.rmtree(os.path.join(work, "audioset"), ignore_errors=True)
    open(done, "w").close()
print("background sounds:", len(os.listdir(bg_dir)))

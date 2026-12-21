"""Makes a few voice clips of the phrase, exactly as training would say it, without training anything.

Same Piper voice model and settings as openWakeWord's test clips, so if these sound right, training will too.

Usage: listen.py WORK_DIR "hey destroyer" OUT_DIR [COUNT]
"""
import json
import os
import sys

work, phrase, out = sys.argv[1:4]
count = int(sys.argv[4]) if len(sys.argv) > 4 else 12

sys.path.insert(0, os.path.join(work, "piper-sample-generator"))
from generate_samples import generate_samples  # noqa: E402
from piper_phonemize import phonemize_espeak  # noqa: E402

# several spellings (commas between) take turns: sample_01 is the first, sample_02 the second...
spellings = [p.strip() for p in phrase.split(",") if p.strip()]
generate_samples(
    text=spellings, max_samples=count, batch_size=count,
    noise_scales=[1.0], noise_scale_ws=[1.0], length_scales=[0.75, 1.0, 1.25],
    output_dir=out, auto_reduce_batch_size=True,
    file_names=[f"sample_{i:02d}.wav" for i in range(1, count + 1)],
)

# how the voices read the phrase (the same espeak sounds the voice model is given)
model = os.path.join(work, "piper-sample-generator/models/en_US-libritts_r-medium.pt.json")
with open(model, encoding="utf-8") as f:
    voice = json.load(f)["espeak"]["voice"]
lines = []
for n, p in enumerate(spellings, 1):
    sounds = " ".join("".join(s) for s in phonemize_espeak(p, voice))
    which = ", ".join(f"{i:02d}" for i in range(n, count + 1, len(spellings)))
    lines.append(f"- {p}: /{sounds}/ (samples {which})")
with open(os.path.join(work, "sounds.txt"), "w", encoding="utf-8") as f:
    f.write("\n".join(lines) + "\n")
print("\n".join(lines))

"""Writes the openWakeWord training settings for one phrase.

Usage: make_config.py WORK_DIR "hey destroyer[, other spelling]" hey_destroyer normal ["ignore this, and this"]
"""
import os
import sys

import yaml

work, phrase, name, quality = sys.argv[1:5]
ignore_text = sys.argv[5] if len(sys.argv) > 5 else ""


def split(text):
    return [p.strip() for p in text.split(",") if p.strip()]


# several spellings of the same wake word: the voices say each of them in turn, so the model learns them all
spellings = split(phrase)
# phrases it must not wake up for (scripts/train.py mixes them in with openWakeWord's own sound-alikes)
ignore = [p for p in split(ignore_text) if p not in spellings]

# clips of the phrase (and of sound-alikes) to make, validation clips, training steps, how hard a false
# wake-up is punished (openWakeWord's max_negative_weight) and the model's layer size. More clips teach
# the model more ways the phrase can sound, so it wakes up more easily: the bigger sizes need a bigger
# penalty, or they false-wake about 4x as often as quick (measured: 1500 everywhere gave 0.3 / 1.1 / 1.1
# an hour). best has twice the layer size (64), so it can learn more from its extra clips; the .tflite is
# still tiny. (measured on GitHub's free 4-core machine: quick ≈ 20 min, normal ≈ 1.5 h, best ≈ 3 h in all)
SIZES = {
    "quick": (3000, 1000, 10000, 1500, 32),      # for trying a phrase
    "normal": (20000, 4000, 50000, 3000, 32),    # openWakeWord's recommended minimum
    "best": (50000, 5000, 100000, 3000, 64),
}
n_samples, n_val, steps, neg_weight, layer_size = SIZES[quality]

tts_batch_size = int(os.environ.get("TTS_BATCH_SIZE", "50"))
with open(os.path.join(work, "openwakeword/examples/custom_model.yml"), encoding="utf-8") as f:
    config = yaml.safe_load(f)
config.update({
    "model_name": name,
    "target_phrase": spellings,
    "custom_negative_phrases": [],
    "ignore_phrases": ignore,  # not an openWakeWord setting: read by scripts/train.py
    "n_samples": n_samples,
    "n_samples_val": n_val,
    "steps": steps,
    "max_negative_weight": neg_weight,
    "target_false_positives_per_hour": 0.2,
    "tts_batch_size": tts_batch_size,
    "augmentation_rounds": 1,
    "piper_sample_generator_path": os.path.join(work, "piper-sample-generator"),
    "output_dir": os.path.join(work, "output"),
    "rir_paths": [os.path.join(work, "mit_rirs")],
    "background_paths": [os.path.join(work, "background")],
    "background_paths_duplication_rate": [1],
    "false_positive_validation_data_path": os.path.join(work, "validation_set_features.npy"),
    "feature_data_files": {"ACAV100M_sample": os.path.join(work, "openwakeword_features_ACAV100M_2000_hrs_16bit.npy")},
    "batch_n_per_class": {"ACAV100M_sample": 1024, "adversarial_negative": 50, "positive": 50},
    "model_type": "dnn",
    "layer_size": layer_size,
})

with open(os.path.join(work, "model.yml"), "w") as f:
    yaml.safe_dump(config, f)
print(yaml.safe_dump(config))

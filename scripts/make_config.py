"""Writes the openWakeWord training settings for one phrase.

Usage: make_config.py WORK_DIR "hey destroyer" hey_destroyer normal
"""
import os
import sys

import yaml

work, phrase, name, quality = sys.argv[1:5]

# clips of the phrase (and of sound-alikes) to make, validation clips, training steps
# (measured on GitHub's free 4-core machine: about 1,000 clips a minute; quick ≈ 25 min in all)
SIZES = {
    "quick": (3000, 1000, 10000),      # for trying a phrase
    "normal": (20000, 4000, 50000),    # openWakeWord's recommended minimum
    "best": (50000, 5000, 100000),
}
n_samples, n_val, steps = SIZES[quality]

config = yaml.safe_load(open(os.path.join(work, "openwakeword/examples/custom_model.yml")))
config.update({
    "model_name": name,
    "target_phrase": [phrase],
    "custom_negative_phrases": [],
    "n_samples": n_samples,
    "n_samples_val": n_val,
    "steps": steps,
    "tts_batch_size": 50,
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
    "layer_size": 32,
})

with open(os.path.join(work, "model.yml"), "w") as f:
    yaml.safe_dump(config, f)
print(yaml.safe_dump(config))

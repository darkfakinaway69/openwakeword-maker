"""Runs openWakeWord's own train.py unchanged, and also saves the trained weights as a .npz file.

openWakeWord's script only exports ONNX (its ONNX -> TFLite converter needs old, uninstallable packages),
so to_tflite.py rebuilds the same small network from these weights and converts it with TensorFlow.

Usage: train.py OPENWAKEWORD_TRAIN_PY --training_config model.yml [--generate_clips] [--augment_clips] [--train_model]
"""
import os
from pathlib import Path
import runpy
import sys

import numpy as np
import torch

_export = torch.onnx.export


def export(model, args, f, *rest, **kwargs):
    if isinstance(f, (str, os.PathLike)):
        weights = {k: v.detach().cpu().numpy() for k, v in model.state_dict().items()}
        np.savez(Path(f).with_suffix(".npz"), **weights)
    return _export(model, args, f, *rest, **kwargs)


torch.onnx.export = export

# For a word missing from its pronunciation dictionary, openWakeWord downloads a DeepPhonemizer model from an
# address that now refuses everyone (403), and training stops. Guess such words with g2p_en instead (same
# ARPAbet sounds, its model ships inside the package), so openWakeWord never needs that download.
import pronouncing

_phones_for_word = pronouncing.phones_for_word
_guesser = None


def phones_for_word(word):
    global _guesser
    phones = _phones_for_word(word)
    if phones or not any(c.isalpha() for c in word):
        return phones
    if _guesser is None:
        from g2p_en import G2p
        _guesser = G2p()
    guess = " ".join(p for p in _guesser.predict(word.lower()) if p.strip())
    print(f"'{word}' is not in the pronunciation dictionary; guessed: {guess}")
    return [guess]


pronouncing.phones_for_word = phones_for_word

# "Don't wake up for" phrases (ignore_phrases in model.yml, written by make_config.py). openWakeWord's own
# custom_negative_phrases are said only once each among thousands of sound-alikes, and its test clips take
# the list's start, so they'd be all custom phrases. Instead every 5th sound-alike it makes is swapped
# for one of these phrases (in turn), for both the training and the test clips.
import yaml
import openwakeword.data

with open(sys.argv[sys.argv.index("--training_config") + 1], encoding="utf-8") as _f:
    _config = yaml.safe_load(_f)
_ignore = _config.get("ignore_phrases") or []
_adversarial = openwakeword.data.generate_adversarial_texts


def generate_adversarial_texts(*args, **kwargs):
    texts = _adversarial(*args, **kwargs)
    if _ignore:
        texts = [_ignore[(i // 5) % len(_ignore)] if i % 5 == 4 else t for i, t in enumerate(texts)]
    return texts


if _ignore:
    openwakeword.data.generate_adversarial_texts = generate_adversarial_texts  # train.py imports it by name
    print("Not waking up for:", ", ".join(_ignore))

script = sys.argv[1]
sys.argv = [script] + sys.argv[2:]
try:
    runpy.run_path(script, run_name="__main__")
except ModuleNotFoundError as e:
    # openWakeWord's --convert_to_tflite flag defaults to the string "False", which counts as on, so after saving
    # the ONNX model it always tries its old onnx_tf converter. That step is done by to_tflite.py instead.
    if e.name != "onnx_tf":
        raise
    print("Model trained and saved; the .tflite is made in the next step.")

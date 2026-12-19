"""Runs openWakeWord's own train.py unchanged, and also saves the trained weights as a .npz file.

openWakeWord's script only exports ONNX (its ONNX -> TFLite converter needs old, uninstallable packages),
so to_tflite.py rebuilds the same small network from these weights and converts it with TensorFlow.

Usage: train.py OPENWAKEWORD_TRAIN_PY --training_config model.yml [--generate_clips] [--augment_clips] [--train_model]
"""
import runpy
import sys

import numpy as np
import torch

_export = torch.onnx.export


def export(model, args, f, *rest, **kwargs):
    weights = {k: v.detach().cpu().numpy() for k, v in model.state_dict().items()}
    np.savez(str(f)[: -len(".onnx")] + ".npz", **weights)
    return _export(model, args, f, *rest, **kwargs)


torch.onnx.export = export

script = sys.argv[1]
sys.argv = [script] + sys.argv[2:]
runpy.run_path(script, run_name="__main__")

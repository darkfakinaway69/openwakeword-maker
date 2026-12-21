"""Turns the trained model into a .tflite file like openWakeWord's own models, checks it, and writes a short report.

Input [1, frames, 96] float32 embeddings (frames is 16 for normal phrases), output [1, 1] score (0..1).
Usage: to_tflite.py OUTPUT_DIR MODEL_NAME VALIDATION_FEATURES.npy
"""
import os
import sys

import numpy as np
import onnxruntime as ort
import tensorflow as tf

out_dir, name, val_path = sys.argv[1:4]
with np.load(os.path.join(out_dir, name + ".npz")) as data:
    w = dict(data)
onnx_path = os.path.join(out_dir, name + ".onnx")
tflite_path = os.path.join(out_dir, name + ".tflite")

# The network openWakeWord's train.py trains ("dnn"): Flatten, Linear, LayerNorm, ReLU, n x (Linear, LayerNorm, ReLU),
# Linear, Sigmoid. PyTorch's Linear keeps weights as [out, in]; Keras' Dense as [in, out].
session = ort.InferenceSession(onnx_path)
frames, bins = session.get_inputs()[0].shape[1:3]
# Layers in order, each with its weights; built once and shared by both models below
layers = []


def add(layer, weights):
    layers.append((layer, weights))


def dense(linear, activation=None):
    add(tf.keras.layers.Dense(w[linear + ".weight"].shape[0], activation=activation),
        [w[linear + ".weight"].T, w[linear + ".bias"]])


def dense_norm_relu(linear, norm):
    dense(linear)
    add(tf.keras.layers.LayerNormalization(epsilon=1e-5), [w[norm + ".weight"], w[norm + ".bias"]])  # PyTorch's epsilon
    add(tf.keras.layers.ReLU(), None)


add(tf.keras.layers.Flatten(), None)
dense_norm_relu("layer1", "layernorm1")
i = 0
while f"blocks.{i}.fcn_layer.weight" in w:
    dense_norm_relu(f"blocks.{i}.fcn_layer", f"blocks.{i}.layer_norm")
    i += 1
dense("last_layer", activation="sigmoid")


def build(batch):
    inp = tf.keras.Input(shape=(frames, bins), batch_size=batch, dtype=tf.float32)
    x = inp
    for layer, _ in layers:
        x = layer(x)
    return tf.keras.Model(inp, x)


tflite_model = build(1)        # fixed [1, frames, 96] input, like openWakeWord's models
keras_model = build(None)      # same layers, any batch size (for the quality check)
for layer, weights in layers:
    if weights is not None:
        layer.set_weights(weights)

converter = tf.lite.TFLiteConverter.from_keras_model(tflite_model)
with open(tflite_path, "wb") as f:
    f.write(converter.convert())

# Check: same shape as openWakeWord's models, and the same scores as the trained (ONNX) model
interp = tf.lite.Interpreter(model_path=tflite_path)
interp.allocate_tensors()
tin, tout = interp.get_input_details()[0], interp.get_output_details()[0]
assert list(tin["shape"]) == [1, frames, bins] and tin["dtype"] == np.float32, tin
assert list(tout["shape"]) == [1, 1], tout

pos = np.load(os.path.join(out_dir, name, "positive_features_test.npy")).astype(np.float32)
rng = np.random.default_rng(0)
samples = list(pos[:100]) + [rng.normal(0, 3, (frames, bins)).astype(np.float32) for _ in range(100)]
worst = 0.0
for s in samples:
    interp.set_tensor(tin["index"], s[None])
    interp.invoke()
    a = interp.get_tensor(tout["index"])[0, 0]
    b = session.run(None, {session.get_inputs()[0].name: s[None]})[0].reshape(-1)[0]
    worst = max(worst, abs(float(a) - float(b)))
assert worst < 1e-4, f"tflite and onnx differ by {worst}"

# Quality on clips the model never trained on (the Keras model gives the same scores, but in batches)
hits = float((keras_model.predict(pos, batch_size=1024, verbose=0)[:, 0] >= 0.5).mean())
val = np.load(val_path).astype(np.float32)
windows = np.lib.stride_tricks.sliding_window_view(val, (frames, bins))[:, 0]
scores = np.concatenate([keras_model.predict(windows[j:j + 50000], batch_size=4096, verbose=0)[:, 0]
                         for j in range(0, len(windows), 50000)])
above = scores >= 0.5
wakeups = int(above[0]) + int((above[1:] & ~above[:-1]).sum())
hours = len(val) * 1280 / 16000 / 3600

report = (f"Heard the wake word in {hits:.0%} of test clips (made-up voices with background noise).\n"
          f"False wake-ups: {wakeups} in {hours:.1f} hours of talk, music and noise "
          f"({wakeups / hours:.2f} per hour).\n"
          f"Model input [1, {frames}, {bins}], output [1, 1], score 0.5 or more = wake word.")
print(report)
with open(os.path.join(out_dir, "report.txt"), "w") as f:
    f.write(report + "\n")

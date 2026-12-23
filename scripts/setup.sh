#!/usr/bin/env bash
# Installs the training tools into $WORK (default ./work):
#   train-env  Python 3.10 with PyTorch, Piper sample generator and openWakeWord (for making clips and training)
#   tf-env     Python 3.10 with TensorFlow (only for turning the trained model into .tflite)
# Needs: Linux, git, curl and uv (https://docs.astral.sh/uv/).
set -euo pipefail

WORK=${WORK:-$PWD/work}
HERE=$(cd "$(dirname "$0")" && pwd)
OWW_COMMIT=368c03716d1e92591906a84949bc477f3a834455   # openWakeWord main, 2025-12-30
OWW_MODELS=https://github.com/dscripka/openWakeWord/releases/download/v0.5.1
PIPER_TAG=v2.0.0
PIPER_MODEL=https://github.com/rhasspy/piper-sample-generator/releases/download/v2.0.0/en_US-libritts_r-medium.pt

mkdir -p "$WORK"
cd "$WORK"

# --- training environment -------------------------------------------------
uv venv -q --allow-existing -p 3.10 train-env
TP=train-env/bin/python
# GitHub-hosted runners have no GPU, so default to CPU PyTorch (override with TORCH_INDEX if needed)
uv pip install -q -p $TP torch==2.1.2 torchaudio==2.1.2 --index-url "${TORCH_INDEX:-https://download.pytorch.org/whl/cpu}"
printf 'torch==2.1.2\ntorchaudio==2.1.2\n' > torch-pins.txt
uv pip install -q -p $TP -c torch-pins.txt -r "$HERE/requirements-train.txt"

# openWakeWord (pinned), without its runtime-only extras
if [ ! -d openwakeword ]; then
  git clone -q https://github.com/dscripka/openWakeWord openwakeword
  git -C openwakeword checkout -q $OWW_COMMIT
fi
uv pip install -q -p $TP --no-deps -e ./openwakeword
mkdir -p openwakeword/openwakeword/resources/models
for f in melspectrogram.onnx embedding_model.onnx melspectrogram.tflite embedding_model.tflite; do
  [ -s "openwakeword/openwakeword/resources/models/$f" ] ||
    curl -sSfL --retry 5 -o "openwakeword/openwakeword/resources/models/$f" "$OWW_MODELS/$f" &
done
wait

# Piper sample generator (the version openWakeWord's train.py expects)
if [ ! -d piper-sample-generator ]; then
  git clone -q --depth 1 -b $PIPER_TAG https://github.com/rhasspy/piper-sample-generator
fi
[ -s piper-sample-generator/models/en_US-libritts_r-medium.pt ] ||
  curl -sSfL --retry 5 -o piper-sample-generator/models/en_US-libritts_r-medium.pt $PIPER_MODEL

# Pre-download NLTK data used by g2p_en so out-of-vocabulary words work offline
$TP -c "import nltk; nltk.download('averaged_perceptron_tagger', quiet=True); nltk.download('cmudict', quiet=True)"

# --- conversion environment -----------------------------------------------
# (not needed when only making voice samples to listen to)
if [ "${SIZE:-}" = listen ]; then
  uv pip install -q -p $TP -c torch-pins.txt -r "$HERE/requirements-listen.txt"
  echo "Setup done in $WORK (voice samples only)"
  exit 0
fi
uv venv -q --allow-existing -p 3.10 tf-env
uv pip install -q -p tf-env/bin/python -r "$HERE/requirements-tf.txt"

echo "Setup done in $WORK"

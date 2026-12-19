#!/usr/bin/env bash
# Downloads the training data into $WORK (about 19 GB):
#   mit_rirs/      room echoes (MIT impulse responses)
#   background/    background sounds (two parts of AudioSet, made 16 kHz)
#   openwakeword_features_ACAV100M_2000_hrs_16bit.npy   ~2,000 hours of "not the wake word" (17.3 GB)
#   validation_set_features.npy                          ~11 hours to count false wake-ups
set -euo pipefail

WORK=${WORK:-$PWD/work}
HERE=$(cd "$(dirname "$0")" && pwd)
FEATURES=https://huggingface.co/datasets/davidscripka/openwakeword_features/resolve/main
cd "$WORK"

get() {  # url file
  [ -s "$2" ] && return 0
  curl -sSfL --retry 8 --retry-all-errors -C - -o "$2.part" "$1"
  mv "$2.part" "$2"
}

get $FEATURES/validation_set_features.npy validation_set_features.npy
train-env/bin/python "$HERE/background.py" "$WORK"
get $FEATURES/openwakeword_features_ACAV100M_2000_hrs_16bit.npy openwakeword_features_ACAV100M_2000_hrs_16bit.npy
ls -la "$WORK"

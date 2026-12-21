#!/usr/bin/env bash
# Runs the maker on your own PC, for the Windows app: inside the app's own WSL Ubuntu ("WakeWordMaker"), as root.
# Same steps as .github/workflows/make-wake-word.yml. Prints lines starting with "##" that the app reads:
#   ##STEP n/N text   ##INFO text   ##SIZE bytes   ##SAMPLES win-dir   ##RESULT win-dir   ##ERROR text
#
# Usage: local.sh setup
#        local.sh data
#        local.sh listen "Hey Gladdos[, other spelling]" OUT_DIR
#        local.sh train  "Hey Gladdos[, other spelling]" "don't, wake for" quick|normal|best VOICE_DIR|- OUT_DIR
#        local.sh stop
# OUT_DIR and VOICE_DIR are Windows paths (C:\...). The app starts it with setsid, so "stop" can end the whole job.
set -euo pipefail
HERE=$(cd "$(dirname "$0")" && pwd)
export WORK=/root/wakeword
export PYTHONDONTWRITEBYTECODE=1
mkdir -p "$WORK"
PIDFILE=/tmp/wakeword-job.pid

step() { echo "##STEP $1 $2"; }
fail() { echo "##ERROR $*"; exit 1; }
trap 'echo "##ERROR Something went wrong (line $LINENO); the log above says what."' ERR

# same phrase rules as the GitHub workflow
norm() { printf '%s' "$1" | tr '[:upper:]' '[:lower:]' | tr -c "a-z0-9' \n-" ' ' | tr -s ' ' | sed 's/^ //; s/ $//'; }
list() {
  local out="" p n parts
  IFS=',' read -ra parts <<< "$1"
  for p in "${parts[@]}"; do n=$(norm "$p"); if [ -n "$n" ]; then out="${out:+$out, }$n"; fi; done
  printf '%s' "$out"
}
file_name() { printf '%s' "${1%%,*}" | sed "s/'//g; s/[^a-z0-9]\{1,\}/_/g; s/^_//; s/_$//"; }
need_tools() { [ -f "$WORK/.tools_ok" ] || fail "The training tools aren't installed yet (Setup page)."; }
need_data() { [ -f "$WORK/.data_ok" ] || fail "The training data isn't downloaded yet (Setup page)."; }

mode=${1:-}
case "$mode" in
stop)
  if [ -f "$PIDFILE" ]; then kill -TERM -- "-$(cat "$PIDFILE")" 2>/dev/null || true; rm -f "$PIDFILE"; fi
  exit 0 ;;
setup | data | listen | train) echo $$ > "$PIDFILE" ;;
*) fail "Unknown command: $mode" ;;
esac

case "$mode" in
setup)
  step 1/3 "Installing Linux basics"
  export DEBIAN_FRONTEND=noninteractive
  apt-get update -q
  apt-get install -yq git curl ca-certificates ffmpeg zip unzip
  step 2/3 "Installing the Python installer (uv)"
  if ! command -v uv >/dev/null; then
    curl -LsSf https://astral.sh/uv/install.sh | env UV_INSTALL_DIR=/usr/local/bin UV_NO_MODIFY_PATH=1 INSTALLER_NO_MODIFY_PATH=1 sh
  fi
  step 3/3 "Installing the training tools (several GB, takes a while)"
  if [ -x /usr/lib/wsl/lib/nvidia-smi ] && /usr/lib/wsl/lib/nvidia-smi -L >/dev/null 2>&1; then
    echo "##INFO NVIDIA graphics card found: training will use it."
    export TORCH_INDEX=https://download.pytorch.org/whl/cu121
  else
    echo "##INFO No NVIDIA graphics card found: training will use the processor (much slower)."
  fi
  bash "$HERE/setup.sh"
  touch "$WORK/.tools_ok"
  echo "##INFO Training tools installed."
  ;;

data)
  need_tools
  step 1/1 "Downloading the training data (about 19 GB; it carries on where it stopped)"
  watcher=""
  trap 'if [ -n "$watcher" ]; then kill "$watcher" 2>/dev/null || true; fi' EXIT
  (while sleep 5; do
     echo "##SIZE $(du -sb --exclude=train-env --exclude=tf-env --exclude=openwakeword --exclude=piper-sample-generator \
       --exclude=output "$WORK" 2>/dev/null | cut -f1)"
   done) &
  watcher=$!
  bash "$HERE/get_data.sh"
  kill "$watcher" 2>/dev/null || true
  watcher=""
  trap - EXIT
  touch "$WORK/.data_ok"
  echo "##INFO Training data downloaded."
  ;;

listen)
  need_tools
  phrase=$(list "${2:-}")
  [ -n "$(file_name "$phrase")" ] || fail "Type a phrase made of letters, e.g. Hey Destroyer"
  out=$(wslpath -a -u "$3")
  mkdir -p "$out"
  rm -f "$out"/sample_*.wav
  step 1/1 "Making voice samples of: $phrase"
  "$WORK/train-env/bin/python" "$HERE/listen.py" "$WORK" "$phrase" "$out" 12
  cp "$WORK/sounds.txt" "$out/how-it-is-read.txt"
  echo "##SAMPLES $3"
  ;;

train)
  need_tools
  need_data
  phrase=$(list "${2:-}")
  ignore=$(list "${3:-}")
  size=${4:-normal}
  voice=${5:--}
  name=$(file_name "$phrase")
  [ -n "$name" ] || fail "Type a phrase made of letters, e.g. Hey Destroyer"
  case "$size" in quick | normal | best) ;; *) fail "Unknown size: $size" ;; esac
  out=$(wslpath -a -u "$6")
  cd "$WORK"
  rm -rf "output/$name" model.yml output/report.txt   # a fresh start: openWakeWord reuses clips it finds
  OWW="$HERE/train.py openwakeword/openwakeword/train.py --training_config model.yml"

  if [ -x /usr/lib/wsl/lib/nvidia-smi ] && /usr/lib/wsl/lib/nvidia-smi -L >/dev/null 2>&1; then
    export TTS_BATCH_SIZE=150
  fi
  step 1/7 "Writing the training settings"
  train-env/bin/python "$HERE/make_config.py" "$WORK" "$phrase" "$name" "$size" "$ignore"
  step 2/7 "Making voice clips of the phrase and of sound-alikes"
  train-env/bin/python $OWW --generate_clips
  step 3/7 "Adding your own recordings"
  if [ "$voice" != "-" ] && [ -d "$(wslpath -a -u "$voice")" ]; then
    train-env/bin/python "$HERE/my_voice.py" "$(wslpath -a -u "$voice")" "$phrase" "output/$name" model.yml
  else
    echo "No recordings of your own."
  fi
  step 4/7 "Adding noise and room echo"
  train-env/bin/python $OWW --augment_clips
  step 5/7 "Training the model"
  train-env/bin/python $OWW --train_model
  step 6/7 "Making the .tflite file"
  tf-env/bin/python "$HERE/to_tflite.py" output "$name" validation_set_features.npy
  step 7/7 "Testing it with real audio"
  tf-env/bin/python "$HERE/check_audio.py" output "$name" openwakeword/openwakeword/resources/models

  mkdir -p "$out/voice-samples"
  cp "output/$name.tflite" "$out/"
  n=1
  for f in "output/$name/positive_test"/*.wav; do
    [ -e "$f" ] || break
    cp "$f" "$out/voice-samples/$(printf 'sample_%02d.wav' "$n")"
    n=$((n + 1))
    [ "$n" -gt 12 ] && break
  done
  {
    echo "Wake word: $phrase ($size training)"
    if [ -n "$ignore" ]; then echo "Taught not to wake up for: $ignore"; fi
    echo
    cat output/report.txt
    echo
    echo "Works with openWakeWord v0.5.1 melspectrogram.tflite and embedding_model.tflite."
  } > "$out/report.txt"
  rm -rf "output/$name"   # the clips take several GB
  echo "##RESULT $6"
  ;;
esac
rm -f "$PIDFILE"

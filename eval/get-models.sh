#!/usr/bin/env bash
# Downloads the speech models used for development and evaluation into ./models.
# The app itself never downloads anything: release builds ship these files in the installer.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p models
base=https://github.com/k2-fsa/sherpa-onnx/releases/download

fetch() { # kind name link
  if [ ! -d "models/$2" ]; then
    echo "Downloading $2"
    curl -fsSL "$base/$1/$2.tar.bz2" | tar xj -C models
  fi
  ln -sfn "$2" "models/$3"
}

# Streaming recogniser: NVIDIA NeMo FastConformer transducer, 80 ms look-ahead (lowest lag in M1 tests).
fetch asr-models sherpa-onnx-nemo-streaming-fast-conformer-transducer-en-80ms asr
# Text-to-speech voice used to render evaluation fixtures (has a lexicon, no espeak needed).
fetch tts-models vits-ljs voice
echo "Models ready in ./models (asr, voice)"

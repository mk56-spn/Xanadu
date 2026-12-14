#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT_DIR="${SCRIPT_DIR}/../runtimes/linux-x64/native"
mkdir -p "${OUT_DIR}"

echo "Building libxanadu_audio_native.so..."
g++ -O3 -std=c++17 -fPIC -shared -fvisibility=hidden \
    -I"${SCRIPT_DIR}" \
    -I"${SCRIPT_DIR}/third_party" \
    -Wno-unused-function -Wno-unused-result -Wno-sign-compare \
    "${SCRIPT_DIR}/xanadu_audio.cpp" \
    -o "${OUT_DIR}/libxanadu_audio_native.so" \
    -ldl -lpthread -lm

ls -lh "${OUT_DIR}/libxanadu_audio_native.so"

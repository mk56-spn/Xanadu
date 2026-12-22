#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT_DIR="${SCRIPT_DIR}/../runtimes/linux-x64/native"
mkdir -p "${OUT_DIR}"

echo "Building libxanadu_audio_native.so..."
# -fno-math-errno: sqrtf is then one instruction; as a call it ties the library to the glibc of whoever built it.
g++ -O3 -std=c++17 -fno-math-errno -fPIC -shared -fvisibility=hidden \
    -I"${SCRIPT_DIR}" \
    -I"${SCRIPT_DIR}/third_party" \
    -Wno-unused-function -Wno-unused-result -Wno-sign-compare \
    "${SCRIPT_DIR}/xanadu_audio.cpp" \
    -o "${OUT_DIR}/libxanadu_audio_native.so" \
    -ldl -lpthread -lm

ls -lh "${OUT_DIR}/libxanadu_audio_native.so"

# A newer glibc than this and the game is silent on older systems and in containers: the library just doesn't load.
NEWEST=2.34
needs="$(objdump -T "${OUT_DIR}/libxanadu_audio_native.so" | grep -oE 'GLIBC_2\.[0-9]+' | sort -Vu | tail -1 | cut -d_ -f2)"
if [[ "$(printf '%s\n' "$NEWEST" "$needs" | sort -V | tail -1)" != "$NEWEST" ]]; then
    echo "error: the library needs glibc $needs, newer than $NEWEST:" >&2
    objdump -T "${OUT_DIR}/libxanadu_audio_native.so" | grep "GLIBC_$needs" >&2
    exit 1
fi
echo "Needs glibc $needs or newer."

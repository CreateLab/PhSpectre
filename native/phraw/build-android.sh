#!/usr/bin/env bash
set -euo pipefail

: "${LIBRAW_DIR:?unpacked LibRaw source directory}"
: "${ANDROID_NDK:?Android NDK directory}"

root="$(cd "$(dirname "$0")/../.." && pwd)"
out="${OUT_DIR:-$root/artifacts/phraw}"

build() {
    local abi="$1" rid="$2"
    local dir="$root/artifacts/phraw-build/$rid"
    cmake -S "$root/native/phraw" -B "$dir" -G Ninja \
        -DCMAKE_TOOLCHAIN_FILE="$ANDROID_NDK/build/cmake/android.toolchain.cmake" \
        -DANDROID_ABI="$abi" -DANDROID_PLATFORM=android-29 -DANDROID_STL=c++_static \
        -DCMAKE_BUILD_TYPE=Release -DLIBRAW_DIR="$LIBRAW_DIR"
    cmake --build "$dir" --parallel
    mkdir -p "$out/$rid"
    cp "$dir/libphraw.so" "$out/$rid/libphraw.so"
}

build arm64-v8a android-arm64
build x86_64 android-x64

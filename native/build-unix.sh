#!/usr/bin/env bash
set -euo pipefail

: "${LIBRAW_DIR:?unpacked LibRaw source directory}"
: "${RID:?runtime identifier, e.g. linux-x64 or osx-arm64}"

root="$(cd "$(dirname "$0")/.." && pwd)"
dir="$root/artifacts/phraw-build/$RID"
out="${OUT_DIR:-$root/artifacts/phraw}/$RID"
openmp=ON
[[ "$RID" == osx-* ]] && openmp=OFF

cmake -S "$root/native/phraw" -B "$dir" -DCMAKE_BUILD_TYPE=Release -DLIBRAW_DIR="$LIBRAW_DIR" -DPHRAW_OPENMP=$openmp
cmake --build "$dir" --parallel
mkdir -p "$out"
cp "$dir"/libphraw.* "$out/"

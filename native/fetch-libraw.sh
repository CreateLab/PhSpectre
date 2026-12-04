#!/usr/bin/env bash
set -euo pipefail

version="0.22.3"
sha256="7edf96c5b70cff88980a02ab0fc8af125cb6a4a377985573c654439d9d02355c"
dest="${1:?destination directory}"

mkdir -p "$dest"
curl -fsSL "https://github.com/LibRaw/LibRaw/archive/refs/tags/$version.tar.gz" -o "$dest/libraw.tar.gz"
echo "$sha256  $dest/libraw.tar.gz" | sha256sum -c - >&2 || echo "$sha256  $dest/libraw.tar.gz" | shasum -a 256 -c - >&2
tar -xzf "$dest/libraw.tar.gz" -C "$dest"
echo "$dest/LibRaw-$version"

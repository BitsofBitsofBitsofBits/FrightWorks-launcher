#!/usr/bin/env bash
# Builds the launcher's controller library for Linux: libSDL3.so.0 from SDL's official source release, with only what
# the launcher uses (Gamepads.cs reads controllers; no video, audio or HIDAPI, so it needs no X11 or sound packages).
#   tools/build-sdl.sh <out folder>
# The source is downloaded once into dist/.sdl/<version> and checked against its SHA-256. Needs curl, cmake and a C
# compiler; with libudev-dev it also hears a controller being plugged in through udev (else inotify on /dev/input).
# Keep the version in step with the games' (AURORA_SDL3_VERSION in a game repo's wiicompiled/aurora-main/CMakeLists.txt)
# and with tools/package-launcher.ps1.
set -euo pipefail

sdl_version=3.4.4
sdl_sha256=ee712dbe6a89bb140bbfc2ce72358fb5ee5cc2240abeabd54855012db30b3864

out="${1:?usage: build-sdl.sh <out folder>}"
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
work="$root/dist/.sdl/$sdl_version"
built="$work/libSDL3.so.0"
if [[ ! -f "$built" ]]; then
    mkdir -p "$work"
    tarball="$work/SDL3-$sdl_version.tar.gz"
    [[ -f "$tarball" ]] || curl -fsSL -o "$tarball" \
        "https://github.com/libsdl-org/SDL/releases/download/release-$sdl_version/SDL3-$sdl_version.tar.gz"
    echo "$sdl_sha256  $tarball" | sha256sum -c - >/dev/null \
        || { echo "SDL3-$sdl_version.tar.gz doesn't have the expected SHA-256: $tarball" >&2; exit 1; }
    rm -rf "$work/src" "$work/build"
    mkdir "$work/src"
    tar -xzf "$tarball" -C "$work/src" --strip-components=1
    cmake -S "$work/src" -B "$work/build" -DCMAKE_BUILD_TYPE=Release \
        -DSDL_SHARED=ON -DSDL_STATIC=OFF -DSDL_TEST_LIBRARY=OFF -DSDL_TESTS=OFF -DSDL_EXAMPLES=OFF \
        -DSDL_AUDIO=OFF -DSDL_VIDEO=OFF -DSDL_GPU=OFF -DSDL_RENDER=OFF -DSDL_CAMERA=OFF -DSDL_HAPTIC=OFF \
        -DSDL_SENSOR=OFF -DSDL_POWER=OFF -DSDL_DIALOG=OFF -DSDL_HIDAPI=OFF -DSDL_UNIX_CONSOLE_BUILD=ON >/dev/null
    cmake --build "$work/build" --parallel >/dev/null
    # libSDL3.so.0 is a link to libSDL3.so.0.<minor>.<patch>: the file itself, under the name it is loaded by.
    cp -L "$work/build/libSDL3.so.0" "$built"
    strip --strip-unneeded "$built"
    rm -rf "$work/src" "$work/build"
fi
mkdir -p "$out"
install -m 644 "$built" "$out/libSDL3.so.0"
tar -xzf "$work/SDL3-$sdl_version.tar.gz" -O "SDL3-$sdl_version/LICENSE.txt" > "$out/SDL3-LICENSE.txt"
echo "DONE: $out/libSDL3.so.0 (SDL $sdl_version)"

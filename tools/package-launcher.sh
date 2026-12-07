#!/usr/bin/env bash
# Packages the FrightWorks Launcher for Linux: dist/FrightWorks-Launcher-<ver>-Linux-x64.tar.gz, a FrightWorks-Launcher
# folder with the launcher (self-contained single file, no .NET install needed), release.txt and the controller library
# (libSDL3.so.0, built from SDL's source by tools/build-sdl.sh: needs curl, cmake and a C compiler).
#   tools/package-launcher.sh [<version>]
# The launcher keeps its settings and installed games in $XDG_DATA_HOME/FrightWorks-Launcher; release.txt tells it it's
# a release copy, so it says when a newer release is out (it can't replace itself: extract the new one over it).
# The version defaults to <Version> in version.props. Uses dotnet on PATH (the .NET 10 SDK).
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
version="${1:-$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/version.props" | head -n1)}"
[[ -n "$version" ]] || { echo "No <Version> in version.props" >&2; exit 1; }
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

rm -rf "$root/publish"
dotnet publish "$root/FrightWorks.Launcher.csproj" -c Release -r linux-x64 --self-contained true \
    -p:PublishSingleFile=true -o "$root/publish"
echo "DONE: $root/publish/FrightWorks-Launcher"

stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT
mkdir -p "$stage/FrightWorks-Launcher" "$root/dist"
install -m 755 "$root/publish/FrightWorks-Launcher" "$stage/FrightWorks-Launcher/"
printf 'FrightWorks Launcher %s. Its settings and games are in $XDG_DATA_HOME/FrightWorks-Launcher (~/.local/share).\n' "$version" \
    > "$stage/FrightWorks-Launcher/release.txt"
bash "$root/tools/build-sdl.sh" "$stage/FrightWorks-Launcher"
tarball="$root/dist/FrightWorks-Launcher-$version-Linux-x64.tar.gz"
tar -C "$stage" --owner=0 --group=0 -czf "$tarball" FrightWorks-Launcher
echo "DONE: $tarball"

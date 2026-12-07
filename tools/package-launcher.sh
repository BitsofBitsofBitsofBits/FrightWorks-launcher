#!/usr/bin/env bash
# Packages the FrightWorks Launcher for Linux into dist/:
#   tools/package-launcher.sh [--appimage [--feed <dir>] [--no-download]] [--version <v>]
# Always: dist/FrightWorks-Launcher-<ver>-Linux-x64.tar.gz, a FrightWorks-Launcher folder with the launcher
#   (self-contained single file, no .NET install needed), release.txt and the controller library (libSDL3.so.0, built
#   from SDL's source by tools/build-sdl.sh: needs curl, cmake and a C compiler). release.txt tells the launcher it's
#   a release copy, so it says when a newer release is out (it can't replace itself: extract the new one over it).
# --appimage: Velopack's FrightWorks-Launcher.AppImage, the full package, a delta from the previous Linux release and
#   releases.linux.json in --feed (default dist/installer-linux), the Linux counterpart of `package-launcher.ps1
#   -Installer`. It holds the launcher and the controller library without release.txt, so the AppImage updates itself
#   from these on the repo's GitHub Releases, as the installed launcher does on Windows. Velopack's Linux channel
#   ("linux") has its own file names, so they sit beside the Windows ones in a release. It first downloads the latest
#   release's Linux package into the feed so the delta can be made (none before the first release with an AppImage:
#   fine; --no-download: use what the feed holds, for a local test feed: FRIGHTWORKS_UPDATE_SOURCE=<feed>). Also needs
#   python3 (the icon) and squashfs-tools (vpk).
# Either way the launcher keeps its settings and installed games in $XDG_DATA_HOME/FrightWorks-Launcher.
# --version defaults to <Version> in version.props (a version alone, with no --version, also works). Uses dotnet on
# PATH (the .NET 10 SDK). Uploading is a separate step.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
vpk_version=1.2.161  # keep in step with the Velopack PackageReference in FrightWorks.Launcher.csproj and with package-launcher.ps1
repo_url=https://github.com/FrightWorks/FrightWorks-launcher

appimage=0 download=1 version="" feed=""
while [[ $# -gt 0 ]]; do
    case "$1" in
        --appimage) appimage=1 ;;
        --no-download) download=0 ;;
        --version) version="${2:?--version needs a value}"; shift ;;
        --feed) feed="${2:?--feed needs a folder}"; shift ;;
        -h|--help) sed -n '2,/^set -euo/p' "${BASH_SOURCE[0]}" | sed '$d;s/^# \{0,1\}//'; exit 0 ;;
        -*) echo "Unknown argument: $1 (see --help)" >&2; exit 2 ;;
        *) version="$1" ;;
    esac
    shift
done
if [[ -z "$version" ]]; then
    version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/version.props" | head -n1)"
fi
[[ -n "$version" ]] || { echo "No <Version> in version.props" >&2; exit 1; }
feed="${feed:-$root/dist/installer-linux}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

rm -rf "$root/publish"
dotnet publish "$root/FrightWorks.Launcher.csproj" -c Release -r linux-x64 --self-contained true \
    -p:PublishSingleFile=true -o "$root/publish"
echo "DONE: $root/publish/FrightWorks-Launcher"

# The program on its own, in a clean folder (publish/ also holds .pdb files): the launcher and the controller library.
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
stage="$work/tarball/FrightWorks-Launcher"
mkdir -p "$stage" "$root/dist"
install -m 755 "$root/publish/FrightWorks-Launcher" "$stage/"
bash "$root/tools/build-sdl.sh" "$stage"

if [[ $appimage -eq 1 ]]; then
    # Before release.txt goes in: with it the launcher would only point at the release page.
    packed="$work/appimage/FrightWorks-Launcher"
    mkdir -p "$work/appimage"
    cp -a "$stage" "$packed"
fi

printf 'FrightWorks Launcher %s. Its settings and games are in $XDG_DATA_HOME/FrightWorks-Launcher (~/.local/share).\n' "$version" \
    > "$stage/release.txt"
tarball="$root/dist/FrightWorks-Launcher-$version-Linux-x64.tar.gz"
tar -C "$work/tarball" --owner=0 --group=0 -czf "$tarball" FrightWorks-Launcher
echo "DONE: $tarball"

if [[ $appimage -eq 1 ]]; then
    # The icon: vpk wants a PNG on Linux. frightworks.ico stores each size as a PNG; the largest becomes the icon.
    python3 - "$root/frightworks.ico" "$work/frightworks.png" <<'PY'
import struct, sys
ico = open(sys.argv[1], "rb").read()
count = struct.unpack_from("<H", ico, 4)[0]
entries = [struct.unpack_from("<BBBBHHII", ico, 6 + 16 * i) for i in range(count)]
width, _, _, _, _, _, size, offset = max(entries, key=lambda e: e[0] or 256)
png = ico[offset:offset + size]
if not png.startswith(b"\x89PNG\r\n\x1a\n"):
    sys.exit(f"{sys.argv[1]}: the largest picture ({width or 256} px) is not stored as a PNG")
open(sys.argv[2], "wb").write(png)
PY

    # vpk (Velopack's packer), a .NET tool, pinned and kept in dist/.vpk.
    vpk_dir="$root/dist/.vpk/$vpk_version"
    vpk="$vpk_dir/vpk"
    if [[ ! -x "$vpk" ]]; then
        dotnet tool install vpk --version "$vpk_version" --tool-path "$vpk_dir"
    fi

    mkdir -p "$feed"
    if [[ $download -eq 1 ]]; then
        # The latest release's Linux package, for the delta. Before the first release with an AppImage vpk finds none
        # and says so (exit 0): the package is then full only. A real failure (no network) stops here, so a release is
        # never made without its delta by accident.
        "$vpk" download github --repoUrl "$repo_url" --channel linux --outputDir "$feed"
    fi
    # The title names the launcher in the desktop's menus once the AppImage is integrated.
    "$vpk" pack --packId FrightWorks-Launcher --packVersion "$version" --packDir "$packed" --mainExe FrightWorks-Launcher \
        --runtime linux-x64 --packTitle 'FrightWorks Launcher' --packAuthors FrightWorks --icon "$work/frightworks.png" \
        --categories Game --outputDir "$feed"
    [[ -f "$feed/FrightWorks-Launcher.AppImage" ]] || { echo "vpk made no FrightWorks-Launcher.AppImage in $feed" >&2; exit 1; }
    echo "DONE: $feed (FrightWorks Launcher $version)"
    ls -l "$feed" | sed 1d | awk '{ printf "  %s  %.0f MB\n", $NF, $5 / 1048576 }'
fi

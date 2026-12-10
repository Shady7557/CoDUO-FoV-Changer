#!/usr/bin/env bash
# Launch CoDUO FoV Changer inside the SAME Steam/Proton session as the game.
# Recommended for Bazzite, SteamOS (Steam Deck), and Steam on any Linux distro.
#
# Usage (Steam > Game > Properties > Launch Options):
#   "/path/to/steam-launch.sh" %command%
#
# Works with both prebuilt GitHub Releases (place this script next to
# "CoDUO FoV Changer.exe" or set CFC_DIR=/path/to/release) and source builds.
#
# How it works: swaps the game .exe in Steam's launch command for a small .bat
# in the game folder that starts CoDUO FoV Changer, launches the game with all
# arguments intact, and closes the changer when the game exits.
set -uo pipefail

ROOT="$(cd "$(dirname "$(readlink -f "$0")")" && pwd)"
EXE_NAME="CoDUO FoV Changer.exe"

find_build_dir() {
    local candidates=(
        "${CFC_DIR:-}"
        "$ROOT"
        "$ROOT/CoDUO FoV Changer/bin/Release"
        "$ROOT/CoDUO FoV Changer/bin/x64/Release"
        "$ROOT/CoDUO FoV Changer/bin/Debug"
    )
    local dir
    for dir in "${candidates[@]}"; do
        if [[ -n "$dir" && -f "$dir/$EXE_NAME" ]]; then
            printf '%s\n' "$dir"
            return 0
        fi
    done
    return 1
}

copy_app_files() {
    local src="$1"
    local dest="$2"
    mkdir -p "$dest"

    # If the script sits directly inside a git checkout alongside the .exe,
    # avoid copying repo metadata and source folders into the Proton prefix.
    if [[ "$src" == "$ROOT" && -d "$ROOT/.git" ]]; then
        local item base
        for item in "$src"/*; do
            [[ -e "$item" ]] || continue
            base="$(basename "$item")"
            case "$base" in
                .git|packages|"CoDUO FoV Changer"|*.sh|*.md|*.sln|LICENSE|HOTFIX)
                    continue
                    ;;
            esac
            cp -Rf "$item" "$dest/"
        done
    else
        cp -Rf "$src"/. "$dest/"
    fi
}

BUILD="$(find_build_dir || true)"
if [[ -z "$BUILD" ]]; then
    echo "steam-launch.sh: '$EXE_NAME' not found (set CFC_DIR or place this script next to it), starting game normally" >&2
    exec "$@"
fi

if [[ -n "${PFX:-}" ]]; then
    PREFIX="$PFX"
elif [[ -n "${STEAM_COMPAT_DATA_PATH:-}" ]]; then
    PREFIX="$STEAM_COMPAT_DATA_PATH/pfx"
elif [[ -n "${WINEPREFIX:-}" ]]; then
    PREFIX="$WINEPREFIX"
else
    PREFIX=""
fi

if [[ -z "$PREFIX" ]]; then
    echo "steam-launch.sh: no Proton/Wine prefix detected, starting game normally" >&2
    exec "$@"
fi

if [[ ! -d "$PREFIX/drive_c" ]]; then
    echo "steam-launch.sh: prefix at '$PREFIX' is not initialized yet — launch the game once first; starting game normally" >&2
    exec "$@"
fi

DEST="$PREFIX/drive_c/CoDUOFoVChanger"
copy_app_files "$BUILD" "$DEST"

args=()
swapped=0
for a in "$@"; do
    base="${a##*/}"
    if (( !swapped )) && [[ "${base,,}" == cod*.exe && -f "$a" ]]; then
        bat="$(dirname -- "$a")/cfc_launch.bat"
        printf '%s\r\n' \
            '@echo off' \
            'cd /d "%~dp0"' \
            'start "" "C:\CoDUOFoVChanger\CoDUO FoV Changer.exe"' \
            "\"%~dp0${base}\" %*" \
            'taskkill /f /im "CoDUO FoV Changer.exe" >nul 2>&1' > "$bat"
        args+=("$bat")
        swapped=1
    else
        args+=("$a")
    fi
done

(( swapped )) || echo "steam-launch.sh: game executable not found in launch command, starting normally" >&2
exec "${args[@]}"

#!/usr/bin/env bash
# Build and/or launch CoDUO FoV Changer inside an existing Proton or Wine prefix.
# Useful for attaching to an already-running game via Protontricks, running in a
# Lutris/Heroic/Bottles/standalone Wine prefix, or building from source on Linux.
#
# For Steam on Bazzite, SteamOS, or desktop Linux, steam-launch.sh is usually
# preferred because it runs inside the same Proton session automatically.
#
# Examples:
#   ./run-linux.sh                                # Steam CoD:UO (AppID 2640)
#   ./run-linux.sh --appid 2620                   # Steam Call of Duty (AppID 2620)
#   APPID=2620 ./run-linux.sh                     # Same via env var
#   ./run-linux.sh --build                        # Build from source, then launch
#   ./run-linux.sh --build-only                   # Build from source and exit
#   ./run-linux.sh --wine --prefix ~/Games/coduo  # Lutris / Heroic / Bottles / Wine
set -euo pipefail

ROOT="$(cd "$(dirname "$(readlink -f "$0")")" && pwd)"
EXE_NAME="CoDUO FoV Changer.exe"

APPID="${APPID:-2640}"
PREFIX="${PFX:-}"
MODE="proton"
DO_BUILD=0
BUILD_ONLY=0
WINE_BIN="${WINE:-wine}"

usage() {
    cat <<'EOF'
Usage: ./run-linux.sh [OPTIONS]

Options:
  --appid ID       Steam AppID (default: 2640 for CoD:UO; use 2620 for CoD 1)
  --prefix PATH    Path to Proton/Wine prefix (overrides auto-detection)
  --wine           Launch directly with Wine instead of Protontricks
                   (for Lutris, Heroic, Bottles, or standalone Wine)
  --build          Build CoDUO FoV Changer from source before launching
  --build-only     Build CoDUO FoV Changer from source and exit
  -h, --help       Show this help message

Environment variables:
  APPID            Steam AppID (default: 2640)
  PFX              Path to Proton/Wine prefix
  WINEPREFIX       Used when --wine is specified and --prefix/PFX is unset
  WINE             Wine binary to invoke in --wine mode (default: wine)
  CFC_DIR          Directory containing a prebuilt "CoDUO FoV Changer.exe"
EOF
}

while [[ $# -gt 0 ]]; do
    case "$1" in
        --appid)
            [[ $# -ge 2 ]] || { echo "Missing value for --appid" >&2; exit 1; }
            APPID="$2"
            shift 2
            ;;
        --prefix)
            [[ $# -ge 2 ]] || { echo "Missing value for --prefix" >&2; exit 1; }
            PREFIX="$2"
            shift 2
            ;;
        --wine)
            MODE="wine"
            shift
            ;;
        --build)
            DO_BUILD=1
            shift
            ;;
        --build-only)
            DO_BUILD=1
            BUILD_ONLY=1
            shift
            ;;
        -h|--help)
            usage
            exit 0
            ;;
        *)
            echo "Unknown option: $1" >&2
            usage >&2
            exit 1
            ;;
    esac
done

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

build_from_source() {
    if [[ ! -f "$ROOT/CoDUO FoV Changer.sln" ]]; then
        echo "Source solution not found at '$ROOT/CoDUO FoV Changer.sln'." >&2
        echo "Download a prebuilt release or run this script from a cloned repository." >&2
        exit 1
    fi

    local build_cmd='nuget restore "CoDUO FoV Changer.sln" >/dev/null && msbuild "CoDUO FoV Changer.sln" -p:Configuration=Release -p:Platform="Any CPU" -v:minimal -nologo'
    local vol_opt=""
    if command -v getenforce >/dev/null 2>&1 && [[ "$(getenforce 2>/dev/null || true)" != "Disabled" ]]; then
        vol_opt=":Z"
    fi

    if command -v msbuild >/dev/null 2>&1 && command -v nuget >/dev/null 2>&1; then
        echo "Building with local Mono (msbuild)..."
        (
            cd "$ROOT"
            nuget restore "CoDUO FoV Changer.sln" >/dev/null
            msbuild "CoDUO FoV Changer.sln" -p:Configuration=Release -p:Platform="Any CPU" -v:minimal -nologo
        )
    elif command -v podman >/dev/null 2>&1; then
        echo "Building with Mono container (podman)..."
        podman run --rm -v "$ROOT:/src${vol_opt}" -w /src docker.io/library/mono:latest bash -c "$build_cmd"
    elif command -v docker >/dev/null 2>&1; then
        echo "Building with Mono container (docker)..."
        docker run --rm -v "$ROOT:/src${vol_opt}" -w /src docker.io/library/mono:latest bash -c "$build_cmd"
    else
        echo "Could not build: none of (msbuild + nuget), podman, or docker were found." >&2
        echo "Install podman/docker/mono, or download a prebuilt release from GitHub Releases." >&2
        exit 1
    fi
}

find_steam_prefix() {
    local appid="$1"
    local steam_roots=(
        "$HOME/.local/share/Steam"
        "$HOME/.steam/steam"
        "$HOME/.steam/root"
        "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam"
        "$HOME/snap/steam/common/.local/share/Steam"
    )
    local root lib vdf candidate

    for root in "${steam_roots[@]}"; do
        [[ -d "$root" ]] || continue

        candidate="$root/steamapps/compatdata/$appid/pfx"
        if [[ -d "$candidate/drive_c" ]]; then
            printf '%s\n' "$candidate"
            return 0
        fi

        vdf="$root/steamapps/libraryfolders.vdf"
        if [[ -f "$vdf" ]]; then
            while IFS= read -r lib; do
                [[ -n "$lib" ]] || continue
                candidate="$lib/steamapps/compatdata/$appid/pfx"
                if [[ -d "$candidate/drive_c" ]]; then
                    printf '%s\n' "$candidate"
                    return 0
                fi
            done < <(sed -n 's/^[[:space:]]*"path"[[:space:]]*"\([^"]*\)".*/\1/p' "$vdf")
        fi
    done

    return 1
}

copy_app_files() {
    local src="$1"
    local dest="$2"
    mkdir -p "$dest"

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
if (( DO_BUILD )) || [[ -z "$BUILD" ]]; then
    build_from_source
    BUILD="$ROOT/CoDUO FoV Changer/bin/Release"
fi

if (( BUILD_ONLY )); then
    echo "Build complete: $BUILD/$EXE_NAME"
    exit 0
fi

if [[ "$MODE" == "wine" ]]; then
    if [[ -z "$PREFIX" ]]; then
        PREFIX="${WINEPREFIX:-$HOME/.wine}"
    fi
    if [[ ! -d "$PREFIX/drive_c" ]]; then
        echo "Wine prefix not found at '$PREFIX' — set --prefix /path/to/prefix or WINEPREFIX." >&2
        exit 1
    fi
    if ! command -v "$WINE_BIN" >/dev/null 2>&1; then
        echo "Wine binary '$WINE_BIN' not found. Install wine or set WINE=/path/to/wine." >&2
        exit 1
    fi

    DEST="$PREFIX/drive_c/CoDUOFoVChanger"
    copy_app_files "$BUILD" "$DEST"
    exec env WINEPREFIX="$PREFIX" "$WINE_BIN" "$DEST/$EXE_NAME"
fi

# Steam / Proton mode via Protontricks
if command -v protontricks-launch >/dev/null 2>&1; then
    LAUNCH=(protontricks-launch)
elif command -v flatpak >/dev/null 2>&1 && flatpak info com.github.Matoking.protontricks >/dev/null 2>&1; then
    LAUNCH=(flatpak run --command=protontricks-launch com.github.Matoking.protontricks)
else
    echo "protontricks not found." >&2
    echo "Install it via Flatpak:  flatpak install flathub com.github.Matoking.protontricks" >&2
    echo "Or use steam-launch.sh in Steam Launch Options (recommended; no protontricks required)." >&2
    exit 1
fi

if [[ -z "$PREFIX" ]]; then
    PREFIX="$(find_steam_prefix "$APPID" || true)"
fi

if [[ -z "$PREFIX" || ! -d "$PREFIX/drive_c" ]]; then
    echo "Proton prefix for AppID $APPID not found." >&2
    echo "Run the game once in Steam first, or pass --prefix /path/to/compatdata/$APPID/pfx" >&2
    exit 1
fi

# Proton runs inside Steam's runtime container, which may not see arbitrary host paths.
# Copy the app into the game's prefix (C:\CoDUOFoVChanger) and launch from there.
DEST="$PREFIX/drive_c/CoDUOFoVChanger"
copy_app_files "$BUILD" "$DEST"

exec "${LAUNCH[@]}" --appid "$APPID" "$DEST/$EXE_NAME"

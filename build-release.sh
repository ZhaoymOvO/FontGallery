#!/usr/bin/env bash
# FontGallery.Avalonia release build script.
#
# Works from Windows (Git Bash) and from Linux. For the requested runtime identifiers
# it publishes two variants of the app:
#   - framework-dependent (needs a .NET 10 runtime installed)
#   - self-contained single-file (bundles the .NET runtime)
#
# Outputs under release/:
#   linux-x64 : <name>.AppImage (self-contained) + <name>-framework-dependent.AppImage
#               <name>-linux-x64(-self-contained)/ + .tar.gz
#   win-x64   : <name>-win-x64(-self-contained)/ + .zip
#
# AppImage generation needs appimagetool (PATH, $APPIMAGETOOL, or it is downloaded to
# ~/.cache/FontGallery/appimagetool when curl is available).
#
# Usage:
#   ./build-release.sh                  # build linux-x64 + win-x64
#   ./build-release.sh --rid=linux-x64  # one RID (repeatable)
#   ./build-release.sh --no-archive     # skip archives (tar.gz/zip/AppImage)
#   ./build-release.sh --appimage-only  # only rebuild AppImages from existing publish dirs
#   ./build-release.sh --help
#
# The legacy VB WinForms build keeps using build-release.cmd.

set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_FILE="$ROOT_DIR/FontGallery.Avalonia/FontGallery.Avalonia.csproj"
RELEASE_DIR="$ROOT_DIR/release"
APP_NAME="FontGallery.Avalonia"
ICON_PNG="$ROOT_DIR/res/icon/icon_256x256.png"
DESKTOP_TEMPLATE="$ROOT_DIR/res/fontgallery.desktop"
APPIMAGE_TOOL_URL="${APPIMAGE_TOOL_URL:-https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage}"

usage() {
    # Print the leading comment block (lines starting with #) of this script.
    awk 'NR > 1 && /^#/ { sub(/^# ?/, ""); print; next } NR > 1 { exit }' "$0"
}

RIDS=()
MAKE_ARCHIVE=1
APPIMAGE_ONLY=0
for arg in "$@"; do
    case "$arg" in
        --rid=*) RIDS+=("${arg#*=}") ;;
        --no-archive) MAKE_ARCHIVE=0 ;;
        --appimage-only) APPIMAGE_ONLY=1 ;;
        -h|--help) usage; exit 0 ;;
        *) echo "[ERROR] Unknown argument: $arg" >&2; usage; exit 1 ;;
    esac
done
if [ "${#RIDS[@]}" -eq 0 ]; then
    RIDS=(linux-x64 win-x64)
fi

if [ ! -f "$PROJECT_FILE" ]; then
    echo "[ERROR] Project file not found: $PROJECT_FILE" >&2
    exit 1
fi
if [ "$APPIMAGE_ONLY" -eq 0 ] && ! command -v dotnet >/dev/null 2>&1; then
    echo "[ERROR] dotnet CLI was not found on PATH." >&2
    exit 1
fi

HOST_OS="$(uname -s)"
case "$HOST_OS" in
    MINGW*|MSYS*|CYGWIN*) IS_WINDOWS_HOST=1 ;;
    *) IS_WINDOWS_HOST=0 ;;
esac

# Git Bash path (/c/Users/...) -> WSL path (/mnt/c/Users/...)
to_wsl_path() {
    echo "$1" | sed -e 's#^/\([a-zA-Z]\)/#/mnt/\L\1/#'
}

VERSION="$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' "$PROJECT_FILE" | head -n 1 | tr -d '\r')"
if [ -z "$VERSION" ]; then
    echo "[ERROR] Could not read <Version> from $PROJECT_FILE" >&2
    exit 1
fi

echo "============================================================"
echo "FontGallery.Avalonia Release Build"
echo "Version : $VERSION"
echo "RIDs    : ${RIDS[*]}"
echo "Output  : $RELEASE_DIR"
echo "============================================================"

mkdir -p "$RELEASE_DIR"

# ---- archive helpers ----

archive_tar_gz() {
    local name="$1"
    rm -f "$RELEASE_DIR/$name.tar.gz"
    tar -czf "$RELEASE_DIR/$name.tar.gz" -C "$RELEASE_DIR" "$name"
    echo "  archive: $RELEASE_DIR/$name.tar.gz"
}

archive_zip() {
    local name="$1"
    local out="$RELEASE_DIR/$name.zip"
    rm -f "$out"
    if command -v zip >/dev/null 2>&1; then
        (cd "$RELEASE_DIR" && zip -qr "$out" "$name")
    elif command -v pwsh >/dev/null 2>&1; then
        local src_win="$RELEASE_DIR/$name" out_win="$out"
        if command -v cygpath >/dev/null 2>&1; then
            src_win="$(cygpath -w "$RELEASE_DIR/$name")"
            out_win="$(cygpath -w "$out")"
        fi
        pwsh -NoProfile -Command "Compress-Archive -LiteralPath '$src_win' -DestinationPath '$out_win' -Force"
    else
        echo "  [note] no zip/pwsh available; skipping $name.zip"
        return 0
    fi
    echo "  archive: $out"
}

# ---- AppImage helpers ----

resolve_appimagetool() {
    if [ -n "${APPIMAGETOOL:-}" ] && [ -x "${APPIMAGETOOL}" ]; then
        echo "$APPIMAGETOOL"
        return 0
    fi
    if command -v appimagetool >/dev/null 2>&1; then
        command -v appimagetool
        return 0
    fi

    local cache_dir="${XDG_CACHE_HOME:-$HOME/.cache}/FontGallery"
    local tool="$cache_dir/appimagetool"
    if [ ! -x "$tool" ]; then
        if ! command -v curl >/dev/null 2>&1; then
            return 1
        fi
        mkdir -p "$cache_dir"
        echo "  downloading appimagetool to $tool ..." >&2
        if ! curl -fsSL -o "$tool" "$APPIMAGE_TOOL_URL"; then
            rm -f "$tool"
            return 1
        fi
        chmod +x "$tool"
    fi
    echo "$tool"
}

# make_appimage <appimage-file-name> <source-dir> <arch>
make_appimage() {
    local out_name="$1"
    local src_dir="$2"
    local arch="$3"
    local tool

    if ! tool="$(resolve_appimagetool)"; then
        echo "  [note] appimagetool not available; skipping $out_name"
        return 0
    fi
    if [ ! -f "$ICON_PNG" ]; then
        echo "  [note] icon missing ($ICON_PNG); skipping $out_name"
        return 0
    fi

    local appdir="$RELEASE_DIR/.AppDir-$APP_NAME"
    local out="$RELEASE_DIR/$out_name"
    rm -rf "$appdir" "$out"
    mkdir -p "$appdir/usr/bin"
    cp -a "$src_dir"/. "$appdir/usr/bin/"
    cp "$ICON_PNG" "$appdir/fontgallery.png"

    cat > "$appdir/AppRun" <<'EOF'
#!/bin/sh
HERE="$(dirname "$(readlink -f "$0")")"
exec "$HERE/usr/bin/FontGallery.Avalonia" "$@"
EOF
    chmod +x "$appdir/AppRun"

    if [ -f "$DESKTOP_TEMPLATE" ]; then
        cp "$DESKTOP_TEMPLATE" "$appdir/fontgallery.desktop"
    else
        cat > "$appdir/fontgallery.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=FontGallery
Comment=Installed system font previewer
Exec=FontGallery.Avalonia
Icon=fontgallery
Terminal=false
Categories=Graphics;Utility;
EOF
    fi

    ARCH="$arch" APPIMAGE_EXTRACT_AND_RUN=1 "$tool" --no-appstream "$appdir" "$out" >/dev/null
    rm -rf "$appdir"
    echo "  appimage: $out"
}

# appimage_arch <rid>: linux-x64 -> x86_64, linux-arm64 -> aarch64
appimage_arch() {
    case "$1" in
        linux-x64) echo "x86_64" ;;
        linux-arm64) echo "aarch64" ;;
        *) echo "${1#*-}" ;;
    esac
}

# ---- main loop ----

for RID in "${RIDS[@]}"; do
    FD_OUT="$RELEASE_DIR/$APP_NAME-$VERSION-$RID"
    SC_OUT="$RELEASE_DIR/$APP_NAME-$VERSION-$RID-self-contained"
    IS_LINUX=0
    case "$RID" in linux-*) IS_LINUX=1 ;; esac
    AIM_ARCH="$(appimage_arch "$RID")"

    echo
    echo "---- $RID ----"

    if [ "$APPIMAGE_ONLY" -eq 0 ]; then
        rm -rf "$FD_OUT" "$SC_OUT"

        echo "[1/2] Framework-dependent publish ($RID)..."
        dotnet publish "$PROJECT_FILE" \
            -c Release \
            -r "$RID" \
            --self-contained false \
            -o "$FD_OUT" \
            -p:DebugType=None \
            -p:DebugSymbols=false \
            --nologo

        echo "[2/2] Self-contained single-file publish ($RID)..."
        dotnet publish "$PROJECT_FILE" \
            -c Release \
            -r "$RID" \
            --self-contained true \
            -o "$SC_OUT" \
            -p:PublishSingleFile=true \
            -p:IncludeNativeLibrariesForSelfExtract=true \
            -p:EnableCompressionInSingleFile=true \
            -p:DebugType=None \
            -p:DebugSymbols=false \
            --nologo

        # When publishing a Linux RID from Windows (Git Bash) the executable bit does not
        # survive; fix it here when we are on a filesystem that supports it, and remind
        # the user otherwise.
        if [ "$IS_LINUX" -eq 1 ]; then
            chmod +x "$SC_OUT/$APP_NAME" "$FD_OUT/$APP_NAME" 2>/dev/null || true
        fi
    fi

    if [ "$IS_LINUX" -eq 1 ] && [ "$MAKE_ARCHIVE" -eq 1 ]; then
        if [ "$IS_WINDOWS_HOST" -eq 1 ]; then
            # appimagetool is a Linux binary: on Windows host delegate the AppImage step
            # to WSL (if available), reusing the just-published directories.
            if command -v wsl >/dev/null 2>&1; then
                WSL_ROOT="$(to_wsl_path "$ROOT_DIR")"
                if wsl -e bash -lc "cd '$WSL_ROOT' && bash build-release.sh --appimage-only --rid=$RID"; then
                    :
                else
                    echo "  [note] WSL AppImage step failed; build AppImages on Linux instead:"
                    echo "         bash build-release.sh --appimage-only --rid=$RID"
                fi
            else
                echo "  [note] Windows host without WSL: AppImages are skipped."
                echo "         On a Linux machine run: bash build-release.sh --appimage-only --rid=$RID"
            fi
        else
            # Self-contained AppImage is the recommended Linux build (bundles .NET).
            make_appimage "$APP_NAME-$VERSION-$AIM_ARCH.AppImage" "$SC_OUT" "$AIM_ARCH"
            # Framework-dependent AppImage (needs a .NET 10 runtime on the machine).
            make_appimage "$APP_NAME-$VERSION-$AIM_ARCH-framework-dependent.AppImage" "$FD_OUT" "$AIM_ARCH"
        fi
    fi

    if [ "$IS_LINUX" -eq 1 ]; then
        if [ "$IS_WINDOWS_HOST" -eq 0 ] && [ "$MAKE_ARCHIVE" -eq 1 ]; then
            archive_tar_gz "$(basename "$FD_OUT")"
            archive_tar_gz "$(basename "$SC_OUT")"
        fi
    elif [ "$MAKE_ARCHIVE" -eq 1 ]; then
        archive_zip "$(basename "$FD_OUT")"
        archive_zip "$(basename "$SC_OUT")"
    fi

    echo "  framework-dependent : $FD_OUT"
    echo "  self-contained      : $SC_OUT"
done

echo
echo "============================================================"
echo "Build succeeded for FontGallery.Avalonia $VERSION (${RIDS[*]})"
echo "============================================================"

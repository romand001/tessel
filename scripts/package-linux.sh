#!/usr/bin/env bash
set -euo pipefail

# Packages native Linux Tessel Desktop Host into:
#   1. Tessel-v<version>-Linux-<arch>.tar.gz   (portable self-contained archive)
#   2. Tessel-v<version>-Linux-<arch>.deb      (Debian/Ubuntu package with desktop integration)
#   3. Tessel-v<version>-Linux-<arch>.AppImage (portable single-file AppImage)

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
VERSION=""
TARGET_ARCH="$(uname -m)"
OUTPUT_DIR="$REPO_ROOT/dist-linux"
SKIP_APPIMAGE=false

while [[ $# -gt 0 ]]; do
  case "$1" in
    --version)
      VERSION="${2#v}"
      shift 2
      ;;
    --arch)
      TARGET_ARCH="$2"
      shift 2
      ;;
    --output-dir)
      OUTPUT_DIR="$2"
      shift 2
      ;;
    --skip-appimage)
      SKIP_APPIMAGE=true
      shift
      ;;
    *)
      echo "Unknown option: $1" >&2
      exit 2
      ;;
  esac
done

if [[ -d "$HOME/.dotnet" && ":$PATH:" != *":$HOME/.dotnet:"* ]]; then
  export PATH="$HOME/.dotnet:$PATH"
fi

if [[ -z "$VERSION" ]]; then
  VERSION="$(sed -n 's|.*<Version>\([^<]*\)</Version>.*|\1|p' "$REPO_ROOT/src/Tessel.Linux.App/Tessel.Linux.App.csproj" | head -n 1 | tr -d '[:space:]')"
  VERSION="${VERSION:-0.7.0}"
fi

case "$TARGET_ARCH" in
  x86_64|amd64|x64)
    DOTNET_RID="linux-x64"
    DEB_ARCH="amd64"
    OUT_ARCH="x86_64"
    ;;
  aarch64|arm64)
    DOTNET_RID="linux-arm64"
    DEB_ARCH="arm64"
    OUT_ARCH="aarch64"
    ;;
  *)
    echo "Unsupported Linux architecture: '$TARGET_ARCH' (expected x86_64 or aarch64)" >&2
    exit 1
    ;;
esac

HOST_ARCH="$(uname -m)"
case "$HOST_ARCH" in
  x86_64|amd64) HOST_APPIMAGE_ARCH="x86_64" ;;
  aarch64|arm64) HOST_APPIMAGE_ARCH="aarch64" ;;
  *) HOST_APPIMAGE_ARCH="$HOST_ARCH" ;;
esac

mkdir -p "$OUTPUT_DIR"
OUTPUT_DIR="$(cd "$OUTPUT_DIR" && pwd)"

STAGE_DIR="$(mktemp -d "${TMPDIR:-/tmp}/tessel-linux-pkg.XXXXXX")"
trap 'rm -rf "$STAGE_DIR"' EXIT

PUBLISH_DIR="$STAGE_DIR/publish"
echo "==> Publishing Tessel Linux Desktop v${VERSION} (${DOTNET_RID}, Composite ReadyToRun)..."
dotnet publish "$REPO_ROOT/src/Tessel.Linux.App/Tessel.Linux.App.csproj" \
  -c Release \
  -r "$DOTNET_RID" \
  --self-contained true \
  -p:PublishReadyToRun=true \
  -p:PublishReadyToRunComposite=true \
  -p:Version="$VERSION" \
  -p:DebugType=None \
  -p:DebugSymbols=false \
  -o "$PUBLISH_DIR" \
  --nologo

# Normalize permissions so shared libs/DLLs are 0644 and the launcher executable is 0755
find "$PUBLISH_DIR" -type d -exec chmod 0755 {} +
find "$PUBLISH_DIR" -type f -exec chmod 0644 {} +
chmod 0755 "$PUBLISH_DIR/Tessel"

# -----------------------------------------------------------------------------
# 1. Portable .tar.gz
# -----------------------------------------------------------------------------
TAR_BASENAME="Tessel-v${VERSION}-Linux-${OUT_ARCH}"
TAR_STAGE="$STAGE_DIR/$TAR_BASENAME"
mkdir -p "$TAR_STAGE"
cp -a "$PUBLISH_DIR/." "$TAR_STAGE/"
cp "$REPO_ROOT/packaging/linux/tessel.desktop" "$TAR_STAGE/tessel.desktop"
cp "$REPO_ROOT/packaging/linux/icons/tessel.svg" "$TAR_STAGE/tessel.svg"
cp "$REPO_ROOT/packaging/linux/icons/tessel-256.png" "$TAR_STAGE/tessel.png"

TAR_OUT="$OUTPUT_DIR/${TAR_BASENAME}.tar.gz"
echo "==> Creating portable tarball: $TAR_OUT"
tar -czf "$TAR_OUT" -C "$STAGE_DIR" "$TAR_BASENAME"
test -s "$TAR_OUT"

# -----------------------------------------------------------------------------
# 2. Debian / Ubuntu .deb package
# -----------------------------------------------------------------------------
DEB_ROOT="$STAGE_DIR/deb-root"
mkdir -p "$DEB_ROOT/DEBIAN" \
         "$DEB_ROOT/opt/tessel" \
         "$DEB_ROOT/usr/bin" \
         "$DEB_ROOT/usr/share/applications" \
         "$DEB_ROOT/usr/share/icons/hicolor/scalable/apps"

cp -a "$PUBLISH_DIR/." "$DEB_ROOT/opt/tessel/"
chmod 0755 "$DEB_ROOT/opt/tessel/Tessel"
ln -s /opt/tessel/Tessel "$DEB_ROOT/usr/bin/tessel"
cp "$REPO_ROOT/packaging/linux/tessel.desktop" "$DEB_ROOT/usr/share/applications/tessel.desktop"
cp "$REPO_ROOT/packaging/linux/icons/tessel.svg" "$DEB_ROOT/usr/share/icons/hicolor/scalable/apps/tessel.svg"

for size in 16 32 48 64 128 256; do
  icon_dir="$DEB_ROOT/usr/share/icons/hicolor/${size}x${size}/apps"
  mkdir -p "$icon_dir"
  cp "$REPO_ROOT/packaging/linux/icons/tessel-${size}.png" "$icon_dir/tessel.png"
done

# Convert SemVer prerelease hyphen (e.g. 0.3.0-rc.1) to Debian tilde (0.3.0~rc.1)
DEB_VERSION="${VERSION//-/\~}"
INSTALLED_KB="$(du -sk "$DEB_ROOT/opt/tessel" | awk '{print $1}')"

cat > "$DEB_ROOT/DEBIAN/control" <<EOF
Package: tessel
Version: ${DEB_VERSION}
Section: utils
Priority: optional
Architecture: ${DEB_ARCH}
Installed-Size: ${INSTALLED_KB}
Maintainer: Tessel Maintainers <https://github.com/romand001/tessel>
Homepage: https://github.com/romand001/tessel
Depends: libc6, libstdc++6, libfontconfig1, libx11-6
Recommends: libnotify-bin, libsecret-tools, xdg-utils
Description: Pure native multi-machine hardware and process monitor
 Tessel monitors your local Linux workstation alongside remote Linux, macOS,
 and Windows machines in a zero-scroll Obsidian Telemetry split-pane workspace.
EOF

chmod 0755 "$DEB_ROOT/DEBIAN"
chmod 0644 "$DEB_ROOT/DEBIAN/control"

DEB_OUT="$OUTPUT_DIR/Tessel-v${VERSION}-Linux-${OUT_ARCH}.deb"
echo "==> Building Debian package: $DEB_OUT"
if dpkg-deb --help 2>&1 | grep -q -- '--root-owner-group'; then
  dpkg-deb --root-owner-group --build "$DEB_ROOT" "$DEB_OUT"
elif command -v fakeroot >/dev/null 2>&1; then
  fakeroot dpkg-deb --build "$DEB_ROOT" "$DEB_OUT"
else
  dpkg-deb --build "$DEB_ROOT" "$DEB_OUT"
fi
test -s "$DEB_OUT"
dpkg-deb --info "$DEB_OUT" >/dev/null

# -----------------------------------------------------------------------------
# 3. Portable .AppImage
# -----------------------------------------------------------------------------
if [[ "$SKIP_APPIMAGE" == "false" ]]; then
  APPDIR="$STAGE_DIR/Tessel.AppDir"
  mkdir -p "$APPDIR/usr/lib/tessel" \
           "$APPDIR/usr/share/applications" \
           "$APPDIR/usr/share/icons/hicolor/256x256/apps" \
           "$APPDIR/usr/share/icons/hicolor/scalable/apps"

  cp -a "$PUBLISH_DIR/." "$APPDIR/usr/lib/tessel/"
  chmod 0755 "$APPDIR/usr/lib/tessel/Tessel"

  cat > "$APPDIR/AppRun" <<'EOF'
#!/usr/bin/env bash
HERE="$(dirname "$(readlink -f "$0")")"
exec "$HERE/usr/lib/tessel/Tessel" "$@"
EOF
  chmod 0755 "$APPDIR/AppRun"

  sed 's|^Exec=.*|Exec=Tessel %U|' "$REPO_ROOT/packaging/linux/tessel.desktop" > "$APPDIR/tessel.desktop"
  cp "$APPDIR/tessel.desktop" "$APPDIR/usr/share/applications/tessel.desktop"
  cp "$REPO_ROOT/packaging/linux/icons/tessel-256.png" "$APPDIR/tessel.png"
  cp "$REPO_ROOT/packaging/linux/icons/tessel-256.png" "$APPDIR/.DirIcon"
  cp "$REPO_ROOT/packaging/linux/icons/tessel-256.png" "$APPDIR/usr/share/icons/hicolor/256x256/apps/tessel.png"
  cp "$REPO_ROOT/packaging/linux/icons/tessel.svg" "$APPDIR/usr/share/icons/hicolor/scalable/apps/tessel.svg"

  TOOLS_CACHE="${TESSEL_APPIMAGE_TOOLS_DIR:-${XDG_CACHE_HOME:-$HOME/.cache}/tessel-appimage-tools}"
  mkdir -p "$TOOLS_CACHE"

  APPIMAGETOOL=""
  if command -v appimagetool >/dev/null 2>&1; then
    APPIMAGETOOL="$(command -v appimagetool)"
  else
    CACHED_TOOL="$TOOLS_CACHE/appimagetool-${HOST_APPIMAGE_ARCH}.AppImage"
    if [[ ! -x "$CACHED_TOOL" ]]; then
      echo "==> Downloading appimagetool (${HOST_APPIMAGE_ARCH})..."
      curl -fsSL "https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-${HOST_APPIMAGE_ARCH}.AppImage" \
        -o "$CACHED_TOOL"
      chmod 0755 "$CACHED_TOOL"
    fi
    APPIMAGETOOL="$CACHED_TOOL"
  fi

  RUNTIME_ARGS=()
  if [[ "$HOST_APPIMAGE_ARCH" != "$OUT_ARCH" ]]; then
    RUNTIME_FILE="$TOOLS_CACHE/runtime-${OUT_ARCH}"
    if [[ ! -s "$RUNTIME_FILE" ]]; then
      echo "==> Downloading AppImage type2-runtime (${OUT_ARCH}) for cross-arch packaging..."
      curl -fsSL "https://github.com/AppImage/type2-runtime/releases/download/continuous/runtime-${OUT_ARCH}" \
        -o "$RUNTIME_FILE"
      chmod 0755 "$RUNTIME_FILE"
    fi
    RUNTIME_ARGS=(--runtime-file "$RUNTIME_FILE")
  fi

  APPIMAGE_OUT="$OUTPUT_DIR/Tessel-v${VERSION}-Linux-${OUT_ARCH}.AppImage"
  echo "==> Building AppImage: $APPIMAGE_OUT"
  APPIMAGE_EXTRACT_AND_RUN=1 ARCH="$OUT_ARCH" "$APPIMAGETOOL" "${RUNTIME_ARGS[@]}" --no-appstream "$APPDIR" "$APPIMAGE_OUT"
  chmod 0755 "$APPIMAGE_OUT"
  test -s "$APPIMAGE_OUT"
fi

echo "==> Linux desktop packaging complete in $OUTPUT_DIR:"
ls -lh "$OUTPUT_DIR"

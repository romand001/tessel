#!/usr/bin/env bash
set -euo pipefail

# Builds and packages Tessel for macOS into Tessel.app, Tessel-macOS.zip, and Tessel-macOS.dmg.
# Defaults to ad-hoc signing (`-`); set TESSEL_CODESIGN_IDENTITY to sign with a Developer ID certificate.

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
MACOS_DIR="$REPO_ROOT/macos"
OUTPUT_DIR="$REPO_ROOT/dist-macos"
VERSION="$(sed -n 's|.*<Version>\([^<]*\)</Version>.*|\1|p' "$REPO_ROOT/src/Tessel.App/Tessel.App.csproj" 2>/dev/null | head -n 1 | tr -d '[:space:]')"
VERSION="${VERSION:-0.7.1}"

while [[ $# -gt 0 ]]; do
    case "$1" in
        --output-dir)
            OUTPUT_DIR="$2"
            shift 2
            ;;
        --version)
            VERSION="$2"
            shift 2
            ;;
        *)
            echo "Unknown argument: $1" >&2
            exit 1
            ;;
    esac
done

mkdir -p "$OUTPUT_DIR"

echo "==> Building Tessel release binary..."
swift build --package-path "$MACOS_DIR" -c release
BIN_PATH="$(swift build --package-path "$MACOS_DIR" -c release --show-bin-path)/Tessel"
if [[ ! -x "$BIN_PATH" ]]; then
    echo "Release binary not found at $BIN_PATH" >&2
    exit 1
fi

WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

# Generate multi-size AppIcon.icns headlessly via CoreGraphics (exact 32x32 Tessel Obsidian die logo)
ICONSET_DIR="$WORK_DIR/AppIcon.iconset"
mkdir -p "$ICONSET_DIR"

echo "==> Generating headless AppIcon.icns..."
swift - "$ICONSET_DIR" <<'SWIFT'
import AppKit
import CoreGraphics
import Foundation

let outDir = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)

func color(_ r: CGFloat, _ g: CGFloat, _ b: CGFloat) -> CGColor {
    CGColor(srgbRed: r / 255.0, green: g / 255.0, blue: b / 255.0, alpha: 1.0)
}

func renderIcon(size px: Int, to url: URL) throws {
    let w = CGFloat(px)
    let h = CGFloat(px)
    let colorSpace = CGColorSpace(name: CGColorSpace.sRGB)!
    guard let ctx = CGContext(
        data: nil, width: px, height: px, bitsPerComponent: 8, bytesPerRow: 0,
        space: colorSpace, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue
    ) else {
        throw NSError(domain: "IconGen", code: 1)
    }

    // Flip to top-left origin matching Tessel.svg / TesselLogoMark.xaml 32x32 coordinate space
    ctx.translateBy(x: 0, y: h)
    ctx.scaleBy(x: w / 32.0, y: -h / 32.0)

    func fillRounded(_ rect: CGRect, radius: CGFloat, fill: CGColor, stroke: CGColor? = nil, lineWidth: CGFloat = 0) {
        let path = CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil)
        ctx.addPath(path)
        ctx.setFillColor(fill)
        ctx.fillPath()
        if let stroke, lineWidth > 0 {
            ctx.addPath(path)
            ctx.setStrokeColor(stroke)
            ctx.setLineWidth(lineWidth)
            ctx.strokePath()
        }
    }

    // Outer Die Substrate Frame (#0E1014 fill, #262B36 border)
    fillRounded(CGRect(x: 1, y: 1, width: 30, height: 30), radius: 6,
                fill: color(0x0E, 0x10, 0x14), stroke: color(0x26, 0x2B, 0x36), lineWidth: 1.5)
    // Left Tall Die Tile (#161920 fill, #38BDF8 border)
    fillRounded(CGRect(x: 5, y: 5, width: 10, height: 22), radius: 2.2,
                fill: color(0x16, 0x19, 0x20), stroke: color(0x38, 0xBD, 0xF8), lineWidth: 1.4)
    // Inner Silicon-Die Accent (#1E3A4C)
    fillRounded(CGRect(x: 7.5, y: 8, width: 5, height: 16), radius: 1.0,
                fill: color(0x1E, 0x3A, 0x4C))
    // Top-Right Cyan Tile (#38BDF8)
    fillRounded(CGRect(x: 17, y: 5, width: 10, height: 10), radius: 2.2,
                fill: color(0x38, 0xBD, 0xF8))
    // Bottom-Right Indigo Tile (#818CF8)
    fillRounded(CGRect(x: 17, y: 17, width: 10, height: 10), radius: 2.2,
                fill: color(0x81, 0x8C, 0xF8))

    guard let image = ctx.makeImage() else { throw NSError(domain: "IconGen", code: 2) }
    let rep = NSBitmapImageRep(cgImage: image)
    guard let png = rep.representation(using: .png, properties: [:]) else {
        throw NSError(domain: "IconGen", code: 3)
    }
    try png.write(to: url)
}

let specs: [(String, Int)] = [
    ("icon_16x16.png", 16),
    ("icon_16x16@2x.png", 32),
    ("icon_32x32.png", 32),
    ("icon_32x32@2x.png", 64),
    ("icon_128x128.png", 128),
    ("icon_128x128@2x.png", 256),
    ("icon_256x256.png", 256),
    ("icon_256x256@2x.png", 512),
    ("icon_512x512.png", 512),
    ("icon_512x512@2x.png", 1024)
]

for (name, px) in specs {
    try renderIcon(size: px, to: outDir.appendingPathComponent(name))
}
SWIFT

ICNS_PATH="$WORK_DIR/AppIcon.icns"
iconutil -c icns "$ICONSET_DIR" -o "$ICNS_PATH"

APP_DIR="$OUTPUT_DIR/Tessel.app"
rm -rf "$APP_DIR"
mkdir -p "$APP_DIR/Contents/MacOS" "$APP_DIR/Contents/Resources"

cp "$BIN_PATH" "$APP_DIR/Contents/MacOS/Tessel"
chmod +x "$APP_DIR/Contents/MacOS/Tessel"
cp "$ICNS_PATH" "$APP_DIR/Contents/Resources/AppIcon.icns"

cat > "$APP_DIR/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleDevelopmentRegion</key>
    <string>en</string>
    <key>CFBundleExecutable</key>
    <string>Tessel</string>
    <key>CFBundleIconFile</key>
    <string>AppIcon</string>
    <key>CFBundleIdentifier</key>
    <string>com.tessel.monitor</string>
    <key>CFBundleInfoDictionaryVersion</key>
    <string>6.0</string>
    <key>CFBundleName</key>
    <string>Tessel</string>
    <key>CFBundleDisplayName</key>
    <string>Tessel</string>
    <key>CFBundlePackageType</key>
    <string>APPL</string>
    <key>CFBundleShortVersionString</key>
    <string>${VERSION}</string>
    <key>CFBundleVersion</key>
    <string>${VERSION}</string>
    <key>LSMinimumSystemVersion</key>
    <string>13.0</string>
    <key>NSHighResolutionCapable</key>
    <true/>
    <key>NSSupportsAutomaticGraphicsSwitching</key>
    <true/>
</dict>
</plist>
PLIST

SIGN_IDENTITY="${TESSEL_CODESIGN_IDENTITY:--}"
echo "==> Signing Tessel.app (identity: $SIGN_IDENTITY)..."
codesign --force --deep --sign "$SIGN_IDENTITY" "$APP_DIR"
codesign --verify --deep --strict "$APP_DIR"

ZIP_PATH="$OUTPUT_DIR/Tessel-macOS.zip"
rm -f "$ZIP_PATH"
echo "==> Creating $ZIP_PATH..."
ditto -c -k --keepParent "$APP_DIR" "$ZIP_PATH"

DMG_STAGE="$WORK_DIR/dmg-stage"
mkdir -p "$DMG_STAGE"
cp -R "$APP_DIR" "$DMG_STAGE/"
ln -s /Applications "$DMG_STAGE/Applications"

DMG_PATH="$OUTPUT_DIR/Tessel-macOS.dmg"
rm -f "$DMG_PATH"
echo "==> Creating $DMG_PATH..."
hdiutil create -volname "Tessel" -srcfolder "$DMG_STAGE" -ov -format UDZO "$DMG_PATH"

ls -lh "$APP_DIR" "$ZIP_PATH" "$DMG_PATH"
echo "==> macOS packaging complete."

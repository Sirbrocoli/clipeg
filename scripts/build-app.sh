#!/bin/bash
# Builds CliPeg.app into ./build without needing Xcode.
# Usage: scripts/build-app.sh [debug|release]
set -euo pipefail
cd "$(dirname "$0")/.."

CONFIG="${1:-release}"
APP="build/CliPeg.app"
# 1.0.2.(1), (2) … between releases; a release is 1.0.2, without the brackets.
VERSION="1.0.2"

# Builds one architecture and prints the binary's path.
# The Command Line Tools for macOS 27 ship an SDK whose SwiftUI needs a macro
# plugin they do not include. If the default SDK fails, fall back to the
# newest macOS 26 SDK installed alongside it.
build_arch() {
  local triple="$1-apple-macosx14.0"
  if [ -z "${SDKROOT:-}" ] && ! swift build -c "$CONFIG" --triple "$triple" >&2; then
    FALLBACK="$(ls -d /Library/Developer/CommandLineTools/SDKs/MacOSX26*.sdk 2>/dev/null | sort -V | tail -1)"
    if [ -z "$FALLBACK" ]; then exit 1; fi
    echo "Retrying with $FALLBACK" >&2
    export SDKROOT="$FALLBACK"
  fi
  if [ -n "${SDKROOT:-}" ]; then swift build -c "$CONFIG" --triple "$triple" >&2; fi
  cp "$(swift build -c "$CONFIG" --triple "$triple" --show-bin-path)/CliPeg" "$OUT/CliPeg-$1"
}

# Apple silicon, from macOS 14 Sonoma onwards: the compression engines in
# Resources/bin are built for it alone. ARCHS="arm64 x86_64" still makes a
# universal app, which on Intel hangs photos without compressing them.
OUT="$(mktemp -d)"
for arch in ${ARCHS:-arm64}; do build_arch "$arch"; done
lipo -create "$OUT"/CliPeg-* -output "$OUT/CliPeg"
BIN="$OUT/CliPeg"

rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/CliPeg"

# Icon
WORK="$(mktemp -d)"
swift scripts/make-icon.swift "$WORK/icon.png"
ICONSET="$WORK/CliPeg.iconset"
mkdir -p "$ICONSET"
for s in 16 32 128 256 512; do
  sips -z $s $s "$WORK/icon.png" --out "$ICONSET/icon_${s}x${s}.png" >/dev/null
  sips -z $((s*2)) $((s*2)) "$WORK/icon.png" --out "$ICONSET/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/CliPeg.icns"
# The menu bar mark (template image, 18 pt and @2x).
cp Sources/CliPeg/Resources/StatusIcon.png Sources/CliPeg/Resources/StatusIcon@2x.png "$APP/Contents/Resources/"
rm -rf "$WORK"

# Translations: one folder per language, listed in Info.plist so macOS knows
# which languages the app speaks.
# Every language in Sources/CliPeg/Resources goes in, unless APP_LANGUAGES
# names some (for example APP_LANGUAGES="ko en"). English is the fallback for
# a Mac set to a language the app does not have.
LANGUAGES=""
ALL_LANGUAGES=$(cd Sources/CliPeg/Resources && ls -d *.lproj | sed 's/\.lproj$//')
for lang in ${APP_LANGUAGES:-$ALL_LANGUAGES}; do
  dir="Sources/CliPeg/Resources/$lang.lproj"
  cp -R "$dir" "$APP/Contents/Resources/"
  LANGUAGES="$LANGUAGES<string>$(basename "$dir" .lproj)</string>"
done

# The compression engines (scripts/fetch-engines.sh).
if [ ! -x Resources/bin/ffmpeg ]; then
  echo "Resources/bin is empty: run scripts/fetch-engines.sh first" >&2
  exit 1
fi
cp -R Resources/bin "$APP/Contents/Resources/bin"

# Leave out the build machine's folder: the debug map in the app binary and
# the build folders written into the engines (scripts/scrub-paths.py).
strip -S "$APP/Contents/MacOS/CliPeg"
ENGINES=$(find "$APP/Contents/Resources/bin" -type f)
/usr/bin/python3 scripts/scrub-paths.py "$APP/Contents/MacOS/CliPeg" $ENGINES

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>CliPeg</string>
  <key>CFBundleDisplayName</key><string>CliPeg</string>
  <key>CFBundleIdentifier</key><string>io.github.sirbrocoli.clipeg</string>
  <key>CFBundleExecutable</key><string>CliPeg</string>
  <key>CFBundleIconFile</key><string>CliPeg</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>${VERSION}</string>
  <key>CFBundleVersion</key><string>2</string>
  <key>NSHumanReadableCopyright</key><string>© 2026 수박소프트. MIT License.</string>
  <key>CFBundleDevelopmentRegion</key><string>en</string>
  <key>CFBundleLocalizations</key><array>${LANGUAGES}</array>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>LSUIElement</key><true/>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSDesktopFolderUsageDescription</key>
  <string>CliPeg watches the folder where macOS saves your screenshots so it can hang them on the garland.</string>
  <key>NSDocumentsFolderUsageDescription</key>
  <string>CliPeg watches the folder you chose so it can hang new images on the garland.</string>
  <key>NSDownloadsFolderUsageDescription</key>
  <string>CliPeg watches the folder you chose so it can hang new images on the garland.</string>
  <key>NSServices</key>
  <array>
    <dict>
      <key>NSMenuItem</key><dict><key>default</key><string>Hang on CliPeg</string></dict>
      <key>NSMessage</key><string>hangOnLine</string>
      <key>NSPortName</key><string>CliPeg</string>
      <key>NSRequiredContext</key><dict/>
      <key>NSSendFileTypes</key><array><string>public.image</string><string>public.plain-text</string><string>public.rtf</string></array>
    </dict>
    <dict>
      <key>NSMenuItem</key><dict><key>default</key><string>Compress with CliPeg</string></dict>
      <key>NSMessage</key><string>compressWithCliPeg</string>
      <key>NSPortName</key><string>CliPeg</string>
      <key>NSRequiredContext</key><dict/>
      <key>NSSendFileTypes</key><array><string>public.image</string><string>public.movie</string><string>com.adobe.pdf</string><string>public.folder</string></array>
    </dict>
  </array>
</dict>
</plist>
PLIST

# Sign with a Developer ID when one is in the keychain (or SIGN_IDENTITY is
# set), with the hardened runtime and a secure timestamp that notarization
# requires. Without one, sign ad hoc so the app still runs locally.
IDENTITY="${SIGN_IDENTITY:-$(security find-identity -v -p codesigning 2>/dev/null | awk -F'"' '/Developer ID Application/{print $2; exit}')}"
# The engines changed above, so each gets a fresh signature first.
for f in $ENGINES; do
  if file "$f" | grep -q Mach-O; then
    if [ -n "$IDENTITY" ]; then
      codesign --force --options runtime --timestamp --sign "$IDENTITY" "$f"
    else
      codesign --force --sign - "$f"
    fi
  fi
done
if [ -n "$IDENTITY" ]; then
  codesign --force --options runtime --timestamp --sign "$IDENTITY" "$APP"
  echo "Signed with $IDENTITY"
else
  codesign --force --deep --sign - "$APP" >/dev/null
  echo "Signed ad hoc (no Developer ID found)"
fi
if grep -r -l -a -F "$HOME" "$APP"; then
  echo "The files above still hold $HOME" >&2
  exit 1
fi
echo "Built $APP"

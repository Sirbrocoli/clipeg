#!/bin/bash
# Builds CliPeg.app and packs it into a disk image for releases.
# Usage: scripts/make-dmg.sh
set -euo pipefail
cd "$(dirname "$0")/.."

scripts/build-app.sh release
VERSION="$(/usr/libexec/PlistBuddy -c 'Print CFBundleShortVersionString' build/CliPeg.app/Contents/Info.plist)"
case "$VERSION" in *"("*)
  echo "$VERSION is between releases: take the brackets off in build-app.sh and CliPeg.csproj, build and test again, then make the image." >&2; exit 1 ;;
esac
DMG="build/CliPeg-$VERSION.dmg"
NAME="CliPeg"

WORK="$(mktemp -d)"
STAGE="$WORK/stage"
mkdir -p "$STAGE/.background"
cp -R build/CliPeg.app "$STAGE/"
ln -s /Applications "$STAGE/Applications"
swift scripts/make-dmg-background.swift "$WORK/bg1x.png" 1
swift scripts/make-dmg-background.swift "$WORK/bg2x.png" 2
# One TIFF holding both resolutions, so the window is sharp on Retina.
tiffutil -cathidpicheck "$WORK/bg1x.png" "$WORK/bg2x.png" -out "$STAGE/.background/background.tiff" >/dev/null

RW="$WORK/rw.dmg"
hdiutil create -quiet -srcfolder "$STAGE" -volname "$NAME" -fs HFS+ -format UDRW -size 60m "$RW"
MOUNT="$(hdiutil attach -readwrite -noverify -noautoopen "$RW" | awk -F'\t' '/\/Volumes\//{print $NF}')"

# Tiling window managers resize the window, and Finder would save that size
# into the image. Pause AeroSpace while laying it out, if it is running.
if command -v aerospace >/dev/null && pgrep -qx AeroSpace; then
  aerospace enable off
  trap 'aerospace enable on' EXIT
fi

# Another disk called CliPeg is open, such as a downloaded release: Finder
# would lay that one out instead. LAYOUT takes the .DS_Store of an earlier image.
if [ -z "${LAYOUT:-}" ] && [ "$MOUNT" != "/Volumes/$NAME" ]; then
  echo "Another disk named $NAME is open. Eject it, or set LAYOUT to the .DS_Store of an earlier image." >&2
  hdiutil detach -quiet "$MOUNT"; exit 1
fi

# Lay out the window. Needs permission to control Finder; without it the
# image still works, just with Finder's default layout.
[ -n "${LAYOUT:-}" ] && cp "$LAYOUT" "$MOUNT/.DS_Store" || osascript <<OSA || echo "Finder layout skipped"
tell application "Finder"
  tell disk "$NAME"
    open
    set current view of container window to icon view
    set toolbar visible of container window to false
    set statusbar visible of container window to false
    set the bounds of container window to {200, 120, 800, 528}
    set opts to the icon view options of container window
    set arrangement of opts to not arranged
    set icon size of opts to 112
    set text size of opts to 13
    set background picture of opts to file ".background:background.tiff"
    set position of item "CliPeg.app" of container window to {160, 178}
    set position of item "Applications" of container window to {440, 178}
    -- Size last: Finder can resize the window while it applies the options.
    set the bounds of container window to {200, 120, 800, 528}
    update without registering applications
    delay 1
    set the bounds of container window to {200, 120, 800, 528}
    delay 1
    close
  end tell
end tell
OSA

chmod -Rf go-w "$MOUNT" || true
# Finder saves the layout a moment after the window closes.
for _ in $(seq 30); do [ -f "$MOUNT/.DS_Store" ] && break; sleep 1; done
sync
# Finder writes this Mac's disk ID and temporary folder into .DS_Store. Blank
# them and pack a new image from the files: the working image also keeps
# deleted data and a log of file changes.
if [ -f "$MOUNT/.DS_Store" ]; then
  cp "$MOUNT/.DS_Store" "$STAGE/.DS_Store"
  /usr/bin/python3 scripts/scrub-dsstore.py "$STAGE/.DS_Store"
elif [ -z "${ALLOW_NO_LAYOUT:-}" ]; then
  echo "Finder saved no window layout. Run again, or set ALLOW_NO_LAYOUT=1 to go without." >&2
  hdiutil detach -quiet "$MOUNT"; exit 1
fi
hdiutil detach -quiet "$MOUNT"
mkdir -p "$STAGE/.fseventsd"
touch "$STAGE/.fseventsd/no_log"
chmod -Rf go-w "$STAGE" || true
hdiutil create -quiet -srcfolder "$STAGE" -volname "$NAME" -fs HFS+ -format UDZO -imagekey zlib-level=9 "$WORK/final.dmg"
# Look through the whole finished image; stop if anything of this Mac is left.
hdiutil convert -quiet "$WORK/final.dmg" -format UDTO -o "$WORK/check"
/usr/bin/python3 scripts/scrub-dsstore.py --check "$WORK/check.cdr" "$WORK/final.dmg"
mv -f "$WORK/final.dmg" "$DMG"
rm -rf "$WORK"
echo "Built $DMG"

# Sign the disk image, send it to Apple for notarization and staple the
# ticket, so it opens without warnings even offline. Needs a Developer ID and
# notary credentials stored with:
#   xcrun notarytool store-credentials clipeg-notary --apple-id ... --team-id ...
IDENTITY="${SIGN_IDENTITY:-$(security find-identity -v -p codesigning 2>/dev/null | awk -F'"' '/Developer ID Application/{print $2; exit}')}"
PROFILE="${NOTARY_PROFILE:-clipeg-notary}"
if [ -n "$IDENTITY" ]; then
  codesign --force --timestamp --sign "$IDENTITY" "$DMG"
  if xcrun notarytool history --keychain-profile "$PROFILE" >/dev/null 2>&1; then
    echo "Notarizing, this usually takes a few minutes..."
    xcrun notarytool submit "$DMG" --keychain-profile "$PROFILE" --wait
    xcrun stapler staple "$DMG"
    spctl --assess --type open --context context:primary-signature --verbose=2 "$DMG"
  else
    echo "No notary credentials in profile $PROFILE: the image is signed but not notarized."
  fi
fi

# The same image under a name without the version, uploaded to every release
# beside the versioned one, so this link always downloads the newest:
#   https://github.com/Sirbrocoli/clipeg/releases/latest/download/CliPeg.dmg
LATEST="$(dirname "$DMG")/CliPeg.dmg"
cp -f "$DMG" "$LATEST"
echo "Copied to $LATEST. Publish both:"
echo "  gh release create v$VERSION \"$DMG\" \"$LATEST\" ..."

# Keep the Homebrew cask in step: new version and the checksum of this image.
# Set TAP_DIR to the tap checkout; nothing is committed or pushed here, so the
# cask never points at a release that is not on GitHub yet.
TAP_DIR="${TAP_DIR:-$HOME/homebrew-tap}"
CASK="$TAP_DIR/Casks/clipeg.rb"
if [ -f "$CASK" ]; then
  SHA="$(shasum -a 256 "$DMG" | awk '{print $1}')"
  sed -i '' -E "s/^  version \".*\"/  version \"$VERSION\"/; s/^  sha256 \".*\"/  sha256 \"$SHA\"/" "$CASK"
  echo "Updated $CASK to $VERSION ($SHA)"
  echo "After publishing the release: commit and push the tap."
else
  echo "No Homebrew cask at $CASK, skipped."
fi

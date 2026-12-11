#!/bin/bash
# Makes both Mac downloads, Thawline-Mac.dmg and Thawline-Mac.zip.
#   bash macos/release.sh APP OUTPUT_DIR                                   not signed for other Macs (they will warn)
#   MAC_SIGN_IDENTITY='Developer ID Application: …' bash macos/release.sh APP OUTPUT_DIR [--keychain-profile PROFILE]
# With a Developer ID identity the app is signed; add notarytool's sign-in options and Apple notarizes it too.
set -euo pipefail

if [[ $# -lt 2 ]]; then
  echo "Usage: [MAC_SIGN_IDENTITY='Developer ID Application: …'] bash macos/release.sh APP OUTPUT_DIR [--keychain-profile PROFILE]" >&2
  exit 2
fi
source_app=$1
mkdir -p "$2"
output=$(cd "$2" && pwd)
shift 2
scripts=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d "$output/.mac-release.XXXXXXXX")
trap 'rm -rf "$work"' EXIT
app="$work/Thawline.app"
dmg="$work/Thawline-Mac.dmg"
zip="$work/Thawline-Mac.zip"
identity=${MAC_SIGN_IDENTITY:-}

notarize() {
  local file=$1 id
  shift
  xcrun notarytool submit "$file" "$@" --wait --output-format plist > "$work/result.plist"
  id=$(plutil -extract id raw -o - "$work/result.plist")
  if [[ $(plutil -extract status raw -o - "$work/result.plist") != Accepted ]]; then
    xcrun notarytool log "$id" "$@" >&2 || true
    return 1
  fi
}

# uv runs the installer script with its own dependencies; without it, use a Python that has dmgbuild and Pillow
installer() {
  if command -v uv >/dev/null; then uv run --script "$scripts/installer.py" "$@"
  else python3 "$scripts/installer.py" "$@"; fi
}

ditto "$source_app" "$app"
xattr -cr "$app"
if [[ -n $identity ]]; then
  python3 "$scripts/sign_app.py" "$app" "$identity"
  if [[ $# -gt 0 ]]; then
    ditto -c -k --keepParent "$app" "$work/game.zip"
    notarize "$work/game.zip" "$@"
    xcrun stapler staple "$app"
  fi
else
  # an ad-hoc signature, so Apple silicon Macs will run it once the person allows it
  codesign --force --deep --sign - "$app"
fi
ditto -c -k --sequesterRsrc --keepParent "$app" "$zip"
installer "$app" "$dmg"
if [[ -n $identity ]]; then
  codesign --force --timestamp --identifier com.nearbycoder.thawline.dmg --sign "$identity" "$dmg"
  if [[ $# -gt 0 ]]; then
    notarize "$dmg" "$@"
    xcrun stapler staple "$dmg"
    spctl --assess --type open --context context:primary-signature --verbose=2 "$dmg"
  else
    echo "Signed, but not notarized. Macs will warn people the first time they open it."
  fi
  codesign --verify --strict "$dmg"
else
  echo "Not signed with a Developer ID. People open it with System Settings > Privacy & Security > Open Anyway."
fi
mv -f "$zip" "$dmg" "$output/"
echo "Mac downloads are ready in $output"

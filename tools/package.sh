#!/usr/bin/env bash
# Packs the builds in builds/ into the files of a GitHub release, with the names the website links to:
#   Thawline-Mac.dmg  Thawline-Mac.zip  Thawline-Windows.zip  Thawline-Linux.tar.gz  Thawline-x86_64.AppImage
#   Thawline-Android.apk  Thawline-Web.zip  Thawline-iOS.zip
#
#   bash tools/package.sh [OUT_DIR]          (default: out)
#
# A platform that hasn't been built is skipped. The Mac files come from macos/release.sh, which signs with
# MAC_SIGN_IDENTITY and notarizes with MAC_KEYCHAIN_PROFILE when they're set. The AppImage needs mksquashfs
# (brew install squashfs, or apt install squashfs-tools) and downloads the AppImage runtime from GitHub.
set -euo pipefail
cd "$(dirname "$0")/.."
B=builds
OUT=${1:-out}
mkdir -p "$OUT" && OUT=$(cd "$OUT" && pwd)
export COPYFILE_DISABLE=1 # no ._ files from macOS in the archives
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
made=()

# Copies a build without its debug symbols (the DoNotShip folders) and Finder files.
stage() {
  mkdir -p "$2"
  (cd "$1" && tar -cf - --exclude='*_DoNotShip' --exclude='.DS_Store' .) | (cd "$2" && tar -xf -)
}

# Writes a tar.gz whose files belong to root, so unpacking it never keeps the packer's user id.
targz() {
  if tar --version | grep -q GNU; then
    tar --owner=0 --group=0 --numeric-owner -czf "$1" -C "$2" "$3"
  else
    tar --uid 0 --gid 0 --uname root --gname root --no-xattrs --no-mac-metadata -czf "$1" -C "$2" "$3"
  fi
}

if [ -d "$B/mac/Thawline.app" ] && [ "$(uname)" = Darwin ]; then
  bash macos/release.sh "$B/mac/Thawline.app" "$OUT" ${MAC_KEYCHAIN_PROFILE:+--keychain-profile "$MAC_KEYCHAIN_PROFILE"}
  made+=(Thawline-Mac.dmg Thawline-Mac.zip)
fi

if [ -d "$B/windows" ]; then
  stage "$B/windows" "$tmp/windows"
  rm -f "$OUT/Thawline-Windows.zip"
  (cd "$tmp/windows" && zip -qrX "$OUT/Thawline-Windows.zip" .)
  made+=(Thawline-Windows.zip)
fi

if [ -d "$B/linux" ]; then
  # one Thawline/ folder, so unpacking doesn't spill files into the current folder
  stage "$B/linux" "$tmp/tar/Thawline"
  chmod +x "$tmp/tar/Thawline/Thawline.x86_64"
  targz "$OUT/Thawline-Linux.tar.gz" "$tmp/tar" Thawline
  made+=(Thawline-Linux.tar.gz)

  if command -v mksquashfs >/dev/null; then
    app="$tmp/AppDir"
    stage "$B/linux" "$app"
    chmod +x "$app/Thawline.x86_64"
    printf '%s\n' \
      '#!/bin/sh' \
      'HERE="${APPDIR:-$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)}"' \
      'cd "$HERE" || exit 1' \
      'exec "$HERE/Thawline.x86_64" "$@"' >"$app/AppRun"
    chmod +x "$app/AppRun"
    printf '%s\n' \
      '[Desktop Entry]' \
      'Type=Application' \
      'Name=Thawline' \
      'Comment=Twelve million blocks of ice. One sleeping sun.' \
      'Exec=Thawline.x86_64' \
      'Icon=thawline' \
      'Categories=Game;' \
      'Terminal=false' >"$app/thawline.desktop"
    cp site/img/icon.png "$app/thawline.png"
    cp site/img/icon.png "$app/.DirIcon"
    curl -fsSL -o "$tmp/runtime" https://github.com/AppImage/type2-runtime/releases/download/continuous/runtime-x86_64
    mksquashfs "$app" "$tmp/payload" -root-owned -noappend -no-xattrs -comp gzip -b 131072 -quiet -no-progress
    cat "$tmp/runtime" "$tmp/payload" >"$OUT/Thawline-x86_64.AppImage"
    chmod +x "$OUT/Thawline-x86_64.AppImage"
    made+=(Thawline-x86_64.AppImage)
  else
    echo "Skipped the AppImage: mksquashfs isn't installed."
  fi
fi

if [ -f "$B/android/Thawline.apk" ]; then
  cp "$B/android/Thawline.apk" "$OUT/Thawline-Android.apk"
  made+=(Thawline-Android.apk)
fi

if [ -f "$B/webgl/index.html" ]; then
  # index.html at the top, because the website unpacks this zip into /play/
  rm -f "$OUT/Thawline-Web.zip"
  (cd "$B/webgl" && zip -qrX "$OUT/Thawline-Web.zip" . -x '.DS_Store' '*/.DS_Store')
  made+=(Thawline-Web.zip)
fi

if [ -d "$B/ios" ]; then
  rm -f "$OUT/Thawline-iOS.zip"
  (cd "$B" && zip -qryX "$OUT/Thawline-iOS.zip" ios -x 'ios/*_DoNotShip/*' '*/.DS_Store')
  made+=(Thawline-iOS.zip)
fi

echo
echo "In $OUT:"
for f in "${made[@]}"; do printf '  %-26s %s\n' "$f" "$(du -h "$OUT/$f" | cut -f1)"; done

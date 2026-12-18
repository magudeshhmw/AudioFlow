#!/usr/bin/env bash
# AudioFlow: install and open the ready-made Android app from a Mac or Linux computer. Nothing to build.
#
#   curl -fsSL https://raw.githubusercontent.com/magudeshhmw/AudioFlow/main/scripts/install.sh | bash
#
# Downloads the latest APK to ~/Downloads, and if an Android phone is connected by USB (USB debugging on)
# installs and opens it there. There is no macOS desktop app yet: the desktop app is Windows-only.
set -euo pipefail
REPO="magudeshhmw/AudioFlow"
OS="$(uname -s)"
step() { printf '\n\033[36m== %s ==\033[0m\n' "$1"; }
ok()   { printf '   \033[32m%s\033[0m\n' "$1"; }
warn() { printf '   \033[33m%s\033[0m\n' "$1"; }
case "$OS" in Darwin) KIND=darwin;; Linux) KIND=linux;; *) echo "On Windows use: irm https://raw.githubusercontent.com/$REPO/main/scripts/install.ps1 | iex"; exit 1;; esac

step "AudioFlow for Android"
JSON="$(curl -fsSL -H 'User-Agent: AudioFlow-installer' "https://api.github.com/repos/$REPO/releases/latest" 2>/dev/null || true)"
URL="$(printf '%s' "$JSON" | grep -oE '"browser_download_url": *"[^"]+\.apk"' | head -1 | sed -E 's/.*"(https[^"]+)"/\1/' || true)"
URL="${URL:-https://github.com/$REPO/releases/download/v1.0.0/AudioFlow-0.7.0.apk}"
mkdir -p "$HOME/Downloads"; APK="$HOME/Downloads/$(basename "$URL")"
echo "   Downloading $(basename "$URL")..."
curl -fsSL -o "$APK" "$URL"
ok "Saved: $APK"

ADB="$(command -v adb || true)"
for c in "$HOME/Library/Android/sdk/platform-tools/adb" "$HOME/Android/Sdk/platform-tools/adb" "$HOME/.audioflow/platform-tools/adb"; do
  [ -z "$ADB" ] && [ -x "$c" ] && ADB="$c"
done
if [ -z "$ADB" ]; then
  echo "   Getting Google's adb tool (to install on a USB phone)..."
  TMP="$(mktemp -d)"; mkdir -p "$HOME/.audioflow"
  curl -fsSL -o "$TMP/pt.zip" "https://dl.google.com/android/repository/platform-tools-latest-$KIND.zip"
  rm -rf "$HOME/.audioflow/platform-tools"
  if command -v unzip >/dev/null 2>&1; then unzip -q "$TMP/pt.zip" -d "$HOME/.audioflow"
  else python3 -c 'import sys,zipfile,os
z=zipfile.ZipFile(sys.argv[1])
for i in z.infolist():
    p=z.extract(i,sys.argv[2]); m=(i.external_attr>>16)&0o777
    if m: os.chmod(p,m)' "$TMP/pt.zip" "$HOME/.audioflow"; fi
  rm -rf "$TMP"; ADB="$HOME/.audioflow/platform-tools/adb"
fi

if ! "$ADB" devices 2>/dev/null | grep -q $'\tdevice$'; then
  warn "No phone connected by USB. Either:"
  warn " - connect the phone (Developer options > USB debugging on, accept the prompt) and run this again, or"
  warn " - open this link on the phone and install it:  $URL"
else
  OUT="$("$ADB" install -r "$APK" 2>&1 || true)"
  if echo "$OUT" | grep -q Success; then
    "$ADB" shell am start -n com.audioflow.app/.MainActivity >/dev/null 2>&1 || true
    ok "Installed and opened AudioFlow on the phone."
  elif echo "$OUT" | grep -q INSTALL_FAILED_UPDATE_INCOMPATIBLE; then
    warn "The phone has a self-built AudioFlow (different signing key). Uninstall it on the phone, then run this again."
  else echo "$OUT"; warn "Installing on the phone failed. Open this link on the phone instead: $URL"; fi
fi

if [ "$OS" = "Darwin" ]; then
  echo
  warn "AudioFlow's desktop app is Windows-only; there is no Mac version yet."
  warn "To play on several outputs from a Mac: Audio MIDI Setup > + > Create Multi-Output Device."
fi
printf '\n\033[32mDone.\033[0m\n'

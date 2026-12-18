#!/usr/bin/env bash
# AudioFlow: one command on macOS or Linux. Installs the tools, clones the code, builds the Android app,
# and installs + opens it on a phone connected by USB (USB debugging on).
#
#   /bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/magudeshhmw/AudioFlow/main/scripts/dev-setup.sh)"
#
# Options (environment variables):
#   AUDIOFLOW_BRANCH=main            branch to check out
#   AUDIOFLOW_DIR=$HOME/AudioFlow    where the code goes
#   AUDIOFLOW_TEST=1                 also run the Android unit tests
#
# The Windows desktop app needs Windows; there is no macOS desktop app yet. On a Mac, macOS's built-in
# "Multi-Output Device" (Audio MIDI Setup) plays to several outputs meanwhile.
set -euo pipefail

BRANCH="${AUDIOFLOW_BRANCH:-main}"
DIR="${AUDIOFLOW_DIR:-$HOME/AudioFlow}"
REPO="${AUDIOFLOW_REPO:-https://github.com/magudeshhmw/AudioFlow.git}"
OS="$(uname -s)"
unzip_to() { # zip, folder: uses unzip, or Python when unzip isn't installed
  if command -v unzip >/dev/null 2>&1; then unzip -q "$1" -d "$2"; else python3 -c 'import sys,zipfile,os
z=zipfile.ZipFile(sys.argv[1])
for i in z.infolist():
    p=z.extract(i,sys.argv[2]); m=(i.external_attr>>16)&0o777
    if m: os.chmod(p,m)' "$1" "$2"; fi
}
step() { printf '\n\033[36m== %s ==\033[0m\n' "$1"; }
ok()   { printf '   \033[32m%s\033[0m\n' "$1"; }
warn() { printf '   \033[33m%s\033[0m\n' "$1"; }

# ── 1. Package manager + Git ─────────────────────────────────────────────
step "1. Tools"
if [ "$OS" = "Darwin" ]; then
  if ! command -v brew >/dev/null 2>&1; then
    echo "   Installing Homebrew (it asks for your Mac password)..."
    /bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)"
    for b in /opt/homebrew/bin/brew /usr/local/bin/brew; do [ -x "$b" ] && eval "$("$b" shellenv)" && break; done
  fi
  command -v git >/dev/null 2>&1 || brew install git
elif [ "$OS" = "Linux" ]; then
  # only git and curl are required (most distributions have them); everything else goes into your home folder
  if ! command -v git >/dev/null 2>&1 || ! command -v curl >/dev/null 2>&1; then
    if command -v apt-get >/dev/null 2>&1; then sudo apt-get update -y && sudo apt-get install -y git curl
    elif command -v dnf >/dev/null 2>&1; then sudo dnf install -y git curl
    else echo "Install git and curl, then run this again."; exit 1; fi
  fi
else
  echo "This script is for macOS and Linux. On Windows use scripts/dev-setup.ps1."; exit 1
fi
ok "$(git --version)"

# ── 2. Code ──────────────────────────────────────────────────────────────
step "2. Code ($BRANCH) -> $DIR"
if [ -d "$DIR/.git" ]; then
  git -C "$DIR" fetch --prune origin
  git -C "$DIR" checkout "$BRANCH"
  git -C "$DIR" pull --ff-only origin "$BRANCH" || { echo "Couldn't update: local changes in $DIR. Commit or remove them, or set AUDIOFLOW_DIR to a new folder."; exit 1; }
elif [ -d "$DIR" ] && [ -n "$(ls -A "$DIR" 2>/dev/null)" ]; then
  echo "$DIR exists and isn't an AudioFlow clone. Set AUDIOFLOW_DIR to an empty folder."; exit 1
else
  git clone --branch "$BRANCH" "$REPO" "$DIR"
fi
ok "Code ready ($(git -C "$DIR" rev-parse --short HEAD))"

# ── 3. Java 17 ───────────────────────────────────────────────────────────
step "3. Java 17"
find_jdk() {
  for j in "${JAVA_HOME:-}" "/Applications/Android Studio.app/Contents/jbr/Contents/Home" \
           "$HOME/Applications/Android Studio.app/Contents/jbr/Contents/Home" "/opt/android-studio/jbr" "$HOME/android-studio/jbr"; do
    [ -n "$j" ] && [ -x "$j/bin/java" ] && "$j/bin/java" -version 2>&1 | grep -qE 'version "(17|21)' && { echo "$j"; return; }
  done
  if [ "$OS" = "Darwin" ] && /usr/libexec/java_home -v 17 >/dev/null 2>&1; then /usr/libexec/java_home -v 17; return; fi
  for j in /usr/lib/jvm/*17* "$HOME/.audioflow/jdk-17"; do [ -x "$j/bin/java" ] && { echo "$j"; return; }; done
}
JDK="$(find_jdk || true)"
if [ -z "$JDK" ]; then
  if [ "$OS" = "Darwin" ]; then brew install --cask temurin@17
  else
    # portable Eclipse Temurin 17 in ~/.audioflow (no admin rights needed)
    ARCH="$(uname -m)"; case "$ARCH" in x86_64|amd64) ARCH=x64;; aarch64|arm64) ARCH=aarch64;; esac
    echo "   Downloading Java 17 (Eclipse Temurin) into ~/.audioflow/jdk-17 ..."
    mkdir -p "$HOME/.audioflow/jdk-17"
    curl -fsSL "https://api.adoptium.net/v3/binary/latest/17/ga/linux/$ARCH/jdk/hotspot/normal/eclipse" | tar -xz -C "$HOME/.audioflow/jdk-17" --strip-components=1
  fi
  JDK="$(find_jdk || true)"
fi
[ -n "$JDK" ] || { echo "Java 17 didn't install. Install Android Studio and run this again."; exit 1; }
export JAVA_HOME="$JDK" PATH="$JDK/bin:$PATH"
ok "Java at $JDK"

# ── 4. Android SDK ───────────────────────────────────────────────────────
step "4. Android SDK"
if [ -z "${ANDROID_HOME:-}" ]; then
  if [ "$OS" = "Darwin" ]; then ANDROID_HOME="$HOME/Library/Android/sdk"; else ANDROID_HOME="$HOME/Android/Sdk"; fi
fi
export ANDROID_HOME
SDKM="$(ls "$ANDROID_HOME"/cmdline-tools/*/bin/sdkmanager 2>/dev/null | head -1 || true)"
if [ -z "$SDKM" ]; then
  echo "   Downloading Google's Android command-line tools..."
  KIND=linux; [ "$OS" = "Darwin" ] && KIND=mac
  VER="$(curl -fsSL https://dl.google.com/android/repository/repository2-3.xml | grep -oE "commandlinetools-$KIND-[0-9]+_latest.zip" | grep -oE '[0-9]+' | sort -n | tail -1 || true)"
  VER="${VER:-13114758}"
  TMP="$(mktemp -d)"
  curl -fsSL -o "$TMP/tools.zip" "https://dl.google.com/android/repository/commandlinetools-$KIND-${VER}_latest.zip"
  unzip_to "$TMP/tools.zip" "$TMP"
  mkdir -p "$ANDROID_HOME/cmdline-tools"; rm -rf "$ANDROID_HOME/cmdline-tools/latest"
  mv "$TMP/cmdline-tools" "$ANDROID_HOME/cmdline-tools/latest"; rm -rf "$TMP"
  SDKM="$ANDROID_HOME/cmdline-tools/latest/bin/sdkmanager"
fi
NEED=()
[ -d "$ANDROID_HOME/platform-tools" ] || NEED+=("platform-tools")
[ -d "$ANDROID_HOME/platforms/android-36" ] || NEED+=("platforms;android-36")
[ -d "$ANDROID_HOME/build-tools/36.0.0" ] || NEED+=("build-tools;36.0.0")
if [ ${#NEED[@]} -gt 0 ]; then
  echo "   Accepting Android SDK licences and installing: ${NEED[*]}"
  yes | "$SDKM" --sdk_root="$ANDROID_HOME" --licenses >/dev/null || true
  "$SDKM" --sdk_root="$ANDROID_HOME" "${NEED[@]}" >/dev/null
fi
ok "SDK at $ANDROID_HOME"

# ── 5. Build ─────────────────────────────────────────────────────────────
step "5. Build the Android app"
cd "$DIR/mobile"
grep -q '^sdk.dir=' local.properties 2>/dev/null || echo "sdk.dir=$ANDROID_HOME" >> local.properties
chmod +x ./gradlew
if [ "${AUDIOFLOW_TEST:-0}" = "1" ]; then ./gradlew test --console=plain; fi
./gradlew :app:assembleDebug --console=plain || { warn "Build failed; retrying once (downloads can time out)..."; sleep 5; ./gradlew :app:assembleDebug --console=plain; }
APK="$DIR/mobile/app/build/outputs/apk/debug/app-debug.apk"
ok "APK: $APK"

# ── 6. Phone ─────────────────────────────────────────────────────────────
step "6. Phone"
ADB="$ANDROID_HOME/platform-tools/adb"
if ! "$ADB" devices | grep -q $'\tdevice$'; then
  warn "No phone connected. Connect it by USB with USB debugging on and run this again,"
  warn "or copy the APK above to the phone (or use the ready-made APK on the GitHub Releases page)."
else
  OUT="$("$ADB" install -r "$APK" 2>&1 || true)"
  if echo "$OUT" | grep -q INSTALL_FAILED_UPDATE_INCOMPATIBLE; then
    warn "The phone has AudioFlow from the Releases page (different signing key). Uninstall it on the phone, then run this again."
  elif echo "$OUT" | grep -q Success; then
    "$ADB" shell am start -n com.audioflow.app/.MainActivity >/dev/null
    ok "Installed and opened AudioFlow on the phone."
  else echo "$OUT"; exit 1; fi
fi

printf '\n\033[32mDone. Code in %s. Run the same command again any time to update.\033[0m\n' "$DIR"
[ "$OS" = "Darwin" ] && echo "Windows app: needs Windows. On this Mac use Audio MIDI Setup -> Create Multi-Output Device for several outputs."
exit 0

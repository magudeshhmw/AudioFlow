#!/usr/bin/env bash
# AudioFlow for Android: build the app from source (macOS, Linux, or Windows Git Bash) and install it on a
# phone connected by USB (USB debugging on).
#   ./scripts/setup-android.sh            # build the APK
#   ./scripts/setup-android.sh --install  # build and install on the connected phone
# Needs: JDK 17 (JAVA_HOME) and the Android SDK (ANDROID_HOME). Easiest: install Android Studio, which brings both.
set -euo pipefail
cd "$(dirname "$0")/../mobile"

echo "== 1/3 Java 17 =="
# Android Studio brings its own Java; use it when java isn't on the PATH
if [ -z "${JAVA_HOME:-}" ]; then
  for j in "/Applications/Android Studio.app/Contents/jbr/Contents/Home" "$HOME/Applications/Android Studio.app/Contents/jbr/Contents/Home" \
           "/opt/android-studio/jbr" "$HOME/android-studio/jbr" "/c/Program Files/Android/Android Studio/jbr"; do
    [ -x "$j/bin/java" ] && export JAVA_HOME="$j" && break
  done
fi
[ -n "${JAVA_HOME:-}" ] && export PATH="$JAVA_HOME/bin:$PATH"
if ! java -version 2>&1 | grep -qE 'version "(17|21)'; then
  echo "Java 17 not found. Install it (e.g. 'brew install --cask temurin@17' on Mac, 'sudo apt install openjdk-17-jdk' on Ubuntu)"
  echo "or install Android Studio and set JAVA_HOME to its bundled JDK."; exit 1
fi

echo "== 2/3 Android SDK =="
SDK="${ANDROID_HOME:-${ANDROID_SDK_ROOT:-}}"
if [ -z "$SDK" ]; then
  for d in "$HOME/Library/Android/sdk" "$HOME/Android/Sdk" "${LOCALAPPDATA:-/none}/Android/Sdk"; do [ -d "$d" ] && SDK="$d" && break; done
fi
if [ -z "$SDK" ] || [ ! -d "$SDK" ]; then
  echo "Android SDK not found. Install Android Studio once (it downloads the SDK), or set ANDROID_HOME."; exit 1
fi
grep -q '^sdk.dir=' local.properties 2>/dev/null || echo "sdk.dir=$SDK" >> local.properties
echo "Using SDK at $SDK"

echo "== 3/3 Build =="
chmod +x ./gradlew 2>/dev/null || true
GRADLE=./gradlew; [ -f ./gradlew.bat ] && [ "${OS:-}" = "Windows_NT" ] && GRADLE=./gradlew.bat
$GRADLE :app:assembleDebug --console=plain
APK="app/build/outputs/apk/debug/app-debug.apk"
echo "Built: mobile/$APK"

if [ "${1:-}" = "--install" ]; then
  "$SDK/platform-tools/adb" install -r "$APK" && echo "Installed. Open AudioFlow on the phone."
fi

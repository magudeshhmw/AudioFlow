<# AudioFlow for Android on Windows: build the APK, optionally install it on a USB-connected phone.
     .\scripts\setup-android.ps1            # build
     .\scripts\setup-android.ps1 -Install   # build and install (USB debugging on)
   Needs JDK 17 and the Android SDK; installing Android Studio once gives you both. #>
param([switch]$Install)
# 'Continue': native tools (git, dotnet, gradle) write progress to stderr, which Windows PowerShell
# would otherwise turn into errors. Every tool's exit code is checked explicitly instead.
$ErrorActionPreference = 'Continue'
Set-Location (Join-Path (Split-Path $PSScriptRoot -Parent) 'mobile')
if (-not $env:JAVA_HOME) {
    $studioJdk = "$env:ProgramFiles\Android\Android Studio\jbr"
    $ms = Get-ChildItem "$env:ProgramFiles\Microsoft" -Directory -Filter 'jdk-17*' -ErrorAction SilentlyContinue | Select-Object -First 1
    if (Test-Path $studioJdk) { $env:JAVA_HOME = $studioJdk } elseif ($ms) { $env:JAVA_HOME = $ms.FullName }
    else { throw "JDK 17 not found. Install Android Studio (it includes one) or run: winget install Microsoft.OpenJDK.17" }
}
$sdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { "$env:LOCALAPPDATA\Android\Sdk" }
if (-not (Test-Path $sdk)) { throw "Android SDK not found. Install Android Studio once, or set ANDROID_HOME." }
if (-not (Select-String -Path local.properties -Pattern '^sdk.dir=' -Quiet -ErrorAction SilentlyContinue)) {
    Add-Content local.properties ("sdk.dir=" + ($sdk -replace '\\', '\\\\' -replace ':', '\:'))
}
Write-Host "JDK: $env:JAVA_HOME`nSDK: $sdk"
.\gradlew.bat :app:assembleDebug --console=plain
if ($LASTEXITCODE -ne 0) { throw "Build failed." }
$apk = 'app\build\outputs\apk\debug\app-debug.apk'
Write-Host "Built: mobile\$apk" -ForegroundColor Green
if ($Install) { & "$sdk\platform-tools\adb.exe" install -r $apk }

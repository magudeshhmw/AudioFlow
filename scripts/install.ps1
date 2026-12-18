<#
  AudioFlow: install and open the ready-made app on Windows. Nothing to build.

  Paste into PowerShell:
    irm https://raw.githubusercontent.com/magudeshhmw/AudioFlow/main/scripts/install.ps1 | iex

  It downloads the latest release for this PC (x64, x86 or ARM64), installs it for your account
  (no administrator rights, no drivers, Windows sound settings untouched) and opens AudioFlow.

  Phone app too (installs and opens it on an Android phone connected by USB, USB debugging on):
    & ([scriptblock]::Create((irm https://raw.githubusercontent.com/magudeshhmw/AudioFlow/main/scripts/install.ps1))) -Android
  Phone app only:  ... -AndroidOnly
#>
param([switch]$Android, [switch]$AndroidOnly)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$Repo = 'magudeshhmw/AudioFlow'
function Step($t) { Write-Host "`n== $t ==" -ForegroundColor Cyan }
function Ok($t) { Write-Host "   $t" -ForegroundColor Green }
function Warn($t) { Write-Host "   $t" -ForegroundColor Yellow }

if ([Environment]::OSVersion.Version.Build -lt 17763) { throw "AudioFlow needs Windows 10 version 1809 or newer." }

# Latest release and its files
$assets = @{}
try {
    $rel = Invoke-RestMethod "https://api.github.com/repos/$Repo/releases/latest" -UseBasicParsing -Headers @{ 'User-Agent' = 'AudioFlow-installer' }
    foreach ($a in $rel.assets) { $assets[$a.name] = $a.browser_download_url }
    $tag = $rel.tag_name
} catch {
    $tag = 'v1.0.0'   # fallback when the GitHub API is unreachable or rate-limited
    foreach ($n in 'AudioFlow-Setup-1.0.0.exe', 'AudioFlow-Setup-1.0.0-x86.exe', 'AudioFlow-Setup-1.0.0-arm64.exe', 'AudioFlow-0.7.0.apk') {
        $assets[$n] = "https://github.com/$Repo/releases/download/$tag/$n"
    }
}
function Asset($pattern) { $assets.Keys | Where-Object { $_ -match $pattern } | Sort-Object | Select-Object -First 1 }
$dl = Join-Path $env:TEMP "AudioFlow-$tag"
New-Item -ItemType Directory -Force $dl | Out-Null

# Windows app
if (-not $AndroidOnly) {
    Step "AudioFlow $tag for Windows"
    $arch = $env:PROCESSOR_ARCHITECTURE
    if ($env:PROCESSOR_ARCHITEW6432) { $arch = $env:PROCESSOR_ARCHITEW6432 }
    try { $os = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString(); if ($os -eq 'Arm64') { $arch = 'ARM64' } } catch { }
    $name = switch ($arch) {
        'ARM64' { Asset '^AudioFlow-Setup-.*-arm64\.exe$' }
        'x86'   { Asset '^AudioFlow-Setup-.*-x86\.exe$' }
        default { Asset '^AudioFlow-Setup-[\d.]+\.exe$' }
    }
    if (-not $name) { throw "No Windows installer found in release $tag." }
    $setup = Join-Path $dl $name
    Write-Host "   Downloading $name ($arch)..."
    Invoke-WebRequest $assets[$name] -OutFile $setup -UseBasicParsing
    Write-Host "   Installing for your account..."
    $p = Start-Process $setup -ArgumentList '/S' -Wait -PassThru
    $exe = Join-Path $env:LOCALAPPDATA 'Programs\AudioFlow\AudioFlow.exe'
    if ($p.ExitCode -ne 0 -or -not (Test-Path $exe)) { throw "Install failed (code $($p.ExitCode))." }
    Remove-Item $setup -Force -ErrorAction SilentlyContinue
    Start-Process $exe -WorkingDirectory (Split-Path $exe)
    Ok "Installed to $(Split-Path $exe) and opened. It's in the Start menu as AudioFlow."
    Ok "Remove it any time: Settings > Apps > AudioFlow."
}

# Android app
if ($Android -or $AndroidOnly) {
    Step "AudioFlow $tag for Android"
    $apkName = Asset '\.apk$'
    if (-not $apkName) { throw "No APK found in release $tag." }
    $apk = Join-Path ([Environment]::GetFolderPath('UserProfile')) "Downloads\$apkName"
    Write-Host "   Downloading $apkName..."
    Invoke-WebRequest $assets[$apkName] -OutFile $apk -UseBasicParsing
    Ok "Saved: $apk"

    $adb = (Get-Command adb -ErrorAction SilentlyContinue).Source
    if (-not $adb -and (Test-Path "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe")) { $adb = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" }
    if (-not $adb) {
        Write-Host "   Getting Google's adb tool (to install on a USB phone)..."
        $pt = Join-Path $env:LOCALAPPDATA 'AudioFlow-tools'
        Invoke-WebRequest 'https://dl.google.com/android/repository/platform-tools-latest-windows.zip' -OutFile "$dl\pt.zip" -UseBasicParsing
        if (Test-Path "$pt\platform-tools") { Remove-Item "$pt\platform-tools" -Recurse -Force }
        Expand-Archive "$dl\pt.zip" $pt -Force
        $adb = "$pt\platform-tools\adb.exe"
    }
    $ErrorActionPreference = 'Continue'   # adb prints status to stderr
    $phones = @(& $adb devices 2>$null | Select-String "`tdevice$")
    if ($phones.Count -eq 0) {
        Warn "No phone connected by USB. Either:"
        Warn " - connect the phone (Developer options > USB debugging on, accept the prompt) and run this again, or"
        Warn " - open this link on the phone and install it:  $($assets[$apkName])"
    } else {
        $out = & $adb install -r $apk 2>&1 | Out-String
        if ($out -match 'Success') {
            & $adb shell am start -n com.audioflow.app/.MainActivity 2>$null | Out-Null
            Ok "Installed and opened AudioFlow on the phone."
        } elseif ($out -match 'INSTALL_FAILED_UPDATE_INCOMPATIBLE') {
            Warn "The phone has a self-built AudioFlow (different signing key). Uninstall it on the phone, then run this again."
        } else { Write-Host $out; Warn "Installing on the phone failed. Open this link on the phone instead: $($assets[$apkName])" }
    }
}
Write-Host "`nDone." -ForegroundColor Green

<#
  AudioFlow: one command, from nothing to a running app, on Windows.

  Paste into PowerShell:
    irm https://raw.githubusercontent.com/magudeshhmw/AudioFlow/main/scripts/dev-setup.ps1 | iex

  With options:
    & ([scriptblock]::Create((irm https://raw.githubusercontent.com/magudeshhmw/AudioFlow/main/scripts/dev-setup.ps1))) -Android -Branch main

  What it does (each step is skipped when already done):
    1. Git            installs it with winget if missing
    2. Code           clones the repository (or updates it) into -Dir, on -Branch
    3. Windows app    installs the .NET 10 SDK (user folder, no admin), builds, runs the tests with -Test, opens AudioFlow
    4. Android app    with -Android: installs Java 17 and the Android SDK, builds the APK,
                      and if a phone is connected by USB (USB debugging on) installs and opens it there

  Options: -Branch <name>  -Dir <folder>  -Android  -AndroidOnly  -Test  -NoRun
#>
param(
    [string]$Branch = 'main',
    [string]$Dir = (Join-Path $HOME 'AudioFlow'),
    [string]$Repo = 'https://github.com/magudeshhmw/AudioFlow.git',
    [switch]$Android,
    [switch]$AndroidOnly,
    [switch]$Test,
    [switch]$NoRun
)
# 'Continue': native tools (git, dotnet, gradle) write progress to stderr, which Windows PowerShell
# would otherwise turn into errors. Every tool's exit code is checked explicitly instead.
$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'   # much faster downloads in Windows PowerShell
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

function Step($t) { Write-Host "`n== $t ==" -ForegroundColor Cyan }
function Ok($t) { Write-Host "   $t" -ForegroundColor Green }
function Refresh-Path { $env:PATH = [Environment]::GetEnvironmentVariable('PATH', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('PATH', 'User') + ';' + $env:PATH }
function Need-Winget { if (-not (Get-Command winget -ErrorAction SilentlyContinue)) { throw "winget isn't available. Install 'App Installer' from the Microsoft Store, then run this again." } }

if ([Environment]::OSVersion.Version.Build -lt 17763) { throw "AudioFlow needs Windows 10 version 1809 or newer." }

# -- 1. Git ---------------------------------------------------------------
Step '1. Git'
if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
    Need-Winget
    winget install --id Git.Git -e --silent --accept-package-agreements --accept-source-agreements | Out-Host
    Refresh-Path
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) { $env:PATH += ";$env:ProgramFiles\Git\cmd" }
}
Ok (git --version)

# -- 2. Code --------------------------------------------------------------
Step "2. Code ($Branch) -> $Dir"
if (Test-Path (Join-Path $Dir '.git')) {
    git -C $Dir fetch --prune origin
    if ($LASTEXITCODE -ne 0) { throw "git fetch failed." }
    git -C $Dir checkout $Branch
    if ($LASTEXITCODE -ne 0) { throw "Branch '$Branch' not found." }
    git -C $Dir pull --ff-only origin $Branch
    if ($LASTEXITCODE -ne 0) { throw "Couldn't update: you have local changes in $Dir. Commit or remove them, or use -Dir with a new folder." }
} elseif ((Test-Path $Dir) -and (Get-ChildItem $Dir -Force | Select-Object -First 1)) {
    throw "$Dir exists and isn't an AudioFlow clone. Use -Dir <empty folder>."
} else {
    git clone --branch $Branch $Repo $Dir
    if ($LASTEXITCODE -ne 0) { throw "git clone failed." }
}
Ok "Code ready at $Dir ($(git -C $Dir rev-parse --short HEAD))"

# -- 3. Windows app -------------------------------------------------------
if (-not $AndroidOnly) {
    Step '3. Windows app (.NET 10, build, open)'
    $args3 = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $Dir 'scripts\setup-windows.ps1'))
    if ($Test) { $args3 += '-Test' }
    if ($NoRun) { $args3 += '-NoRun' }
    & powershell.exe @args3
    if ($LASTEXITCODE -ne 0) { throw "Windows app setup failed (see above)." }
}

# -- 4. Android app -------------------------------------------------------
if ($Android -or $AndroidOnly) {
    Step '4a. Java 17'
    function Find-Jdk {
        $c = @($env:JAVA_HOME, "$env:ProgramFiles\Android\Android Studio\jbr") +
             @(Get-ChildItem "$env:ProgramFiles\Microsoft", "$env:ProgramFiles\Eclipse Adoptium" -Directory -Filter 'jdk-17*' -ErrorAction SilentlyContinue | ForEach-Object FullName)
        foreach ($d in $c) { if ($d -and (Test-Path "$d\bin\java.exe")) { return $d } }
        return $null
    }
    $jdk = Find-Jdk
    if (-not $jdk) {
        Need-Winget
        winget install --id Microsoft.OpenJDK.17 -e --silent --accept-package-agreements --accept-source-agreements | Out-Host
        $jdk = Find-Jdk
        if (-not $jdk) { throw "Java 17 didn't install. Install Android Studio and run this again." }
    }
    $env:JAVA_HOME = $jdk; $env:PATH = "$jdk\bin;$env:PATH"
    Ok "Java at $jdk"

    Step '4b. Android SDK'
    $sdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { "$env:LOCALAPPDATA\Android\Sdk" }
    $sdkmanager = Get-ChildItem "$sdk\cmdline-tools" -Recurse -Filter sdkmanager.bat -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $sdkmanager) {
        Write-Host "   Downloading Google's Android command-line tools..."
        $ver = '13114758'
        try {
            $xml = (Invoke-WebRequest 'https://dl.google.com/android/repository/repository2-3.xml' -UseBasicParsing).Content
            $all = [regex]::Matches($xml, 'commandlinetools-win-(\d+)_latest\.zip') | ForEach-Object { [long]$_.Groups[1].Value }
            if ($all) { $ver = ($all | Sort-Object -Descending | Select-Object -First 1) }
        } catch { }
        $zip = Join-Path $env:TEMP "cmdline-tools-$ver.zip"
        Invoke-WebRequest "https://dl.google.com/android/repository/commandlinetools-win-${ver}_latest.zip" -OutFile $zip -UseBasicParsing -ErrorAction Stop
        $tmp = Join-Path $env:TEMP "cmdline-tools-$ver"
        if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
        Expand-Archive $zip $tmp -ErrorAction Stop
        New-Item -ItemType Directory -Force "$sdk\cmdline-tools" -ErrorAction Stop | Out-Null
        if (Test-Path "$sdk\cmdline-tools\latest") { Remove-Item "$sdk\cmdline-tools\latest" -Recurse -Force }
        Move-Item "$tmp\cmdline-tools" "$sdk\cmdline-tools\latest" -ErrorAction Stop
        $sdkmanager = Get-Item "$sdk\cmdline-tools\latest\bin\sdkmanager.bat"
    }
    $env:ANDROID_HOME = $sdk
    $need = @('platform-tools', 'platforms;android-36', 'build-tools;36.0.0') | Where-Object {
        -not (Test-Path (Join-Path $sdk ($_ -replace ';', '\')))
    }
    if ($need) {
        Write-Host "   Accepting Android SDK licences and installing: $($need -join ', ')"
        $yes = ('y' + [Environment]::NewLine) * 30
        $yes | & $sdkmanager.FullName "--sdk_root=$sdk" --licenses | Out-Null
        & $sdkmanager.FullName "--sdk_root=$sdk" @need | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Android SDK install failed." }
    }
    Ok "SDK at $sdk"

    Step '4c. Build the Android app'
    $props = Join-Path $Dir 'mobile\local.properties'
    $line = 'sdk.dir=' + ($sdk -replace '\\', '\\\\' -replace ':', '\:')
    if (-not (Test-Path $props) -or -not (Select-String -Path $props -Pattern '^sdk\.dir=' -Quiet)) { Add-Content $props $line }
    Push-Location (Join-Path $Dir 'mobile')
    try {
        .\gradlew.bat :app:assembleDebug --console=plain
        if ($LASTEXITCODE -ne 0) {
            Write-Host "   Build failed; retrying once (downloads can time out)..." -ForegroundColor Yellow
            Start-Sleep 5; .\gradlew.bat :app:assembleDebug --console=plain
            if ($LASTEXITCODE -ne 0) { throw "Android build failed." }
        }
    } finally { Pop-Location }
    $apk = Join-Path $Dir 'mobile\app\build\outputs\apk\debug\app-debug.apk'
    Ok "APK: $apk"

    Step '4d. Phone'
    $adb = "$sdk\platform-tools\adb.exe"
    $phones = @(& $adb devices | Select-String "`tdevice$")
    if ($phones.Count -eq 0) {
        Write-Host "   No phone connected. To install: connect the phone by USB with USB debugging on and run this again," -ForegroundColor Yellow
        Write-Host "   or copy the APK above to the phone. (Or install the ready-made APK from the GitHub Releases page.)" -ForegroundColor Yellow
    } else {
        $out = & $adb install -r $apk 2>&1 | Out-String
        if ($out -match 'INSTALL_FAILED_UPDATE_INCOMPATIBLE') {
            Write-Host "   The phone has AudioFlow from the Releases page (different signing key). Uninstall it on the phone, then run this again." -ForegroundColor Yellow
        } elseif ($out -match 'Success') {
            & $adb shell am start -n com.audioflow.app/.MainActivity | Out-Null
            Ok "Installed and opened AudioFlow on the phone."
        } else { Write-Host $out; throw "Installing on the phone failed." }
    }
}

Write-Host "`nDone. AudioFlow is in $Dir. Run this command again any time to update." -ForegroundColor Green

<#
  AudioFlow for Windows: one command to get from source code to a running app.
    .\scripts\setup-windows.ps1              # install .NET 10 SDK if needed, build, run AudioFlow
    .\scripts\setup-windows.ps1 -Test        # ... and run the automated tests first
    .\scripts\setup-windows.ps1 -Installer   # build the installer (artifacts\AudioFlow-Setup-*.exe)
  Needs: Windows 10 (1809+) or 11, internet for the first run. No admin rights: .NET goes to your user folder.
#>
param([switch]$Test, [switch]$Installer, [switch]$NoRun)
# 'Continue': native tools (git, dotnet, gradle) write progress to stderr, which Windows PowerShell
# would otherwise turn into errors. Every tool's exit code is checked explicitly instead.
$ErrorActionPreference = 'Continue'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

function Find-Sdk10 {
    foreach ($exe in @("$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe", (Get-Command dotnet -ErrorAction SilentlyContinue).Source)) {
        if ($exe -and (Test-Path $exe)) {
            $sdks = & $exe --list-sdks 2>$null
            if ($sdks -match '^10\.') { return $exe }
        }
    }
    return $null
}

Write-Host "== 1/4 .NET 10 SDK ==" -ForegroundColor Cyan
$dotnet = Find-Sdk10
if (-not $dotnet) {
    Write-Host "Not found. Installing the official .NET 10 SDK into your user folder (about 250 MB)..."
    $script = Join-Path $env:TEMP 'dotnet-install.ps1'
    Invoke-WebRequest 'https://dot.net/v1/dotnet-install.ps1' -OutFile $script -UseBasicParsing -ErrorAction Stop
    & $script -Channel 10.0 -InstallDir "$env:LOCALAPPDATA\Microsoft\dotnet"
    $dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"
}
$env:DOTNET_ROOT = Split-Path $dotnet
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
$env:DOTNET_NOLOGO = '1'
Write-Host "Using $(& $dotnet --version) at $dotnet"

Write-Host "== 2/4 Build ==" -ForegroundColor Cyan
& $dotnet build src\AudioFlow.App -c Release
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

if ($Test) {
    Write-Host "== 3/4 Tests ==" -ForegroundColor Cyan
    & $dotnet test tests\AudioFlow.Tests
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
    & $dotnet test tests\AudioFlow.Sync.Tests
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
} else { Write-Host "== 3/4 Tests: skipped (add -Test) ==" -ForegroundColor DarkGray }

if ($Installer) {
    Write-Host "== Installer ==" -ForegroundColor Cyan
    & "$root\build\build-installer.ps1"
}

if (-not $NoRun) {
    Write-Host "== 4/4 Starting AudioFlow ==" -ForegroundColor Cyan
    $exe = Get-ChildItem "$root\src\AudioFlow.App\bin\Release" -Recurse -Filter AudioFlow.exe | Select-Object -First 1
    Start-Process $exe.FullName
    Write-Host "AudioFlow is open. Next time just run: $($exe.FullName)"
}

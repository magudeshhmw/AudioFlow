# Builds artifacts\AudioFlow-Setup-<version>.exe
#   1. dotnet publish — self-contained win-x64, so users don't need .NET installed
#   2. zip the published app
#   3. compile build\Setup.cs with the C# compiler that ships with Windows (.NET Framework 4.8),
#      embedding the zip — no third-party installer tooling
# The result is not code-signed (no certificate available): SmartScreen will show
# "Windows protected your PC" → More info → Run anyway, until a signing certificate is added.
# -Runtime win-x64 (default: Intel/AMD 64-bit), win-arm64 (Windows on ARM, e.g. Snapdragon laptops),
# win-x86 (old 32-bit Windows 10).
param([string]$Configuration = "Release", [ValidateSet("win-x64", "win-arm64", "win-x86")][string]$Runtime = "win-x64")
$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$dotnet = if (Get-Command dotnet -ErrorAction SilentlyContinue) { "dotnet" } else { Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe" }
[xml]$props = Get-Content (Join-Path $root "Directory.Build.props")
$version = "$($props.Project.PropertyGroup.Version)".Trim()
$art = Join-Path $root "artifacts"
$pub = Join-Path $art "publish\AudioFlow"
$stage = Join-Path $art "stage"
$suffix = if ($Runtime -eq "win-x64") { "" } else { "-" + $Runtime.Substring(4) }
$setup = Join-Path $art "AudioFlow-Setup-$version$suffix.exe"
$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "C# compiler not found at $csc" }

Write-Host "== Publishing AudioFlow $version =="
if (Test-Path $pub) { Remove-Item $pub -Recurse -Force }
& $dotnet publish (Join-Path $root "src\AudioFlow.App\AudioFlow.App.csproj") -c $Configuration -r $Runtime --self-contained true `
    -o $pub -p:DebugType=none -p:DebugSymbols=false -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

Write-Host "== Packing =="
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
$zip = Join-Path $stage "AudioFlow.zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($pub, $zip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$verCs = Join-Path $stage "Version.cs"
"[assembly: System.Reflection.AssemblyVersion(`"$version.0`")]" | Set-Content $verCs -Encoding ascii

Write-Host "== Compiling setup =="
if (Test-Path $setup) { Remove-Item $setup -Force }
$icon = Join-Path $root "src\AudioFlow.App\Assets\AudioFlow.ico"
& $csc /nologo /target:winexe /optimize+ /platform:anycpu "/out:$setup" "/win32icon:$icon" "/resource:$zip,AudioFlow.zip" `
    /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Windows.Forms.dll /r:System.Core.dll `
    (Join-Path $PSScriptRoot "Setup.cs") $verCs
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $setup)) { throw "setup compile failed" }
$mb = [math]::Round((Get-Item $setup).Length / 1MB, 1)
Write-Host "== Done: $setup ($mb MB) =="

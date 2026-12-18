# Live interop check: Kotlin SyncClient (mobile/sync) <-> C# SyncServer over real TLS on loopback.
# Starts tests/AudioFlow.Sync.InteropHost, runs :sync:test with its port, then stops the host it started.
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dotnet = if (Get-Command dotnet -ErrorAction SilentlyContinue) { "dotnet" } else { Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe" }
# A per-user .NET install needs DOTNET_ROOT for the host's apphost to find the runtime.
if (-not $env:DOTNET_ROOT -and (Test-Path (Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"))) { $env:DOTNET_ROOT = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet" }
if (-not $env:JAVA_HOME) { $env:JAVA_HOME = "C:\Program Files\Microsoft\jdk-17.0.17.10-hotspot" }
$dir = Join-Path ([IO.Path]::GetTempPath()) ("audioflow-interop-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
& $dotnet build "$root\tests\AudioFlow.Sync.InteropHost" -v q -nologo | Out-Null
$hostExe = Join-Path $root "tests\AudioFlow.Sync.InteropHost\bin\Debug\net10.0\AudioFlow.Sync.InteropHost.exe"
$p = Start-Process $hostExe -ArgumentList "`"$dir`"", "240" -PassThru -WindowStyle Hidden
try {
    $portFile = Join-Path $dir "port.txt"
    for ($i = 0; $i -lt 100 -and -not (Test-Path $portFile); $i++) { Start-Sleep -Milliseconds 100 }
    if (-not (Test-Path $portFile)) { throw "interop host did not start" }
    $env:AUDIOFLOW_SYNC_PORT = (Get-Content $portFile).Trim()
    $env:AUDIOFLOW_SYNC_DIR = $dir
    Push-Location "$root\mobile"
    try { & .\gradlew.bat :sync:test --rerun-tasks --console=plain; $code = $LASTEXITCODE } finally { Pop-Location }
    if ($code -ne 0) { throw "Kotlin sync tests failed ($code)" }
    "== interop OK (host received: $((Get-Content (Join-Path $dir 'received.txt')) -join ' | ')) =="
} finally {
    if (-not $p.HasExited) { Stop-Process -Id $p.Id }
    Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue
}

[CmdletBinding()]
param([switch] $SkipBuild)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$hostExecutable = Join-Path $root 'apps\sap-host\src\SapHost.Ipc.TestHost\bin\x64\Release\net48\SapHost.Ipc.TestHost.exe'
if (-not $SkipBuild) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'build-sap-host.ps1') -Configuration Release
    if ($LASTEXITCODE -ne 0) { throw 'C# fake host build failed.' }
}
if (-not (Test-Path -LiteralPath $hostExecutable -PathType Leaf)) { throw 'C# fake host executable is missing.' }

$localAppData = Join-Path $env:LOCALAPPDATA ('SapB1AngularTauri\crud-ipc-' + [Guid]::NewGuid().ToString('N'))
$bootstrapDirectory = Join-Path $localAppData 'SapB1AngularTauri\bootstrap'
New-Item -ItemType Directory -Path $bootstrapDirectory -Force | Out-Null

$info = [Diagnostics.ProcessStartInfo]::new()
$info.FileName = $hostExecutable
$info.WorkingDirectory = Split-Path -Parent $hostExecutable
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
$info.RedirectStandardInput = $true
$info.RedirectStandardOutput = $true
$info.RedirectStandardError = $true
$info.EnvironmentVariables['SAP_B1_FAKE_BOOTSTRAP_DIRECTORY'] = $bootstrapDirectory
$info.EnvironmentVariables['PHASE3A_FAKE_DELAY_MS'] = '250'
$process = [Diagnostics.Process]::new()
$process.StartInfo = $info
if (-not $process.Start()) { throw 'C# fake host failed to start.' }
try {
    if ($process.StandardOutput.ReadLine() -cne 'PHASE3A_FAKE_HOST_READY' -or
        $process.StandardOutput.ReadLine() -cne 'SAP COM activation: NOT PERFORMED') {
        throw 'C# fake host did not report its isolated state.'
    }
    $previousLocalAppData = $env:LOCALAPPDATA
    try {
        $env:LOCALAPPDATA = $localAppData
        & cargo test --manifest-path (Join-Path $root 'apps\desktop\src-tauri\Cargo.toml') --locked cross_process_ -- --ignored --nocapture --test-threads=1
        if ($LASTEXITCODE -ne 0) { throw 'C#/Rust IPC regression failed.' }
    }
    finally { $env:LOCALAPPDATA = $previousLocalAppData }
}
finally {
    if (-not $process.HasExited) {
        $process.StandardInput.WriteLine()
        $process.StandardInput.Flush()
        if (-not $process.WaitForExit(5000)) { $process.Kill() }
    }
    $process.Dispose()
}
if (@(Get-ChildItem -LiteralPath $bootstrapDirectory -Filter '*.json' -File).Count -ne 0) {
    throw 'C# fake host left a bootstrap descriptor after shutdown.'
}
$testRoot = [IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'SapB1AngularTauri'))
if (-not $localAppData.StartsWith($testRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The isolated test directory is outside the expected local application data root.'
}
Remove-Item -LiteralPath $localAppData -Recurse -Force -ErrorAction Stop
Write-Output 'C#/Rust IPC authentication, queue, and CRUD regression: PASS; SAP COM activation: NOT PERFORMED.'

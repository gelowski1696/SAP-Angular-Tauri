[CmdletBinding()]
param(
    [string] $OutputDirectory = '',
    [switch] $SkipBuild,
    [string] $SapBusinessOneSdkPath = '',
    [string] $AddonConfigPath = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$repositoryRoot = Split-Path -Parent $PSScriptRoot
if (-not $AddonConfigPath) { $AddonConfigPath = Join-Path $repositoryRoot 'addon.config.json' }
. (Join-Path $PSScriptRoot 'addon-config.ps1')
$addonConfig = Get-AddonConfig -Path $AddonConfigPath
$desktop = Join-Path $repositoryRoot 'apps\desktop'
$hostOutput = Join-Path $repositoryRoot 'apps\sap-host\src\SapHost.App\bin\windowless\x64\Release\net48'
$companionOutput = Join-Path $desktop 'src-tauri\target\release\sap-b1-companion.exe'
$packageVersion = (Get-Content -LiteralPath (Join-Path $desktop 'package.json') -Raw | ConvertFrom-Json).version
$tauriVersion = (Get-Content -LiteralPath (Join-Path $desktop 'src-tauri\tauri.conf.json') -Raw | ConvertFrom-Json).version
if ($packageVersion -cne $tauriVersion -or $packageVersion -notmatch '^\d+\.\d+\.\d+$') {
    throw 'Desktop package and Tauri versions are not identical semantic versions.'
}

if (-not $SkipBuild) {
    $buildArguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot 'build-sap-host.ps1'), '-Configuration', 'Release', '-Windowless')
    if ($SapBusinessOneSdkPath) { $buildArguments += @('-SapBusinessOneSdkPath', $SapBusinessOneSdkPath) }
    & powershell @buildArguments
    if ($LASTEXITCODE -ne 0) { throw 'SAP host Release build failed.' }
    Push-Location $desktop
    try {
        & npm ci --no-audit --no-fund
        if ($LASTEXITCODE -ne 0) { throw 'npm ci failed.' }
        & npm run tauri:build
        if ($LASTEXITCODE -ne 0) { throw 'Tauri Release build failed.' }
    }
    finally { Pop-Location }
}

if (-not $OutputDirectory) {
    $suffix = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $OutputDirectory = Join-Path $repositoryRoot "artifacts\phase-04b\stage-$suffix"
}
$stage = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $stage) { throw 'The package output already exists; choose a new directory.' }

$sources = [ordered]@{
    'host/SapHost.App.exe' = Join-Path $hostOutput 'SapHost.App.exe'
    'host/SapHost.App.exe.config' = Join-Path $hostOutput 'SapHost.App.exe.config'
    'host/SapHost.Core.dll' = Join-Path $hostOutput 'SapHost.Core.dll'
    'host/SapHost.Ipc.dll' = Join-Path $hostOutput 'SapHost.Ipc.dll'
    'host/SapHost.Sdk.dll' = Join-Path $hostOutput 'SapHost.Sdk.dll'
    'host/Assets/companion-menu.bmp' = Join-Path $hostOutput 'Assets\companion-menu.bmp'
    'host/companion/sap-b1-companion.exe' = $companionOutput
}
foreach ($source in $sources.Values) {
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "Required build output is missing: $source" }
    if ((Get-Item -LiteralPath $source).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Build output is a reparse point: $source"
    }
}
$hostStream = [IO.File]::OpenRead($sources['host/SapHost.App.exe'])
try {
    $reader = [IO.BinaryReader]::new($hostStream)
    $hostStream.Position = 0x3c
    $peOffset = $reader.ReadInt32()
    $hostStream.Position = $peOffset + 4 + 20 + 68
    if ($reader.ReadUInt16() -ne 2) { throw 'The staged host would open a console window.' }
}
finally { $hostStream.Dispose() }

New-Item -ItemType Directory -Path $stage -ErrorAction Stop | Out-Null
foreach ($relativePath in $sources.Keys) {
    $destination = Join-Path $stage ($relativePath.Replace('/', '\'))
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    Copy-Item -LiteralPath $sources[$relativePath] -Destination $destination -ErrorAction Stop
}
$policyPath = Join-Path $stage 'host\SapHost.AssignedPackage.policy'
$policyLines = @(
    'Mode=SAP_ASSIGNED_AUTO_V1',
    "ExpectedBuild=$($addonConfig.sapBuild)",
    'AssignmentProperty=B1AT_SCOPE',
    'AssignmentValue=SALES_ORDER_WRITE'
)
foreach ($relativePath in $sources.Keys) {
    $name = $relativePath.Substring(5)
    $policyLines += "FileSha256:$name=$((Get-FileHash -LiteralPath $sources[$relativePath] -Algorithm SHA256).Hash)"
}
[IO.File]::WriteAllText($policyPath, ($policyLines -join "`n") + "`n",
    [Text.UTF8Encoding]::new($false))
$notice = @'
SAP B1 Companion offline windowless staging artifact.
This stage is not an installer or SAP-registered add-on.
No SAP SDK binaries, startup values, or credentials are included.
SAP company assignment controls the packaged operation scope. Offline packaging does not grant live access.
'@
[IO.File]::WriteAllText((Join-Path $stage 'PACKAGE-NOTICE.txt'), $notice.Trim() + "`n", [Text.UTF8Encoding]::new($false))

$relativeFiles = @('PACKAGE-NOTICE.txt', 'host/SapHost.AssignedPackage.policy') + @($sources.Keys)
$fileEntries = @($relativeFiles | Sort-Object | ForEach-Object {
    $path = Join-Path $stage ($_.Replace('/', '\'))
    [ordered]@{
        path = $_
        size = (Get-Item -LiteralPath $path).Length
        sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    }
})
$manifest = [ordered]@{
    format = 1
    mode = 'offline-unregistered'
    packageVersion = $packageVersion
    hostRelativePath = 'host/SapHost.App.exe'
    companionRelativePath = 'host/companion/sap-b1-companion.exe'
    files = $fileEntries
}
[IO.File]::WriteAllText((Join-Path $stage 'manifest.json'), ($manifest | ConvertTo-Json -Depth 5) + "`n", [Text.UTF8Encoding]::new($false))

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'verify-phase-04b-package.ps1') -PackageDirectory $stage
if ($LASTEXITCODE -ne 0) { throw 'Staged package verification failed.' }
$stagedHost = Join-Path $stage 'host\SapHost.App.exe'
$process = Start-Process -FilePath $stagedHost -ArgumentList '--self-test' -Wait -PassThru -WindowStyle Hidden
if ($process.ExitCode -ne 0) { throw "Staged host offline self-test failed with exit code $($process.ExitCode)." }
Write-Output "Phase 4B offline staging: PASS; package=$stage"
Write-Output 'SAP registration and live attachment: NOT RUN'

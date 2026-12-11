[CmdletBinding()]
param([Parameter(Mandatory = $true)] [string] $PackageDirectory)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$root = [IO.Path]::GetFullPath($PackageDirectory)
if (-not (Test-Path -LiteralPath $root -PathType Container)) { throw 'Package directory is missing.' }
if ((Get-Item -LiteralPath $root -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw 'Package root is a reparse point.'
}

$allowed = @(
    'PACKAGE-NOTICE.txt',
    'host/Assets/companion-menu.bmp',
    'host/SapHost.App.exe',
    'host/SapHost.App.exe.config',
    'host/SapHost.Core.dll',
    'host/SapHost.Ipc.dll',
    'host/SapHost.Sdk.dll',
    'host/companion/sap-b1-companion.exe',
    'host/SapHost.AssignedPackage.policy'
)
$manifestPath = Join-Path $root 'manifest.json'
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw 'Package manifest is missing.' }
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
if ($manifest.format -ne 1 -or $manifest.mode -cne 'offline-unregistered' -or
    $manifest.hostRelativePath -cne 'host/SapHost.App.exe' -or
    $manifest.companionRelativePath -cne 'host/companion/sap-b1-companion.exe' -or
    $manifest.packageVersion -notmatch '^\d+\.\d+\.\d+$') {
    throw 'Package manifest metadata is invalid.'
}
$entries = @($manifest.files)
if ($entries.Count -ne $allowed.Count) { throw 'Package manifest file count is invalid.' }
$declared = @($entries | ForEach-Object { $_.path })
if (@($declared | Select-Object -Unique).Count -ne $declared.Count) {
    throw 'Package manifest contains duplicate paths.'
}
if (@(Compare-Object -ReferenceObject $allowed -DifferenceObject $declared -CaseSensitive).Count -ne 0) {
    throw 'Package manifest file allowlist differs.'
}

$actualFiles = @(Get-ChildItem -LiteralPath $root -Recurse -File -Force | ForEach-Object {
    if ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Package contains a reparse-point file.' }
    $_.FullName.Substring($root.TrimEnd('\').Length + 1).Replace('\', '/')
})
$expectedFiles = @($allowed + 'manifest.json')
if (@(Compare-Object -ReferenceObject $expectedFiles -DifferenceObject $actualFiles -CaseSensitive).Count -ne 0) {
    throw 'Package contains a missing or unexpected file.'
}
Get-ChildItem -LiteralPath $root -Recurse -Directory -Force | ForEach-Object {
    if ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Package contains a reparse-point directory.' }
}

foreach ($entry in $entries) {
    if ($entry.sha256 -notmatch '^[0-9A-F]{64}$' -or $entry.size -lt 0) {
        throw 'Package manifest digest or size is invalid.'
    }
    $path = Join-Path $root ($entry.path.Replace('/', '\'))
    $file = Get-Item -LiteralPath $path -ErrorAction Stop
    if ($file.Length -ne $entry.size) { throw "Package file size mismatch: $($entry.path)" }
    $digest = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    if ($digest -cne $entry.sha256) { throw "Package file hash mismatch: $($entry.path)" }
}

$policyLines = @(Get-Content -LiteralPath (Join-Path $root 'host\SapHost.AssignedPackage.policy'))
if ($policyLines.Count -ne 11 -or $policyLines[0] -cne 'Mode=SAP_ASSIGNED_AUTO_V1' -or
    $policyLines[1] -cnotmatch '^ExpectedBuild=[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,5}$' -or
    $policyLines[2] -cne 'AssignmentProperty=B1AT_SCOPE' -or
    $policyLines[3] -cne 'AssignmentValue=SALES_ORDER_WRITE') {
    throw 'Assigned package policy metadata is invalid.'
}
$payload = @(
    'host/SapHost.App.exe', 'host/SapHost.App.exe.config',
    'host/SapHost.Core.dll', 'host/SapHost.Ipc.dll', 'host/SapHost.Sdk.dll',
    'host/Assets/companion-menu.bmp', 'host/companion/sap-b1-companion.exe'
)
for ($index = 0; $index -lt $payload.Count; $index++) {
    $relative = $payload[$index].Substring(5)
    $expected = "FileSha256:$relative=$((Get-FileHash -LiteralPath (Join-Path $root ($payload[$index].Replace('/', '\'))) -Algorithm SHA256).Hash)"
    if ($policyLines[$index + 4] -cne $expected) {
        throw "Assigned package policy digest mismatch: $relative"
    }
}

Write-Output "Phase 4B offline package verification: PASS; files=$($allowed.Count); version=$($manifest.packageVersion)"
Write-Output 'SAP COM activation: NOT PERFORMED'

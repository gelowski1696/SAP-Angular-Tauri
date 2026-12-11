[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)] [string] $InstalledHostDirectory,
    [Parameter(Mandatory = $true)] [string] $PackageZip,
    [Parameter(Mandatory = $true)] [ValidatePattern('^[0-9A-Fa-f]{64}$')] [string] $ExpectedZipSha256
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$preflight = Join-Path $PSScriptRoot 'provision-phase-04b-profile.ps1'
& powershell -NoProfile -ExecutionPolicy Bypass -File $preflight `
    -PackageZip $PackageZip -ExpectedZipSha256 $ExpectedZipSha256 -ValidateOnly
if ($LASTEXITCODE -ne 0) { throw 'The source ZIP failed its pinned offline preflight.' }

$installed = [IO.Path]::GetFullPath($InstalledHostDirectory)
if (-not (Test-Path -LiteralPath $installed -PathType Container)) {
    throw 'The SAP-installed host directory is missing.'
}
for ($directory = $installed; $null -ne $directory; $directory = [IO.Path]::GetDirectoryName($directory.TrimEnd('\'))) {
    if ([IO.File]::GetAttributes($directory) -band [IO.FileAttributes]::ReparsePoint) {
        throw 'The installed path traverses a reparse point.'
    }
    if ($directory.TrimEnd('\') -eq [IO.Path]::GetPathRoot($directory).TrimEnd('\')) { break }
}

$userSid = [Security.Principal.WindowsIdentity]::GetCurrent().User
$allowedWriters = @(
    $userSid.Value,
    [Security.Principal.SecurityIdentifier]::new(
        [Security.Principal.WellKnownSidType]::LocalSystemSid, $null).Value,
    [Security.Principal.SecurityIdentifier]::new(
        [Security.Principal.WellKnownSidType]::BuiltinAdministratorsSid, $null).Value,
    ([Security.Principal.NTAccount]::new('NT SERVICE', 'TrustedInstaller')).Translate(
        [Security.Principal.SecurityIdentifier]).Value,
    [Security.Principal.SecurityIdentifier]::new(
        [Security.Principal.WellKnownSidType]::CreatorOwnerSid, $null).Value
)
$writeMask = [Security.AccessControl.FileSystemRights]::Write -bor
    [Security.AccessControl.FileSystemRights]::Delete -bor
    [Security.AccessControl.FileSystemRights]::DeleteSubdirectoriesAndFiles -bor
    [Security.AccessControl.FileSystemRights]::ChangePermissions -bor
    [Security.AccessControl.FileSystemRights]::TakeOwnership

function Assert-TrustedAcl {
    param([string] $Path, [bool] $IsDirectory)
    $access = if ($IsDirectory) { [IO.Directory]::GetAccessControl($Path) }
              else { [IO.File]::GetAccessControl($Path) }
    $owner = $access.GetOwner([Security.Principal.SecurityIdentifier]).Value
    if ($allowedWriters -cnotcontains $owner) {
        throw "An unapproved principal owns an installed file or directory: $Path"
    }
    foreach ($rule in $access.GetAccessRules($true, $true,
        [Security.Principal.SecurityIdentifier])) {
        if ($rule.AccessControlType -eq [Security.AccessControl.AccessControlType]::Allow -and
            ($rule.FileSystemRights -band $writeMask) -ne 0 -and
            $allowedWriters -cnotcontains $rule.IdentityReference.Value) {
            throw "An ordinary other user can modify an installed file or directory: $Path"
        }
    }
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($PackageZip))
try {
    $payload = @(
        'SapHost.App.exe',
        'SapHost.App.exe.config',
        'SapHost.Core.dll',
        'SapHost.Ipc.dll',
        'SapHost.Sdk.dll',
        'Assets/companion-menu.bmp',
        'companion/sap-b1-companion.exe'
    )
    if ($null -ne $archive.GetEntry('X64Client/SapHost.AssignedPackage.policy')) {
        $payload += 'SapHost.AssignedPackage.policy'
    }
    Assert-TrustedAcl -Path $installed -IsDirectory $true
    foreach ($subdirectory in @('Assets', 'companion')) {
        $path = Join-Path $installed $subdirectory
        if (-not (Test-Path -LiteralPath $path -PathType Container) -or
            ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint)) {
            throw "An installed subdirectory is missing or redirected: $subdirectory"
        }
        Assert-TrustedAcl -Path $path -IsDirectory $true
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        foreach ($relative in $payload) {
            $path = Join-Path $installed $relative.Replace('/', '\')
            if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or
                ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint)) {
                throw "An installed payload file is missing or redirected: $relative"
            }
            Assert-TrustedAcl -Path $path -IsDirectory $false
            $entry = $archive.GetEntry('X64Client/' + $relative)
            if ($null -eq $entry) { throw "The ZIP payload file is missing: $relative" }
            $stream = $entry.Open()
            try { $zipHash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
            finally { $stream.Dispose() }
            if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $zipHash) {
                throw "An installed payload file differs from the approved ZIP: $relative"
            }
        }
    }
    finally { $sha.Dispose() }
}
finally { $archive.Dispose() }

foreach ($conflict in @('SapHost.LiveTest.local.config', 'SapHost.Phase3.local.config',
                       'SapHost.Phase4.local.config', 'SapHost.Phase4B.local.config')) {
    if (Test-Path -LiteralPath (Join-Path $installed $conflict)) {
        throw "A conflicting local authorization file is installed: $conflict"
    }
}
$hostExecutable = Join-Path $installed 'SapHost.App.exe'
$process = Start-Process -FilePath $hostExecutable -ArgumentList '--verify-package-profile' -Wait -PassThru -WindowStyle Hidden
if ($process.ExitCode -ne 0) { throw 'The installed host rejected its package policy or executable pins.' }
Write-Output 'SAP-installed payload and ACL verification: PASS'
Write-Output 'SAP COM activation: NOT PERFORMED'

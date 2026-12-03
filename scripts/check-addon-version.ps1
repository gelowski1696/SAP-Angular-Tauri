[CmdletBinding()]
param([string] $AddonConfigPath = '')

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $AddonConfigPath) { $AddonConfigPath = Join-Path $root 'addon.config.json' }
. (Join-Path $PSScriptRoot 'addon-config.ps1')
$config = Get-AddonConfig -Path $AddonConfigPath
$baseVersion = ($config.version -split '\.')[0..2] -join '.'
$package = Get-Content -LiteralPath (Join-Path $root 'apps\desktop\package.json') -Raw | ConvertFrom-Json
$packageLock = Get-Content -LiteralPath (Join-Path $root 'apps\desktop\package-lock.json') -Raw
$tauri = Get-Content -LiteralPath (Join-Path $root 'apps\desktop\src-tauri\tauri.conf.json') -Raw | ConvertFrom-Json
$cargo = Get-Content -LiteralPath (Join-Path $root 'apps\desktop\src-tauri\Cargo.toml') -Raw
$cargoLock = Get-Content -LiteralPath (Join-Path $root 'apps\desktop\src-tauri\Cargo.lock') -Raw
$cargoVersion = [regex]::Match($cargo, '(?s)\A\[package\].*?^version = "([^"]+)"', [Text.RegularExpressions.RegexOptions]::Multiline)
$cargoLockVersion = [regex]::Match($cargoLock, '(?m)^name = "sap-b1-companion"\r?\nversion = "([^"]+)"')
$lockVersions = [regex]::Matches($packageLock, '"version"\s*:\s*"([^"]+)"')
if (-not $cargoVersion.Success -or -not $cargoLockVersion.Success -or
    $lockVersions.Count -lt 2 -or
    $package.version -cne $baseVersion -or
    $lockVersions[0].Groups[1].Value -cne $baseVersion -or
    $lockVersions[1].Groups[1].Value -cne $baseVersion -or
    $tauri.version -cne $baseVersion -or
    $cargoVersion.Groups[1].Value -cne $baseVersion -or
    $cargoLockVersion.Groups[1].Value -cne $baseVersion) {
    throw "Version mismatch. Set npm, npm lock, Tauri, Cargo, and Cargo lock to $baseVersion for ARD version $($config.version)."
}
Write-Output "Add-on version check: PASS; desktop=$baseVersion; ARD=$($config.version)"

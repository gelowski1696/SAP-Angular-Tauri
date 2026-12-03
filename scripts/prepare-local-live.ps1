[CmdletBinding()]
param(
    [switch] $ApproveLiveScope,
    [switch] $ReplaceExistingAuthorization,
    [Parameter(Mandatory = $true)] [string] $ExpectedCompanyDatabase,
    [Parameter(Mandatory = $true)] [string] $SmokeItemCode,
    [string] $AddonConfigPath = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
if (-not $ApproveLiveScope) {
    throw 'Explicit -ApproveLiveScope is required to prepare UI/DI attachment, a temporary menu, authenticated IPC, and read-only item retrieval.'
}

$root = Split-Path -Parent $PSScriptRoot
if (-not $AddonConfigPath) { $AddonConfigPath = Join-Path $root 'addon.config.json' }
. (Join-Path $PSScriptRoot 'addon-config.ps1')
$config = Get-AddonConfig -Path $AddonConfigPath
if ($ExpectedCompanyDatabase -cnotmatch '^[A-Za-z0-9_]{1,128}$' -or
    [string]::IsNullOrWhiteSpace($SmokeItemCode) -or $SmokeItemCode.Length -gt 50 -or
    $SmokeItemCode -cne $SmokeItemCode.Trim() -or $SmokeItemCode -match '[\x00-\x1F]') {
    throw 'Provide a valid expected company database and smoke item code.'
}
$release = Join-Path $root 'apps\sap-host\src\SapHost.App\bin\x64\Release\net48'
$host = Join-Path $release 'SapHost.App.exe'
$companion = Join-Path $root 'apps\desktop\src-tauri\target\release\sap-b1-companion.exe'
foreach ($file in @($host, $companion)) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Required Release executable is missing: $file" }
}
$packagedProfile = Join-Path $env:LOCALAPPDATA 'SapB1AngularTauri\phase-04b\profile.dpapi'
if (Test-Path -LiteralPath $packagedProfile) {
    throw 'A packaged profile is present for this Windows user. The local development launcher cannot share that profile.'
}
if (Test-Path -LiteralPath (Join-Path $release 'SapHost.Phase3.local.config')) {
    throw 'An obsolete Phase 3 authorization file is present in the Release directory.'
}
if (@(Get-CimInstance Win32_Process -Filter "Name = 'SapHost.App.exe'" -ErrorAction Stop).Count -gt 0) {
    throw 'Stop the SAP host before replacing local authorization files.'
}

$user = [Security.Principal.WindowsIdentity]::GetCurrent().User
if ($null -eq $user) { throw 'The current Windows user SID is unavailable.' }
$security = [Security.AccessControl.FileSecurity]::new()
$security.SetAccessRuleProtection($true, $false)
$security.SetOwner($user)
$security.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
    $user, [Security.AccessControl.FileSystemRights]::FullControl,
    [Security.AccessControl.AccessControlType]::Allow))

function Write-PrivateAuthorization {
    param([string] $Path, [string[]] $Lines)
    if (Test-Path -LiteralPath $Path) {
        if (-not $ReplaceExistingAuthorization) { throw "Local authorization already exists: $Path" }
        if ((Get-Item -LiteralPath $Path).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw 'A local authorization path is a reparse point.'
        }
    }
    $temporary = Join-Path $release ([IO.Path]::GetFileName($Path) + '-' + [Guid]::NewGuid().ToString('N') + '.tmp')
    $bytes = [Text.UTF8Encoding]::new($false).GetBytes(($Lines -join "`n") + "`n")
    $stream = [IO.FileStream]::new($temporary, [IO.FileMode]::CreateNew,
        [Security.AccessControl.FileSystemRights]::Write, [IO.FileShare]::None,
        4096, [IO.FileOptions]::None, $security)
    try { $stream.Write($bytes, 0, $bytes.Length); $stream.Flush() }
    finally { $stream.Dispose(); [Array]::Clear($bytes, 0, $bytes.Length) }
    if (Test-Path -LiteralPath $Path) { [IO.File]::Replace($temporary, $Path, $null) }
    else { [IO.File]::Move($temporary, $Path) }
}

$liveLines = @(
    'Mode=PHASE2B_LIVE_TEST',
    "ExpectedCompany=$ExpectedCompanyDatabase",
    "ExpectedItemCode=$SmokeItemCode",
    "ExpectedBuild=$($config.sapBuild)",
    'LiveAttachmentApproved=true',
    'SapUserPermissionsConfirmed=true',
    'SapLicensingConfirmed=true',
    'StartupProcedureConfirmed=true',
    'ItemReadApproved=true',
    'TemporaryMenuApproved=true'
)
$menuLines = @(
    'Mode=PHASE4A_MENU_LIVE',
    "ExpectedCompany=$ExpectedCompanyDatabase",
    "ExpectedItemCode=$SmokeItemCode",
    'UiDiAttachmentApproved=true',
    'TemporaryMenuApproved=true',
    'CompanionLaunchApproved=true',
    'LocalAuthenticatedIpcApproved=true',
    'ReadOnlyItemApproved=true',
    'TemporaryMenuRemovalApproved=true',
    "WorkspaceRoot=$root",
    "CompanionSha256=$((Get-FileHash -LiteralPath $companion -Algorithm SHA256).Hash)"
)
Write-PrivateAuthorization -Path (Join-Path $release 'SapHost.LiveTest.local.config') -Lines $liveLines
Write-PrivateAuthorization -Path (Join-Path $release 'SapHost.Phase4.local.config') -Lines $menuLines
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'start-phase-04a-live.ps1') -ValidateOnly `
    -ExpectedCompanyDatabase $ExpectedCompanyDatabase -SmokeItemCode $SmokeItemCode
if ($LASTEXITCODE -ne 0) { throw 'The generated local authorization failed launcher preflight.' }
Write-Output "Local read-only development authorization: PASS; scope=$ExpectedCompanyDatabase/$SmokeItemCode."
Write-Output 'SAP attachment: NOT RUN'

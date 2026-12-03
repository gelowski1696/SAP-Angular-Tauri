[CmdletBinding()]
param(
    [switch] $ValidateOnly,
    [switch] $UseEnv,
    [Parameter(Mandatory = $true)] [string] $ExpectedCompanyDatabase,
    [Parameter(Mandatory = $true)] [string] $SmokeItemCode
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$releaseDirectory = Join-Path $repositoryRoot 'apps\sap-host\src\SapHost.App\bin\x64\Release\net48'
$phase2File = Join-Path $releaseDirectory 'SapHost.LiveTest.local.config'
$phase3File = Join-Path $releaseDirectory 'SapHost.Phase3.local.config'
$phase4File = Join-Path $releaseDirectory 'SapHost.Phase4.local.config'
$hostExecutable = Join-Path $releaseDirectory 'SapHost.App.exe'
$companionExecutable = Join-Path $repositoryRoot 'apps\desktop\src-tauri\target\release\sap-b1-companion.exe'
$identifierVariable = 'SAP_B1_ADDON_IDENTIFIER'
. (Join-Path $PSScriptRoot 'addon-config.ps1')
$addonConfig = Get-AddonConfig -Path (Join-Path $repositoryRoot 'addon.config.json')
if ($ExpectedCompanyDatabase -cnotmatch '^[A-Za-z0-9_]{1,128}$' -or
    [string]::IsNullOrWhiteSpace($SmokeItemCode) -or $SmokeItemCode.Length -gt 50 -or
    $SmokeItemCode -cne $SmokeItemCode.Trim() -or $SmokeItemCode -match '[\x00-\x1F]') {
    throw 'Provide a valid expected company database and smoke item code.'
}

foreach ($file in @($hostExecutable, $phase2File, $phase4File, $companionExecutable)) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Phase 4A preflight missing required local file: $file" }
}
if (Test-Path -LiteralPath $phase3File) { throw 'Remove the old Phase 3B IPC authorization file before Phase 4A startup.' }

$phase2Expected = @(
    'Mode=PHASE2B_LIVE_TEST',
    "ExpectedCompany=$ExpectedCompanyDatabase",
    "ExpectedItemCode=$SmokeItemCode",
    "ExpectedBuild=$($addonConfig.sapBuild)",
    'LiveAttachmentApproved=true',
    'SapUserPermissionsConfirmed=true',
    'SapLicensingConfirmed=true',
    'StartupProcedureConfirmed=true',
    'ItemReadApproved=true',
    'TemporaryMenuApproved=true'
)
$phase2 = @(Get-Content -LiteralPath $phase2File | ForEach-Object { $_.Trim() } |
    Where-Object { $_ -and -not $_.StartsWith('#') })
if ($phase2.Count -ne $phase2Expected.Count) { throw 'The local live authorization is incomplete or outside the configured scope.' }
for ($index = 0; $index -lt $phase2Expected.Count; $index++) {
    if ($phase2[$index] -cne $phase2Expected[$index]) { throw 'The local live authorization is incomplete or outside the configured scope.' }
}

$expected = @(
    'Mode=PHASE4A_MENU_LIVE',
    "ExpectedCompany=$ExpectedCompanyDatabase",
    "ExpectedItemCode=$SmokeItemCode",
    'UiDiAttachmentApproved=true',
    'TemporaryMenuApproved=true',
    'CompanionLaunchApproved=true',
    'LocalAuthenticatedIpcApproved=true',
    'ReadOnlyItemApproved=true',
    'TemporaryMenuRemovalApproved=true',
    "WorkspaceRoot=$repositoryRoot",
    "CompanionSha256=$((Get-FileHash -LiteralPath $companionExecutable -Algorithm SHA256).Hash)"
)
$actual = @(Get-Content -LiteralPath $phase4File)
if ($actual.Count -ne $expected.Count) { throw 'Phase 4A authorization or executable pin is invalid.' }
for ($index = 0; $index -lt $expected.Count; $index++) {
    if ($actual[$index].Trim() -cne $expected[$index]) { throw 'Phase 4A authorization or executable pin is invalid.' }
}

if ($ValidateOnly) {
    Write-Output 'Phase 4A local launch preflight: PASS'
    Write-Output 'Live SAP execution: NOT RUN'
    exit 0
}

function ConvertFrom-LocalSecureInput {
    param([Parameter(Mandatory = $true)] [Security.SecureString] $Value)
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Value)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
}

$secureIdentifier = $null
$secureStartupArgument = $null
$identifier = $null
$startupArgument = $null
$hostExitCode = 1
$previousIdentifier = [Environment]::GetEnvironmentVariable($identifierVariable, 'Process')
try {
    if ($UseEnv) {
        . (Join-Path $PSScriptRoot 'local-env.ps1')
        $localValues = Get-LocalEnv -Path (Join-Path $repositoryRoot '.env')
        $identifier = $localValues['SAP_B1_ADDON_IDENTIFIER']
        $startupArgument = $localValues['SAP_B1_SDK_DEV_CONNECTION']
    }
    else {
        $secureIdentifier = Read-Host 'Paste the SAP Implementation Add-On Identifier (input is masked)' -AsSecureString
        $secureStartupArgument = Read-Host 'Paste the SDK development connection value (input is masked)' -AsSecureString
        $identifier = ConvertFrom-LocalSecureInput $secureIdentifier
        $startupArgument = ConvertFrom-LocalSecureInput $secureStartupArgument
    }
    if ([string]::IsNullOrWhiteSpace($identifier) -or [string]::IsNullOrWhiteSpace($startupArgument)) {
        throw 'Both masked values are required.'
    }
    if ($identifier.IndexOfAny([char[]](0..31)) -ge 0 -or $startupArgument.IndexOfAny([char[]](0..31)) -ge 0) {
        throw 'A masked value contains a control character.'
    }
    if (Get-Command 'Set-Clipboard' -ErrorAction SilentlyContinue) { Set-Clipboard -Value $null }
    [Environment]::SetEnvironmentVariable($identifierVariable, $identifier, 'Process')
    & $hostExecutable $startupArgument
    $hostExitCode = $LASTEXITCODE
}
finally {
    [Environment]::SetEnvironmentVariable($identifierVariable, $previousIdentifier, 'Process')
    $identifier = $null
    $startupArgument = $null
    if ($null -ne $secureIdentifier) { $secureIdentifier.Dispose() }
    if ($null -ne $secureStartupArgument) { $secureStartupArgument.Dispose() }
    if (Get-Command 'Set-Clipboard' -ErrorAction SilentlyContinue) { Set-Clipboard -Value $null }
}
exit $hostExitCode

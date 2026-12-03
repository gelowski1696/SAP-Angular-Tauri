[CmdletBinding()]
param([switch] $InitializeEmpty)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'local-env.ps1')

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$path = Join-Path $repositoryRoot '.env'
$user = [Security.Principal.WindowsIdentity]::GetCurrent().User
if ($null -eq $user) { throw 'The current Windows user SID is unavailable.' }
if (Test-Path -LiteralPath $path) { Assert-PrivateEnvFile -Path $path }

function ConvertFrom-MaskedInput {
    param([Parameter(Mandatory = $true)] [Security.SecureString] $Value)
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Value)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
}

$secureIdentifier = $null
$secureConnection = $null
$identifier = ''
$connection = ''
try {
    if (-not $InitializeEmpty) {
        $secureIdentifier = Read-Host 'SAP Implementation Add-On Identifier (masked)' -AsSecureString
        $secureConnection = Read-Host 'SAP SDK development connection value (masked)' -AsSecureString
        $identifier = ConvertFrom-MaskedInput $secureIdentifier
        $connection = ConvertFrom-MaskedInput $secureConnection
        if ([string]::IsNullOrWhiteSpace($identifier) -or [string]::IsNullOrWhiteSpace($connection)) {
            throw 'Both values are required.'
        }
    }
    foreach ($value in @($identifier, $connection)) {
        if ($value.IndexOfAny([char[]](0..31)) -ge 0) {
            throw 'Values must not contain control characters.'
        }
    }
    $content = "SAP_B1_ADDON_IDENTIFIER=$identifier`nSAP_B1_SDK_DEV_CONNECTION=$connection`n"
    $bytes = [Text.UTF8Encoding]::new($false).GetBytes($content)
    $security = [Security.AccessControl.FileSecurity]::new()
    $security.SetAccessRuleProtection($true, $false)
    $security.SetOwner($user)
    $security.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
        $user, [Security.AccessControl.FileSystemRights]::FullControl,
        [Security.AccessControl.AccessControlType]::Allow))
    $temporary = Join-Path $repositoryRoot ('.env-' + [Guid]::NewGuid().ToString('N') + '.tmp')
    $stream = [IO.FileStream]::new($temporary, [IO.FileMode]::CreateNew,
        [Security.AccessControl.FileSystemRights]::Write, [IO.FileShare]::None,
        4096, [IO.FileOptions]::None, $security)
    try { $stream.Write($bytes, 0, $bytes.Length); $stream.Flush() }
    finally { $stream.Dispose() }
    if (Test-Path -LiteralPath $path) { [IO.File]::Replace($temporary, $path, $null) }
    else { [IO.File]::Move($temporary, $path) }
    Assert-PrivateEnvFile -Path $path
    Write-Output $(if ($InitializeEmpty) { 'Private .env initialized with empty values.' }
                   else { 'Private .env updated for the current Windows user.' })
}
finally {
    $identifier = $null
    $connection = $null
    if ($null -ne $secureIdentifier) { $secureIdentifier.Dispose() }
    if ($null -ne $secureConnection) { $secureConnection.Dispose() }
}

[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',

    [string] $SapBusinessOneSdkPath = '',
    [switch] $Windowless
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $repositoryRoot 'apps\sap-host\SapHost.sln'
$vswhere = 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe'

function Get-PeMachine {
    param([Parameter(Mandatory = $true)] [string] $Path)

    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $reader = New-Object System.IO.BinaryReader($stream)
        if ($reader.ReadUInt16() -ne 0x5A4D) { return 'NotPE' }
        $stream.Position = 0x3C
        $peOffset = $reader.ReadInt32()
        $stream.Position = $peOffset
        if ($reader.ReadUInt32() -ne 0x00004550) { return 'InvalidPE' }
        switch ($reader.ReadUInt16()) {
            0x014c { return 'x86' }
            0x8664 { return 'x64' }
            0xAA64 { return 'ARM64' }
            default { return 'Unknown' }
        }
    }
    finally {
        $stream.Dispose()
    }
}

if (-not (Test-Path -LiteralPath $vswhere)) {
    throw "Visual Studio locator was not found at $vswhere. Install Visual Studio Build Tools with MSBuild."
}

$visualStudioPath = (& $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath).Trim()
if (-not $visualStudioPath) {
    throw 'No Visual Studio installation containing MSBuild was found.'
}

$msbuild = Join-Path $visualStudioPath 'MSBuild\Current\Bin\MSBuild.exe'
if (-not (Test-Path -LiteralPath $msbuild)) {
    throw "MSBuild was not found at $msbuild."
}

if (-not $SapBusinessOneSdkPath) {
    $sdkRegistration = Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
        Where-Object {
            $_.PSObject.Properties['DisplayName'] -and
            $_.PSObject.Properties['InstallLocation'] -and
            $_.DisplayName -eq 'SAP Business One Software Development Kit' -and
            $_.InstallLocation
        } |
        Select-Object -First 1

    if ($sdkRegistration) {
        $SapBusinessOneSdkPath = Join-Path $sdkRegistration.InstallLocation 'Lib\SAPBusinessOneSDK.dll'
    }
}

if (-not $SapBusinessOneSdkPath -or -not (Test-Path -LiteralPath $SapBusinessOneSdkPath -PathType Leaf)) {
    throw 'Installed SAPBusinessOneSDK.dll was not found. Pass -SapBusinessOneSdkPath with the verified local SDK assembly path. Do not copy SAP binaries into the repository.'
}

$sdkAssembly = [System.Reflection.AssemblyName]::GetAssemblyName($SapBusinessOneSdkPath)
if ($sdkAssembly.Name -ne 'SAPBusinessOneSDK') {
    throw "The configured SDK file has unexpected assembly name '$($sdkAssembly.Name)'."
}

$dotnet = Get-Command 'dotnet' -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $dotnet) {
    throw 'The .NET SDK command was not found on PATH.'
}

$restoreArguments = @(
    $solution,
    '--ignore-failed-sources',
    '-p:Platform=x64',
    "-p:SAPBusinessOneSdkPath=$SapBusinessOneSdkPath"
)

& $dotnet.Source restore @restoreArguments
if ($LASTEXITCODE -ne 0) {
    throw "dotnet restore failed with exit code $LASTEXITCODE."
}

$buildArguments = @(
    $solution,
    '--configuration', $Configuration,
    '--no-restore',
    '--nologo',
    '-p:Platform=x64',
    "-p:SAPBusinessOneSdkPath=$SapBusinessOneSdkPath"
)

& $dotnet.Source build @buildArguments
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE."
}

$hostExecutable = Join-Path $repositoryRoot "apps\sap-host\src\SapHost.App\bin\x64\$Configuration\net48\SapHost.App.exe"
if (-not (Test-Path -LiteralPath $hostExecutable -PathType Leaf)) {
    throw "Expected host executable was not produced: $hostExecutable"
}

$machine = Get-PeMachine -Path $hostExecutable
if ($machine -ne 'x64') {
    throw "Host architecture verification failed: expected x64, observed $machine."
}

$hash = Get-FileHash -LiteralPath $hostExecutable -Algorithm SHA256
Write-Output "SAP SDK reference: $SapBusinessOneSdkPath"
Write-Output "SAP SDK assembly: $($sdkAssembly.FullName)"
Write-Output "Build tooling: $($dotnet.Source) SDK $(& $dotnet.Source --version); SDK-style MSBuild"
Write-Output "Visual Studio MSBuild availability: $msbuild"
Write-Output "Host executable: $hostExecutable"
Write-Output "Host architecture: $machine"
Write-Output "Host SHA-256: $($hash.Hash)"
Write-Output "SAP host $Configuration build: PASS"

if ($Windowless) {
    $appProject = Join-Path $repositoryRoot 'apps\sap-host\src\SapHost.App\SapHost.App.csproj'
    & $dotnet.Source build $appProject --configuration $Configuration --no-restore --nologo `
        '-p:Platform=x64' '-p:SapHostWindowless=true' "-p:SAPBusinessOneSdkPath=$SapBusinessOneSdkPath"
    if ($LASTEXITCODE -ne 0) { throw 'Windowless SAP host build failed.' }
    $windowlessHost = Join-Path $repositoryRoot "apps\sap-host\src\SapHost.App\bin\windowless\x64\$Configuration\net48\SapHost.App.exe"
    if (-not (Test-Path -LiteralPath $windowlessHost -PathType Leaf) -or
        (Get-PeMachine -Path $windowlessHost) -ne 'x64') {
        throw 'The windowless x64 host output is missing or has the wrong architecture.'
    }
    $stream = [IO.File]::OpenRead($windowlessHost)
    try {
        $reader = [IO.BinaryReader]::new($stream)
        $stream.Position = 0x3c
        $peOffset = $reader.ReadInt32()
        $stream.Position = $peOffset + 4 + 20 + 68
        if ($reader.ReadUInt16() -ne 2) { throw 'Packaged host is not a Windows GUI subsystem executable.' }
    }
    finally { $stream.Dispose() }
    Write-Output "Windowless host: $windowlessHost"
    Write-Output 'Windowless host subsystem: Windows GUI (2); PASS'
}

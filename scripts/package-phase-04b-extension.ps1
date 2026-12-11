[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)] [string] $StageDirectory,
    [string] $OutputDirectory = '',
    [string] $AddonConfigPath = '',
    [string] $ExtensionPackagePath = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$repositoryRoot = Split-Path -Parent $PSScriptRoot
if (-not $AddonConfigPath) { $AddonConfigPath = Join-Path $repositoryRoot 'addon.config.json' }
. (Join-Path $PSScriptRoot 'addon-config.ps1')
$addonConfig = Get-AddonConfig -Path $AddonConfigPath
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'check-addon-version.ps1') -AddonConfigPath $AddonConfigPath
if ($LASTEXITCODE -ne 0) { throw 'The add-on and desktop versions do not match.' }
$stage = [IO.Path]::GetFullPath($StageDirectory)
$verifier = Join-Path $PSScriptRoot 'verify-phase-04b-package.ps1'
& powershell -NoProfile -ExecutionPolicy Bypass -File $verifier -PackageDirectory $stage
if ($LASTEXITCODE -ne 0) { throw 'The input stage failed verification.' }

$hostDirectory = Join-Path $stage 'host'
$hostExecutable = Join-Path $hostDirectory 'SapHost.App.exe'
$sdkTool = $ExtensionPackagePath
if (-not $sdkTool) {
    $sdkRoot = ${env:ProgramFiles(x86)}
    if ($sdkRoot) { $sdkTool = Join-Path $sdkRoot 'SAP\SAP Business One SDK\Tools\ExtensionPackage\ExtensionPackage.exe' }
}
if (-not (Test-Path -LiteralPath $sdkTool -PathType Leaf)) { throw 'The installed ExtensionPackage.exe is unavailable.' }
$toolSignature = Get-AuthenticodeSignature -LiteralPath $sdkTool
if ($toolSignature.Status -ne 'Valid' -or
    $null -eq $toolSignature.SignerCertificate -or
    $toolSignature.SignerCertificate.Subject -notmatch '(^|,\s*)O=SAP SE(,|$)') {
    throw 'The installed ExtensionPackage.exe signature is not valid.'
}
$stageManifest = Get-Content -LiteralPath (Join-Path $stage 'manifest.json') -Raw | ConvertFrom-Json
$policyLines = @(Get-Content -LiteralPath (Join-Path $hostDirectory 'SapHost.AssignedPackage.policy'))
if ($policyLines.Count -ne 11 -or
    $policyLines[1] -cne "ExpectedBuild=$($addonConfig.sapBuild)") {
    throw 'The staged SAP build policy differs from addon.config.json.'
}
$version = [string]$stageManifest.packageVersion
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'The stage version is invalid.' }
$extensionVersion = [string]$addonConfig.version
if ($extensionVersion -cne "$version.$($extensionVersion.Split('.')[3])") {
    throw 'The add-on version must use the staged desktop version as its first three components.'
}
$extensionName = [string]$addonConfig.name
$provider = [string]$addonConfig.provider
$providerNamespace = [string]$addonConfig.namespace
$contact = [string]$addonConfig.contact

if (-not $OutputDirectory) {
    $suffix = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $OutputDirectory = Join-Path $repositoryRoot "artifacts\phase-04b\extension-$suffix"
}
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'The extension output already exists.' }
$currentUser = [Security.Principal.WindowsIdentity]::GetCurrent().User
if ($null -eq $currentUser) { throw 'The current Windows user SID is unavailable.' }
$outputSecurity = [Security.AccessControl.DirectorySecurity]::new()
$outputSecurity.SetAccessRuleProtection($true, $false)
$outputSecurity.SetOwner($currentUser)
$outputSecurity.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
    $currentUser, [Security.AccessControl.FileSystemRights]::FullControl,
    [Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit',
    [Security.AccessControl.PropagationFlags]::None,
    [Security.AccessControl.AccessControlType]::Allow))
[IO.Directory]::CreateDirectory($output, $outputSecurity) | Out-Null

$payload = @(
    'SapHost.App.exe',
    'SapHost.App.exe.config',
    'SapHost.Core.dll',
    'SapHost.Ipc.dll',
    'SapHost.Sdk.dll',
    'Assets\companion-menu.bmp',
    'companion\sap-b1-companion.exe',
    'SapHost.AssignedPackage.policy'
)
$fileXml = ($payload | ForEach-Object {
    $escaped = [Security.SecurityElement]::Escape($_)
    "          <File FileName=`"$escaped`"><Actions /></File>"
}) -join "`n"
$hostPathXml = [Security.SecurityElement]::Escape($hostExecutable)
$sourceArd = Join-Path $output 'SOURCE-ADDON.ard'
$extensionNameXml = [Security.SecurityElement]::Escape($extensionName)
$providerXml = [Security.SecurityElement]::Escape($provider)
$providerNamespaceXml = [Security.SecurityElement]::Escape($providerNamespace)
$contactXml = [Security.SecurityElement]::Escape($contact)
$xml = @"
<?xml version="1.0" encoding="utf-8"?>
<AddOnRegData xmlns:xsd="http://www.w3.org/2001/XMLSchema"
              xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
              SlientInstallation="No" SlientUpgrade="No"
              Partnernmsp="$providerNamespaceXml" SchemaVersion="3.0"
              Type="LightAddOn" MultipleVersion="false" OnDemand="True" OnPremise="False"
              ExtName="$extensionNameXml" ExtVersion="$extensionVersion"
              Contdata="$contactXml" Partner="$providerXml" DBType="MSSQL" ClientType="A">
  <Validity><SBOCompatibility /></Validity>
  <Configuration>
    <Repository><Properties /></Repository>
    <Deployment><Properties /></Deployment>
    <Assignment><Properties>
      <Property Name="B1AT_SCOPE" Value="SALES_ORDER_WRITE" Description="Sales-order access for this assigned company" />
      <Property Name="B1AT_REPORTS" Value="READ_ONLY" Description="Read-only item report queries for this assigned company" />
    </Properties></Assignment>
  </Configuration>
  <Addons>
    <Addon Name="$extensionNameXml" Group="" ForceFlag="False"
           Visible="False" AutoAssign="False" SelfUpgrd="False">
      <x86 AddonExe=""><Installation><Files /></Installation><Uninstallation><Files /></Uninstallation></x86>
      <x64 AddonExe="$hostPathXml">
        <Installation><Files>
$fileXml
        </Files></Installation>
        <Uninstallation><Files>
$fileXml
        </Files></Uninstallation>
      </x64>
    </Addon>
  </Addons>
  <XApps><XApp Name="" Path="" FileName="" /></XApps>
  <UDQs><UDQ udqname=""><Hana FileName="" /></UDQ></UDQs>
</AddOnRegData>
"@
[IO.File]::WriteAllText($sourceArd, $xml + "`n", [Text.UTF8Encoding]::new($false))

$zip = Join-Path $output "$extensionName.zip"
& $sdkTool "/64:$hostExecutable" "/s:$sourceArd" "/p:$zip"
if ($LASTEXITCODE -ne 0) { throw "ExtensionPackage.exe failed with exit code $LASTEXITCODE." }
$zipComplete = $false
for ($attempt = 0; $attempt -lt 100 -and -not $zipComplete; $attempt++) {
    if (Test-Path -LiteralPath $zip -PathType Leaf) {
        try {
            $file = [IO.File]::Open($zip, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
            try { $zipComplete = $file.Length -gt 0 }
            finally { $file.Dispose() }
        }
        catch [IO.IOException] { }
    }
    if (-not $zipComplete) { Start-Sleep -Milliseconds 200 }
}
if (-not $zipComplete) { throw 'ExtensionPackage.exe did not create a complete ZIP.' }

Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    $entries = @($archive.Entries | Where-Object { $_.Name -ne '' })
    $expectedPayload = @($payload | ForEach-Object { 'X64Client/' + $_.Replace('\', '/') })
    $ardEntries = @($entries | Where-Object { $_.FullName -match '^[^/]+\.ard$' })
    if ($ardEntries.Count -ne 1) { throw 'The ZIP must have one root ARD.' }
    $expected = @($expectedPayload + $ardEntries[0].FullName)
    $actual = @($entries | ForEach-Object { $_.FullName })
    if ($actual.Count -ne $expected.Count -or @($actual | Where-Object { $expected -cnotcontains $_ }).Count -ne 0) {
        throw 'The ZIP file list differs from the explicit payload allowlist.'
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        foreach ($relative in $expectedPayload) {
            $entry = @($entries | Where-Object { $_.FullName -ceq $relative })
            if ($entry.Count -ne 1) { throw "The ZIP has a missing or duplicate entry: $relative" }
            $source = Join-Path $hostDirectory ($relative.Substring(10).Replace('/', '\'))
            $stream = $entry[0].Open()
            try { $actualHash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
            finally { $stream.Dispose() }
            if ($actualHash -cne (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash) {
                throw "The ZIP payload differs from the verified stage: $relative"
            }
        }
    }
    finally { $sha.Dispose() }
    $ardStream = [IO.StreamReader]::new($ardEntries[0].Open())
    try { $packagedArd = [xml]$ardStream.ReadToEnd() }
    finally { $ardStream.Dispose() }
    if ($packagedArd.AddOnRegData.Addons.Addon.x64.AddonExe -cne 'SapHost.App.exe' -or
        $packagedArd.AddOnRegData.Addons.Addon.x64.ExeDir -cne 'X64Client' -or
        $packagedArd.AddOnRegData.ExtName -cne $extensionName -or
        $packagedArd.AddOnRegData.Partner -cne $provider -or
        $packagedArd.AddOnRegData.Partnernmsp -cne $providerNamespace -or
        $packagedArd.AddOnRegData.Contdata -cne $contact -or
        $packagedArd.AddOnRegData.ExtVersion -cne $extensionVersion -or
        $packagedArd.AddOnRegData.DBType -cne 'MSSQL' -or
        $packagedArd.AddOnRegData.ClientType -cne 'A' -or
        @($packagedArd.AddOnRegData.Configuration.Assignment.Properties.Property).Count -ne 2 -or
        @($packagedArd.AddOnRegData.Configuration.Assignment.Properties.Property | Where-Object {
            $_.Name -ceq 'B1AT_SCOPE' -and $_.Value -ceq 'SALES_ORDER_WRITE'
        }).Count -ne 1 -or
        @($packagedArd.AddOnRegData.Configuration.Assignment.Properties.Property | Where-Object {
            $_.Name -ceq 'B1AT_REPORTS' -and $_.Value -ceq 'READ_ONLY'
        }).Count -ne 1) {
        throw 'The packaged ARD does not describe the intended x64 host or review identity.'
    }
    foreach ($operation in @('Installation', 'Uninstallation')) {
        $listed = @($packagedArd.AddOnRegData.Addons.Addon.x64.$operation.Files.File)
        $listedNames = @($listed | ForEach-Object { $_.FileName.Replace('\', '/') })
        if ($listedNames.Count -ne $expectedPayload.Count -or
            @($listedNames | Where-Object { $expectedPayload -cnotcontains $_ }).Count -ne 0 -or
            @($listed | Where-Object { $_.SelectNodes('Actions/*').Count -ne 0 }).Count -ne 0) {
            throw "The packaged ARD $operation list differs from the expected files or contains actions."
        }
    }
}
finally { $archive.Dispose() }

$notice = @'
SAP Business One extension package for offline review.
Built from a verified stage with the installed SAP SDK ExtensionPackage tool.
Verify SAP compatibility, target company, and operator authorization before import or assignment.
Provision the current-user protected live profile before launch.
No SAP SDK binaries, credentials, startup values, or live authorization files are included.
'@
[IO.File]::WriteAllText((Join-Path $output 'REVIEW-NOTICE.txt'), $notice.Trim() + "`n", [Text.UTF8Encoding]::new($false))
Write-Output "SAP ExtensionPackage import candidate: PASS; zip=$zip"
Write-Output "ZIP SHA-256: $((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash)"
Write-Output 'SAP import, company assignment, registration, and live attachment: NOT RUN'

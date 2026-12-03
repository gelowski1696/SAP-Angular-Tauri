[CmdletBinding()]
param(
    [ValidateSet('All', 'Mock', 'LiveBuild', 'LiveTest')]
    [string] $Mode = 'All',

    [switch] $AsJson
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$checks = New-Object System.Collections.Generic.List[object]

function Add-Check {
    param(
        [Parameter(Mandatory = $true)] [string] $Scope,
        [Parameter(Mandatory = $true)] [string] $Name,
        [Parameter(Mandatory = $true)] [ValidateSet('PASS', 'BLOCKED', 'INFO')] [string] $Status,
        [Parameter(Mandatory = $true)] [string] $Actual,
        [string] $Action = ''
    )

    $checks.Add([pscustomobject]@{
        Scope  = $Scope
        Name   = $Name
        Status = $Status
        Actual = $Actual
        Action = $Action
    })
}

function Get-PeMachine {
    param([Parameter(Mandatory = $true)] [string] $Path)

    $stream = [System.IO.File]::Open(
        $Path,
        [System.IO.FileMode]::Open,
        [System.IO.FileAccess]::Read,
        [System.IO.FileShare]::ReadWrite
    )

    try {
        $reader = New-Object System.IO.BinaryReader($stream)
        if ($reader.ReadUInt16() -ne 0x5A4D) {
            return 'Not PE'
        }

        $stream.Position = 0x3C
        $peOffset = $reader.ReadInt32()
        $stream.Position = $peOffset
        if ($reader.ReadUInt32() -ne 0x00004550) {
            return 'Invalid PE'
        }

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

function Get-CommandVersion {
    param(
        [Parameter(Mandatory = $true)] [string] $Name,
        [Parameter(Mandatory = $true)] [string[]] $Arguments
    )

    $command = Get-Command $Name -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $command) {
        return $null
    }

    $output = & $command.Source @Arguments 2>&1
    return [pscustomobject]@{
        Path    = $command.Source
        Version = (($output | Out-String).Trim())
    }
}

function Get-InstalledApplication {
    param(
        [Parameter(Mandatory = $true)] [string] $DisplayName,
        [ValidateSet('64', '32', 'Any')] [string] $RegistryView = 'Any'
    )

    $roots = @()
    if ($RegistryView -eq '64' -or $RegistryView -eq 'Any') {
        $roots += 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*'
    }
    if ($RegistryView -eq '32' -or $RegistryView -eq 'Any') {
        $roots += 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*'
    }

    foreach ($root in $roots) {
        $match = Get-ItemProperty $root -ErrorAction SilentlyContinue |
            Where-Object {
                $_.PSObject.Properties['DisplayName'] -and
                $_.PSObject.Properties['InstallLocation'] -and
                $_.DisplayName -eq $DisplayName -and
                $_.InstallLocation
            } |
            Select-Object -First 1
        if ($match) {
            return $match
        }
    }

    return $null
}

function Add-FileCheck {
    param(
        [Parameter(Mandatory = $true)] [string] $Scope,
        [Parameter(Mandatory = $true)] [string] $Name,
        [string] $Path,
        [string] $ExpectedMachine = '',
        [string] $Action = ''
    )

    if (-not $Path -or -not (Test-Path -LiteralPath $Path)) {
        Add-Check $Scope $Name 'BLOCKED' 'Not found' $Action
        return
    }

    $item = Get-Item -LiteralPath $Path
    $machine = Get-PeMachine -Path $Path
    $actual = "Version $($item.VersionInfo.FileVersion); machine $machine; $Path"
    if ($ExpectedMachine -and $machine -ne $ExpectedMachine) {
        Add-Check $Scope $Name 'BLOCKED' $actual "Expected $ExpectedMachine. $Action"
    }
    else {
        Add-Check $Scope $Name 'PASS' $actual
    }
}

$os = Get-CimInstance Win32_OperatingSystem
$osArchitecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
if ($osArchitecture -eq 'X64') {
    Add-Check 'Mock' 'Windows x64' 'PASS' "$($os.Caption) $($os.Version), build $($os.BuildNumber), $osArchitecture"
}
else {
    Add-Check 'Mock' 'Windows x64' 'BLOCKED' "$($os.Caption), $osArchitecture" 'Use an x64 Windows development machine.'
}

$git = Get-CommandVersion -Name 'git' -Arguments @('--version')
if ($git) {
    Add-Check 'Mock' 'Git' 'PASS' "$($git.Version); $($git.Path)"
}
else {
    Add-Check 'Mock' 'Git' 'BLOCKED' 'Not found on PATH' 'Install Git and reopen the terminal.'
}

$node = Get-CommandVersion -Name 'node' -Arguments @('--version')
if ($node) {
    $nodeArchitecture = (& node -p 'process.arch').Trim()
    Add-Check 'Mock' 'Node.js' 'PASS' "$($node.Version), $nodeArchitecture; $($node.Path)"
}
else {
    Add-Check 'Mock' 'Node.js' 'BLOCKED' 'Not found on PATH' 'Install a Node.js version supported by the Angular version selected in Phase 1.'
}

$npm = Get-CommandVersion -Name 'npm' -Arguments @('--version')
if ($npm) {
    Add-Check 'Mock' 'npm' 'PASS' "$($npm.Version); $($npm.Path)"
}
else {
    Add-Check 'Mock' 'npm' 'BLOCKED' 'Not found on PATH' 'Install npm with Node.js.'
}

$globalAngular = $null
if ($npm) {
    $npmGlobalRoot = (& npm root -g).Trim()
    $angularPackage = Join-Path $npmGlobalRoot '@angular\cli\package.json'
    if (Test-Path -LiteralPath $angularPackage) {
        $globalAngular = (Get-Content -LiteralPath $angularPackage -Raw | ConvertFrom-Json).version
    }
}
if ($globalAngular) {
    Add-Check 'Mock' 'Global Angular CLI' 'INFO' "Version $globalAngular" 'Phase 1 must still pin a project-local CLI version.'
}
else {
    Add-Check 'Mock' 'Global Angular CLI' 'INFO' 'Not installed (not required)' 'Use a pinned project-local Angular CLI in Phase 1.'
}

$rustc = Get-CommandVersion -Name 'rustc' -Arguments @('--version', '--verbose')
$cargo = Get-CommandVersion -Name 'cargo' -Arguments @('--version')
if ($rustc -and $rustc.Version -match 'host:\s+x86_64-pc-windows-msvc') {
    Add-Check 'Mock' 'Rust MSVC toolchain' 'PASS' (($rustc.Version -split "`r?`n" | Select-Object -First 4) -join '; ')
}
elseif ($rustc) {
    Add-Check 'Mock' 'Rust MSVC toolchain' 'BLOCKED' $rustc.Version 'Install/select the x86_64-pc-windows-msvc Rust toolchain.'
}
else {
    Add-Check 'Mock' 'Rust MSVC toolchain' 'BLOCKED' 'rustc not found on PATH' 'Install rustup and the x86_64-pc-windows-msvc toolchain.'
}
if ($cargo) {
    Add-Check 'Mock' 'Cargo' 'PASS' "$($cargo.Version); $($cargo.Path)"
}
else {
    Add-Check 'Mock' 'Cargo' 'BLOCKED' 'Not found on PATH' 'Install Cargo through rustup.'
}

$vswhere = 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe'
$buildToolsPath = $null
if (Test-Path -LiteralPath $vswhere) {
    $buildToolsPath = (& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath).Trim()
}
if ($buildToolsPath) {
    $msbuildPath = Join-Path $buildToolsPath 'MSBuild\Current\Bin\MSBuild.exe'
    $linker = Get-ChildItem -LiteralPath (Join-Path $buildToolsPath 'VC\Tools\MSVC') -Filter link.exe -File -Recurse -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -like '*Hostx64\x64\link.exe' } |
        Sort-Object FullName |
        Select-Object -Last 1
    if ($linker -and (Test-Path -LiteralPath $msbuildPath)) {
        Add-Check 'Mock' 'MSVC and MSBuild' 'PASS' "Linker $($linker.VersionInfo.FileVersion); MSBuild $((Get-Item -LiteralPath $msbuildPath).VersionInfo.FileVersion); $buildToolsPath"
    }
    else {
        Add-Check 'Mock' 'MSVC and MSBuild' 'BLOCKED' "Build Tools found at $buildToolsPath, but linker or MSBuild is missing" 'Add the Desktop development with C++ workload.'
    }
}
else {
    Add-Check 'Mock' 'MSVC and MSBuild' 'BLOCKED' 'Required Visual C++ tools component not found' 'Install Visual Studio Build Tools with Desktop development with C++.'
}

$windowsSdkVersions = @()
$windowsSdkLibRoot = 'C:\Program Files (x86)\Windows Kits\10\Lib'
if (Test-Path -LiteralPath $windowsSdkLibRoot) {
    $windowsSdkVersions = @(Get-ChildItem -LiteralPath $windowsSdkLibRoot -Directory | Select-Object -ExpandProperty Name | Sort-Object)
}
if ($windowsSdkVersions.Count -gt 0) {
    Add-Check 'Mock' 'Windows SDK' 'PASS' ($windowsSdkVersions -join ', ')
}
else {
    Add-Check 'Mock' 'Windows SDK' 'BLOCKED' 'Not found' 'Install a supported Windows SDK through Visual Studio Installer.'
}

$webViewRoot = 'C:\Program Files (x86)\Microsoft\EdgeWebView\Application'
$webViewExecutable = $null
if (Test-Path -LiteralPath $webViewRoot) {
    $webViewExecutable = Get-ChildItem -LiteralPath $webViewRoot -Filter msedgewebview2.exe -File -Recurse -ErrorAction SilentlyContinue |
        Sort-Object FullName |
        Select-Object -Last 1
}
if ($webViewExecutable) {
    Add-Check 'Mock' 'WebView2 Runtime' 'PASS' "Version $($webViewExecutable.VersionInfo.FileVersion); $($webViewExecutable.FullName)"
}
else {
    Add-Check 'Mock' 'WebView2 Runtime' 'BLOCKED' 'Not found' 'Install the Microsoft Edge WebView2 Evergreen Runtime.'
}

$netFramework = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -ErrorAction SilentlyContinue
if ($netFramework -and $netFramework.Release -ge 528040) {
    Add-Check 'LiveBuild' '.NET Framework runtime 4.8+' 'PASS' "Registry version $($netFramework.Version), release $($netFramework.Release)"
}
else {
    Add-Check 'LiveBuild' '.NET Framework runtime 4.8+' 'BLOCKED' 'Release 528040 or later not found' 'Install an approved .NET Framework 4.8 or later runtime.'
}

$net48ReferencePath = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
if (Test-Path -LiteralPath $net48ReferencePath) {
    Add-Check 'LiveBuild' '.NET Framework 4.8 targeting pack' 'PASS' $net48ReferencePath
}
else {
    Add-Check 'LiveBuild' '.NET Framework 4.8 targeting pack' 'BLOCKED' 'Reference assemblies not found' 'Install the .NET Framework 4.8 Developer Pack/Targeting Pack through Visual Studio Installer or Microsoft.'
}

$sapClientApp = Get-InstalledApplication -DisplayName 'SAP Business One Client (64-bit)' -RegistryView '64'
$sapDi64App = Get-InstalledApplication -DisplayName 'SAP Business One DI API (64-bit)' -RegistryView '64'
$sapDi32App = Get-InstalledApplication -DisplayName 'SAP Business One DI API (32-bit)' -RegistryView '32'
$sapSdkApp = Get-InstalledApplication -DisplayName 'SAP Business One Software Development Kit' -RegistryView '32'

$sapClientExecutable = $null
$sapUiApiExecutable = $null
$sapDi64 = $null
$sapDi32 = $null
$sapSdkAssembly = $null
$sapSdkHelp = $null
$sapSdkSample = $null
if ($sapClientApp) {
    $sapClientExecutable = Join-Path $sapClientApp.InstallLocation 'SAP Business One.exe'
    $sapUiApiExecutable = Join-Path $sapClientApp.InstallLocation 'SAPbouiCOM.exe'
}
if ($sapDi64App) {
    $sapDi64 = Join-Path $sapDi64App.InstallLocation 'DI API 100\SAPbobsCOM100.dll'
}
if ($sapDi32App) {
    $sapDi32 = Join-Path $sapDi32App.InstallLocation 'DI API 100\SAPbobsCOM100.dll'
}
if ($sapSdkApp) {
    $sapSdkAssembly = Join-Path $sapSdkApp.InstallLocation 'Lib\SAPBusinessOneSDK.dll'
    $sapSdkHelp = Join-Path $sapSdkApp.InstallLocation 'Help\SDK_EN.chm'
    $sapSdkSample = Join-Path $sapSdkApp.InstallLocation 'Samples\COM UI DI\CSharp\New UI DI Connection\HelloWorld.cs'
}

Add-FileCheck 'LiveBuild' 'SAP Business One client' $sapClientExecutable 'x64' 'Install/repair the authorized x64 SAP Business One client.'
Add-FileCheck 'LiveBuild' 'SAP UI API server' $sapUiApiExecutable 'x64' 'Install/repair the UI API with the SAP client.'
Add-FileCheck 'LiveBuild' 'SAP DI API x64' $sapDi64 'x64' 'Install the DI API matching the authorized x64 client.'
Add-FileCheck 'LiveBuild' 'SAP DI API x86 (inventory only)' $sapDi32 'x86' 'Install only if an approved x86 scenario requires it.'

if ($sapSdkAssembly -and (Test-Path -LiteralPath $sapSdkAssembly)) {
    $assemblyName = [System.Reflection.AssemblyName]::GetAssemblyName($sapSdkAssembly)
    $assembly = [System.Reflection.Assembly]::ReflectionOnlyLoadFrom($sapSdkAssembly)
    $targetFramework = $assembly.GetCustomAttributesData() |
        Where-Object { $_.AttributeType.FullName -eq 'System.Runtime.Versioning.TargetFrameworkAttribute' } |
        Select-Object -First 1
    $targetFrameworkName = 'Not declared'
    if ($targetFramework) {
        $targetFrameworkName = [string] $targetFramework.ConstructorArguments[0].Value
    }
    Add-Check 'LiveBuild' 'SAP managed SDK reference' 'PASS' "Assembly $($assemblyName.Version), $($assemblyName.ProcessorArchitecture), target $targetFrameworkName; $sapSdkAssembly"
}
else {
    Add-Check 'LiveBuild' 'SAP managed SDK reference' 'BLOCKED' 'SAPBusinessOneSDK.dll not found' 'Install/repair the SAP Business One SDK; do not download unofficial DLLs.'
}

if ($sapSdkHelp -and (Test-Path -LiteralPath $sapSdkHelp)) {
    Add-Check 'LiveBuild' 'Installed SAP SDK help' 'PASS' $sapSdkHelp
}
else {
    Add-Check 'LiveBuild' 'Installed SAP SDK help' 'BLOCKED' 'SDK_EN.chm not found' 'Install the SDK documentation matching the local SAP build.'
}

if ($sapSdkSample -and (Test-Path -LiteralPath $sapSdkSample) -and (Select-String -LiteralPath $sapSdkSample -Pattern 'GetDICompany' -Quiet)) {
    Add-Check 'LiveBuild' 'Installed C# UI/DI sample' 'PASS' "GetDICompany sample found; $sapSdkSample"
}
else {
    Add-Check 'LiveBuild' 'Installed C# UI/DI sample' 'BLOCKED' 'Expected C# GetDICompany sample not found' 'Validate the installed SDK content before implementing the live host.'
}

Add-Check 'LiveTest' 'SAP feature pack and patch label' 'BLOCKED' 'Build numbers found locally; human-readable FP/PL label not independently verified' 'Record the exact version/FP/PL from the authorized SAP client or installation records.'
Add-Check 'LiveTest' 'Database platform' 'BLOCKED' 'SQL Server versus SAP HANA not verified' 'Confirm the company database platform with an authorized SAP administrator; do not query it directly.'
Add-Check 'LiveTest' 'Authorized test access' 'BLOCKED' 'Permitted test company, SAP user, role, and license were not evidenced' 'Obtain explicit test authorization and record sanitized evidence.'
Add-Check 'LiveTest' 'Live SAP connectivity' 'BLOCKED' 'Not attempted by this read-only checker' 'Perform only in a later authorized phase after the live build gate passes.'

$allChecks = $checks.ToArray()
$selectedChecks = $allChecks
if ($Mode -ne 'All') {
    $scope = switch ($Mode) {
        'Mock' { 'Mock' }
        'LiveBuild' { 'LiveBuild' }
        'LiveTest' { 'LiveTest' }
    }
    $selectedChecks = @($allChecks | Where-Object { $_.Scope -eq $scope })
}

$summary = [pscustomobject]@{
    MockDevelopment = if (@($allChecks | Where-Object { $_.Scope -eq 'Mock' -and $_.Status -eq 'BLOCKED' }).Count -eq 0) { 'PASS' } else { 'BLOCKED' }
    LiveBuild        = if (@($allChecks | Where-Object { $_.Scope -eq 'LiveBuild' -and $_.Status -eq 'BLOCKED' }).Count -eq 0) { 'PASS' } else { 'BLOCKED' }
    LiveSapTest      = if (@($allChecks | Where-Object { $_.Scope -eq 'LiveTest' -and $_.Status -eq 'BLOCKED' }).Count -eq 0) { 'PASS' } else { 'BLOCKED' }
}

if ($AsJson) {
    [pscustomobject]@{
        Timestamp = (Get-Date).ToString('o')
        Mode      = $Mode
        Checks    = $selectedChecks
        Summary   = $summary
    } | ConvertTo-Json -Depth 5
}
else {
    $selectedChecks | Format-Table Scope, Status, Name, Actual -AutoSize -Wrap
    Write-Output ''
    Write-Output "Mock development: $($summary.MockDevelopment)"
    Write-Output "Live build:       $($summary.LiveBuild)"
    Write-Output "Live SAP test:    $($summary.LiveSapTest)"
}

if (@($selectedChecks | Where-Object { $_.Status -eq 'BLOCKED' }).Count -gt 0) {
    exit 1
}

exit 0

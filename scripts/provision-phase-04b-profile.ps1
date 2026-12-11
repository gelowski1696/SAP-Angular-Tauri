[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)] [string] $PackageZip,
    [Parameter(Mandatory = $true)] [ValidatePattern('^[0-9A-Fa-f]{64}$')] [string] $ExpectedZipSha256,
    [switch] $ApproveLiveScope,
    [switch] $ValidateOnly,
    [switch] $ReplaceExistingProfile,
    [switch] $ApproveExpandedReadScope,
    [switch] $ApproveSingleSalesOrderTest,
    [switch] $ApproveAllSalesOrderReads,
    [switch] $ApproveAllSalesOrderCreates,
    [switch] $ApproveAllSalesOrderModifications,
    [switch] $ApproveRuntimeCompanyScope,
    [string[]] $AllowedCompanyDatabases = @(),
    [string] $ExpectedCompanyDatabase = '',
    [string] $SmokeItemCode = '',
    [switch] $OmitUiIdentifier,
    [switch] $UseEnv,
    [string] $SalesOrderCustomerCode = '',
    [string] $SalesOrderItemCode = '',
    [string] $AddonConfigPath = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
if (-not $AddonConfigPath) { $AddonConfigPath = Join-Path (Split-Path -Parent $PSScriptRoot) 'addon.config.json' }
. (Join-Path $PSScriptRoot 'addon-config.ps1')
$addonConfig = Get-AddonConfig -Path $AddonConfigPath
if (-not $ValidateOnly -and -not $ApproveLiveScope) {
    throw 'Explicit -ApproveLiveScope is required for UI/DI attachment, IPC, a temporary menu, and the selected company and document scope.'
}
$scopeSpecified = $ApproveExpandedReadScope -or $ApproveSingleSalesOrderTest -or
    $ApproveAllSalesOrderReads -or $ApproveAllSalesOrderCreates -or
    $ApproveAllSalesOrderModifications -or
    $ApproveRuntimeCompanyScope -or $OmitUiIdentifier -or
    $AllowedCompanyDatabases.Count -gt 0 -or $ExpectedCompanyDatabase -or $SmokeItemCode -or
    $SalesOrderCustomerCode -or $SalesOrderItemCode
if (-not $ValidateOnly -or $scopeSpecified) {
    if ($ApproveExpandedReadScope -ne ($ApproveSingleSalesOrderTest -or $ApproveAllSalesOrderReads) -or
        ($ApproveSingleSalesOrderTest -and $ApproveAllSalesOrderReads)) {
        throw 'Choose either the single-order test or all-order reads with expanded item reads.'
    }
    if ($ApproveRuntimeCompanyScope -ne $OmitUiIdentifier) {
        throw 'Runtime company selection and identifier omission must be explicitly approved together.'
    }
    if ($ApproveAllSalesOrderCreates -and (-not $ApproveRuntimeCompanyScope -or
        -not $ApproveAllSalesOrderReads -or $ApproveSingleSalesOrderTest)) {
        throw 'All-customer sales-order creation requires the runtime-company read scope.'
    }
    if ($ApproveAllSalesOrderModifications -and -not $ApproveAllSalesOrderCreates) {
        throw 'Sales-order update and cancellation require the runtime-company create scope.'
    }
    if ($ApproveRuntimeCompanyScope -and (-not $ApproveAllSalesOrderReads -or
        $ApproveSingleSalesOrderTest)) {
        throw 'Runtime company selection requires the all-order read profile.'
    }
    if (-not $ApproveRuntimeCompanyScope -and $AllowedCompanyDatabases.Count -gt 0) {
        throw 'AllowedCompanyDatabases requires -ApproveRuntimeCompanyScope.'
    }
    if ($ApproveRuntimeCompanyScope) {
        if ($AllowedCompanyDatabases.Count -lt 1 -or $AllowedCompanyDatabases.Count -gt 16 -or
            @($AllowedCompanyDatabases | Where-Object { $_ -cnotmatch '^[A-Za-z0-9_]{1,128}$' }).Count -gt 0 -or
            @($AllowedCompanyDatabases | Select-Object -Unique).Count -ne $AllowedCompanyDatabases.Count) {
            throw 'Specify one to sixteen unique allowed company databases.'
        }
        if ($ExpectedCompanyDatabase -or $SmokeItemCode) {
            throw 'Runtime company selection takes its company from the allowlist and does not use a smoke item.'
        }
        $profileCompany = $AllowedCompanyDatabases[0]
        $profileItem = 'RUNTIME_SCOPE'
    }
    else {
        if ($ExpectedCompanyDatabase -cnotmatch '^[A-Za-z0-9_]{1,128}$' -or
            [string]::IsNullOrWhiteSpace($SmokeItemCode) -or $SmokeItemCode.Length -gt 50 -or
            $SmokeItemCode -cne $SmokeItemCode.Trim() -or $SmokeItemCode -match '[\x00-\x1F]') {
            throw 'Fixed-company profiles require -ExpectedCompanyDatabase and -SmokeItemCode.'
        }
        $profileCompany = $ExpectedCompanyDatabase
        $profileItem = $SmokeItemCode
    }
    if ($ApproveSingleSalesOrderTest -and (
        $SalesOrderCustomerCode -cnotmatch '^[A-Za-z0-9_-]{1,15}$' -or
        [string]::IsNullOrWhiteSpace($SalesOrderItemCode) -or
        $SalesOrderItemCode.Length -gt 50 -or
        $SalesOrderItemCode -cne $SalesOrderItemCode.Trim() -or
        $SalesOrderItemCode -match '[\x00-\x1F]')) {
        throw 'Provide a valid customer code and sales item code for the authorized order test.'
    }
}

$zipPath = [IO.Path]::GetFullPath($PackageZip)
if (-not (Test-Path -LiteralPath $zipPath -PathType Leaf) -or
    ((Get-Item -LiteralPath $zipPath).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'The package ZIP is missing or is a reparse point.'
}
if ((Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash -cne $ExpectedZipSha256.ToUpperInvariant()) {
    throw 'The package ZIP SHA-256 does not match the expected value.'
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Security
$archive = [IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $expectedPayload = @(
        'X64Client/SapHost.App.exe',
        'X64Client/SapHost.App.exe.config',
        'X64Client/SapHost.Core.dll',
        'X64Client/SapHost.Ipc.dll',
        'X64Client/SapHost.Sdk.dll',
        'X64Client/Assets/companion-menu.bmp',
        'X64Client/companion/sap-b1-companion.exe'
    )
    $entries = @($archive.Entries | Where-Object { $_.Name -ne '' })
    $automaticPackage = @($entries | Where-Object {
        $_.FullName -ceq 'X64Client/SapHost.AssignedPackage.policy'
    }).Count -eq 1
    if ($automaticPackage) { $expectedPayload += 'X64Client/SapHost.AssignedPackage.policy' }
    $ardEntries = @($entries | Where-Object { $_.FullName -match '^[^/]+\.ard$' })
    if ($ardEntries.Count -ne 1 -or
        $entries.Count -ne $expectedPayload.Count + 1 -or
        @($entries | Where-Object {
            $expectedPayload -cnotcontains $_.FullName -and $ardEntries[0].FullName -cne $_.FullName
        }).Count -ne 0) {
        throw 'The ZIP does not have the expected ARD and payload allowlist.'
    }
    $reader = [IO.StreamReader]::new($ardEntries[0].Open())
    try { $ard = [xml]$reader.ReadToEnd() }
    finally { $reader.Dispose() }
    $root = $ard.AddOnRegData
    if ($root.ExtName -cne $addonConfig.name -or
        $root.ExtVersion -cne $addonConfig.version -or
        $root.Partner -cne $addonConfig.provider -or
        $root.Partnernmsp -cne $addonConfig.namespace -or
        $root.Contdata -cne $addonConfig.contact -or
        $root.Type -cne 'LightAddOn' -or
        $root.DBType -cne 'MSSQL' -or
        $root.ClientType -cne 'A' -or
        $root.Addons.Addon.x64.AddonExe -cne 'SapHost.App.exe' -or
        $root.Addons.Addon.x64.ExeDir -cne 'X64Client') {
        throw 'The ZIP ARD metadata does not match the approved import candidate.'
    }
    if ($automaticPackage -and
        (@($root.Configuration.Assignment.Properties.Property | Where-Object {
            $_.Name -ceq 'B1AT_SCOPE' -and $_.Value -ceq 'SALES_ORDER_WRITE'
        }).Count -ne 1)) {
        throw 'The ZIP lacks its SAP assignment scope property.'
    }
    if ($root.SelectNodes('Validity/SBOCompatibility/Version').Count -ne 0) {
        throw 'The ZIP ARD declares an unverified SAP compatibility range.'
    }
    foreach ($operation in @('Installation', 'Uninstallation')) {
        $files = @($root.Addons.Addon.x64.$operation.Files.File)
        $listed = @($files | ForEach-Object { $_.FileName.Replace('\', '/') })
        if ($listed.Count -ne $expectedPayload.Count -or
            @($listed | Where-Object { $expectedPayload -cnotcontains $_ }).Count -ne 0 -or
            @($files | Where-Object { $_.SelectNodes('Actions/*').Count -ne 0 }).Count -ne 0) {
            throw "The ZIP ARD $operation list or actions do not match the payload."
        }
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $hashes = @{}
        foreach ($name in @('X64Client/SapHost.App.exe',
                           'X64Client/companion/sap-b1-companion.exe')) {
            $entry = @($entries | Where-Object { $_.FullName -ceq $name })
            if ($entry.Count -ne 1) { throw "Required package file missing: $name" }
            $stream = $entry[0].Open()
            try { $hashes[$name] = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
            finally { $stream.Dispose() }
        }
    }
    finally { $sha.Dispose() }
}
finally { $archive.Dispose() }

if ($ValidateOnly) {
    Write-Output 'Packaged profile preflight: PASS; ZIP and approved ARD metadata verified.'
    Write-Output 'Profile provisioning and SAP attachment: NOT RUN'
    exit 0
}
if ($automaticPackage) {
    throw 'This package uses SAP company assignment and does not need per-user profile provisioning.'
}

$user = [Security.Principal.WindowsIdentity]::GetCurrent().User
if ($null -eq $user) { throw 'The current Windows user SID is unavailable.' }
$profileRoot = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) 'SapB1AngularTauri'
$profileDirectory = Join-Path $profileRoot 'phase-04b'
$profilePath = Join-Path $profileDirectory 'profile.dpapi'
if (Test-Path -LiteralPath $profilePath) {
    if (-not $ReplaceExistingProfile) {
        throw 'A packaged profile already exists. Use -ReplaceExistingProfile only after the registered host has stopped.'
    }
    $runningHost = @(Get-CimInstance Win32_Process -Filter "Name = 'SapHost.App.exe'" -ErrorAction Stop)
    if ($runningHost.Count -gt 0) { throw 'A SAP host is still running; stop it through SAP before profile replacement.' }
    $oldSecurity = [IO.File]::GetAccessControl($profilePath)
    $oldRules = @($oldSecurity.GetAccessRules($true, $false, [Security.Principal.SecurityIdentifier]))
    if (((Get-Item -LiteralPath $profilePath).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        -not $oldSecurity.AreAccessRulesProtected -or
        -not $oldSecurity.GetOwner([Security.Principal.SecurityIdentifier]).Equals($user) -or
        $oldRules.Count -ne 1 -or
        -not $oldRules[0].IdentityReference.Equals($user) -or
        $oldRules[0].AccessControlType -ne [Security.AccessControl.AccessControlType]::Allow) {
        throw 'The existing profile is not a trusted current-user-only file.'
    }
}

$directorySecurity = [Security.AccessControl.DirectorySecurity]::new()
$directorySecurity.SetAccessRuleProtection($true, $false)
$directorySecurity.SetOwner($user)
$directorySecurity.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
    $user, [Security.AccessControl.FileSystemRights]::FullControl,
    [Security.AccessControl.AccessControlType]::Allow))
[IO.Directory]::CreateDirectory($profileRoot) | Out-Null
if (-not (Test-Path -LiteralPath $profileDirectory)) {
    [IO.Directory]::CreateDirectory($profileDirectory, $directorySecurity) | Out-Null
}
if (((Get-Item -LiteralPath $profileDirectory).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'The profile directory is a reparse point.'
}
$actualSecurity = [IO.Directory]::GetAccessControl($profileDirectory)
$rules = @($actualSecurity.GetAccessRules($true, $false, [Security.Principal.SecurityIdentifier]))
if (-not $actualSecurity.AreAccessRulesProtected -or
    -not $actualSecurity.GetOwner([Security.Principal.SecurityIdentifier]).Equals($user) -or
    $rules.Count -ne 1 -or
    -not $rules[0].IdentityReference.Equals($user) -or
    $rules[0].AccessControlType -ne [Security.AccessControl.AccessControlType]::Allow) {
    throw 'The profile directory access control is not current-user only.'
}

$secureIdentifier = $null
$pointer = [IntPtr]::Zero
$identifier = $null
$clearBytes = $null
try {
    if ($OmitUiIdentifier) {
        $identifier = ''
    }
    else {
        if ($UseEnv) {
            . (Join-Path $PSScriptRoot 'local-env.ps1')
            $envValues = Get-LocalEnv -Path (Join-Path (Split-Path -Parent $PSScriptRoot) '.env')
            try { $identifier = $envValues['SAP_B1_ADDON_IDENTIFIER'] }
            finally { $envValues.Clear() }
        }
        else {
            $secureIdentifier = Read-Host 'Paste the SAP Implementation Add-On Identifier (masked)' -AsSecureString
            $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secureIdentifier)
            $identifier = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
        }
        if ([string]::IsNullOrWhiteSpace($identifier) -or $identifier.Length -gt 1024 -or
            $identifier.IndexOfAny([char[]](0..31)) -ge 0) {
            throw 'The identifier is empty, too long, or contains a control character.'
        }
    }
    if (Get-Command Set-Clipboard -ErrorAction SilentlyContinue) { Set-Clipboard -Value $null }
    $lines = @(
        'Mode=PHASE4B_PACKAGED_LIVE',
        "ExpectedCompany=$profileCompany",
        "ExpectedItemCode=$profileItem",
        "ExpectedBuild=$($addonConfig.sapBuild)",
        'LiveAttachmentApproved=true',
        'SapUserPermissionsConfirmed=true',
        'SapLicensingConfirmed=true',
        'StartupProcedureConfirmed=true',
        'ItemReadApproved=true',
        'TemporaryMenuApproved=true',
        'CompanionLaunchApproved=true',
        'LocalAuthenticatedIpcApproved=true',
        'ReadOnlyItemApproved=true',
        'TemporaryMenuRemovalApproved=true',
        "HostSha256=$($hashes['X64Client/SapHost.App.exe'])",
        "CompanionSha256=$($hashes['X64Client/companion/sap-b1-companion.exe'])",
        "AddonIdentifier=$identifier"
    )
    if ($ApproveSingleSalesOrderTest) {
        $lines += @(
            'ItemReadScope=ALL',
            'SalesOrderReadApproved=true',
            'SalesOrderWriteApproved=true',
            "SalesOrderCustomerCode=$SalesOrderCustomerCode",
            "SalesOrderItemCode=$SalesOrderItemCode",
            'ItemMasterWritesApproved=false'
        )
    }
    elseif ($ApproveAllSalesOrderReads) {
        $lines += @(
            'ItemReadScope=ALL',
            'SalesOrderReadApproved=true',
            'SalesOrderReadScope=ALL',
            $(if ($ApproveAllSalesOrderCreates) { 'SalesOrderWriteApproved=true' }
              else { 'SalesOrderWriteApproved=false' }),
            'ItemMasterWritesApproved=false'
        )
        if ($ApproveRuntimeCompanyScope) {
            $lines += @(
                'CompanySelection=RUNTIME_ALLOWLIST',
                ('AllowedCompanies=' + ($AllowedCompanyDatabases -join ',')),
                'UiIdentifierMode=OMIT'
            )
        }
        if ($ApproveAllSalesOrderCreates) {
            $lines += @(
                'SalesOrderCreateScope=ALL',
                $(if ($ApproveAllSalesOrderModifications) { 'SalesOrderUpdateApproved=true' }
                  else { 'SalesOrderUpdateApproved=false' }),
                $(if ($ApproveAllSalesOrderModifications) { 'SalesOrderCancelApproved=true' }
                  else { 'SalesOrderCancelApproved=false' })
            )
        }
    }
    $clearBytes = [Text.UTF8Encoding]::new($false).GetBytes(($lines -join "`n"))
    $protectedBytes = [Security.Cryptography.ProtectedData]::Protect(
        $clearBytes, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
    $fileSecurity = [Security.AccessControl.FileSecurity]::new()
    $fileSecurity.SetAccessRuleProtection($true, $false)
    $fileSecurity.SetOwner($user)
    $fileSecurity.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
        $user, [Security.AccessControl.FileSystemRights]::FullControl,
        [Security.AccessControl.AccessControlType]::Allow))
    $temporaryProfile = Join-Path $profileDirectory ('profile-' + [Guid]::NewGuid().ToString('N') + '.tmp')
    $stream = [IO.FileStream]::new($temporaryProfile, [IO.FileMode]::CreateNew,
        [Security.AccessControl.FileSystemRights]::Write, [IO.FileShare]::None,
        4096, [IO.FileOptions]::None, $fileSecurity)
    try { $stream.Write($protectedBytes, 0, $protectedBytes.Length); $stream.Flush() }
    finally { $stream.Dispose() }
    if (Test-Path -LiteralPath $profilePath) {
        $backup = Join-Path $profileDirectory ('profile-backup-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '.dpapi')
        [IO.File]::Replace($temporaryProfile, $profilePath, $backup)
        Write-Output "Previous protected profile backup: $backup"
    }
    else {
        [IO.File]::Move($temporaryProfile, $profilePath)
    }
    $scope = if ($ApproveAllSalesOrderModifications) {
        'runtime company allowlist; all item and sales-order reads; eligible sales-order create; open sales-order due-date update and cancellation; item writes disabled; UI identifier omitted'
    } elseif ($ApproveAllSalesOrderCreates) {
        'runtime company allowlist; all item and sales-order reads; any eligible sales-order create; updates and cancellations disabled; item writes disabled; UI identifier omitted'
    } elseif ($ApproveRuntimeCompanyScope) {
        'runtime company allowlist; all item and sales-order reads; no writes; UI identifier omitted'
    } elseif ($ApproveAllSalesOrderReads) {
        'all item codes and sales orders (read-only); item and order writes disabled'
    } elseif ($ApproveSingleSalesOrderTest) {
        'all item codes; one sales order with configured customer/item'
    } else { "item $profileItem; read-only" }
    $companyScope = if ($ApproveRuntimeCompanyScope) {
        $AllowedCompanyDatabases -join ','
    } else { $profileCompany }
    Write-Output "Packaged live profile provisioning: PASS; current Windows user only; companies=$companyScope; scope=$scope."
    Write-Output 'SAP attachment and Extension Manager import: NOT RUN'
}
finally {
    if ($pointer -ne [IntPtr]::Zero) { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
    if ($null -ne $clearBytes) { [Array]::Clear($clearBytes, 0, $clearBytes.Length) }
    $identifier = $null
    if ($null -ne $secureIdentifier) { $secureIdentifier.Dispose() }
    if (Get-Command Set-Clipboard -ErrorAction SilentlyContinue) { Set-Clipboard -Value $null }
}

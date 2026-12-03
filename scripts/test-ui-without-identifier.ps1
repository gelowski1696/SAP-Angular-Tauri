[CmdletBinding()]
param(
    [string] $AddonConfigPath = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$repositoryRoot = Split-Path -Parent $PSScriptRoot
if (-not $AddonConfigPath) { $AddonConfigPath = Join-Path $repositoryRoot 'addon.config.json' }
. (Join-Path $PSScriptRoot 'addon-config.ps1')
. (Join-Path $PSScriptRoot 'local-env.ps1')
$config = Get-AddonConfig -Path $AddonConfigPath

$currentSession = (Get-Process -Id $PID).SessionId
$sapClients = @(Get-Process -Name 'SAP Business One' -ErrorAction SilentlyContinue |
    Where-Object { $_.SessionId -eq $currentSession -and $_.MainWindowHandle -ne 0 })
if ($sapClients.Count -ne 1) {
    throw 'Expected exactly one interactive SAP Business One client in this Windows logon session.'
}

$envValues = Get-LocalEnv -Path (Join-Path $repositoryRoot '.env')
$connection = $null
$guiApi = $null
$application = $null
$company = $null
try {
    $connection = $envValues['SAP_B1_SDK_DEV_CONNECTION']
    $envValues.Clear()
    if ([string]::IsNullOrWhiteSpace($connection) -or $connection.Length -gt 4096 -or
        $connection.IndexOfAny([char[]](0..31)) -ge 0) {
        throw 'The SDK development connection value is missing or malformed.'
    }

    $guiApi = New-Object -ComObject 'SAPbouiCOM.SboGuiApi'
    # Deliberately do not assign SboGuiApi.AddonIdentifier.
    $guiApi.Connect($connection)
    $application = $guiApi.GetApplication(-1)
    $company = $application.Company
    $database = [string] $company.DatabaseName
    if ($database -cne $config.companyDatabase) {
        throw 'UI API attached to a company outside the configured test scope.'
    }
    Write-Output "UI API without AddonIdentifier: PASS; company=$database."
    Write-Output 'DI API attachment, menu registration, and business-data operations: NOT RUN'
}
catch [Runtime.InteropServices.COMException] {
    $code = '0x{0:X8}' -f ($_.Exception.HResult -band 0xFFFFFFFF)
    Write-Error "UI API without AddonIdentifier: FAIL; COM HRESULT=$code."
    exit 1
}
finally {
    foreach ($comObject in @($company, $application, $guiApi)) {
        if ($null -ne $comObject -and [Runtime.InteropServices.Marshal]::IsComObject($comObject)) {
            [void] [Runtime.InteropServices.Marshal]::FinalReleaseComObject($comObject)
        }
    }
    $connection = $null
    if ($null -ne $envValues) { $envValues.Clear() }
}

Set-StrictMode -Version 2.0

function Get-AddonConfig {
    param([Parameter(Mandatory = $true)] [string] $Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Add-on configuration is missing: $Path. Copy addon.config.example.json to addon.config.json and edit it."
    }
    $raw = Get-Content -LiteralPath $Path -Raw -Encoding UTF8
    $config = $raw | ConvertFrom-Json
    $keys = @($config.PSObject.Properties.Name)
    $expected = @('name', 'version', 'provider', 'namespace', 'contact',
        'companyDatabase', 'smokeItemCode', 'sapBuild')
    if ($keys.Count -ne $expected.Count -or @($keys | Where-Object { $expected -cnotcontains $_ }).Count -ne 0) {
        throw 'Add-on configuration must contain only name, version, provider, namespace, contact, companyDatabase, smokeItemCode, and sapBuild.'
    }
    foreach ($key in $expected) {
        $value = $config.$key
        if ($value -isnot [string] -or [string]::IsNullOrWhiteSpace($value) -or $value -cne $value.Trim() -or $value.Length -gt 120 -or $value -match '[\x00-\x1F]') {
            throw "Add-on configuration has an invalid $key."
        }
    }
    if ($config.name -notmatch '^[\p{L}\p{N}][\p{L}\p{N} ._()-]*$' -or $config.name -match '[. ]$') {
        throw 'The add-on name contains characters unsafe for a Windows ZIP file name.'
    }
    if ($config.version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$') {
        throw 'The add-on version must use four numeric components, such as 1.2.0.0.'
    }
    foreach ($part in $config.version.Split('.')) {
        [uint64] $number = 0
        if (-not [uint64]::TryParse($part, [ref] $number) -or $number -gt 65535) {
            throw 'Each add-on version component must be at most 65535.'
        }
    }
    if ($config.namespace -notmatch '^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+$') {
        throw 'The provider namespace must have dot-separated identifiers, such as ExampleCompany.SapB1Companion.'
    }
    if ($config.contact -notmatch '^(https?://)?[A-Za-z0-9.-]+(\:[0-9]+)?(/[A-Za-z0-9._~:/?#[\]@!$&()*+,;=%-]*)?$' -or
        $config.contact -notmatch '\.') {
        throw 'The contact must be a domain or an HTTP or HTTPS URL.'
    }
    if ($config.provider -match '^Example Company$' -or $config.contact -match '^https?://example\.com/' -or
        $config.contact -match '\.example(?=/|$)') {
        throw 'Set your real provider and contact before building an import package.'
    }
    if ($config.companyDatabase -notmatch '^[A-Za-z0-9_]{1,128}$' -or
        $config.smokeItemCode.Length -gt 50 -or
        $config.smokeItemCode -match '[\x00-\x1F]' -or
        $config.sapBuild -notmatch '^\d{1,3}\.\d{1,3}\.\d{1,5}$' -or
        $config.companyDatabase -eq 'YOUR_TEST_COMPANY' -or
        $config.smokeItemCode -eq 'YOUR_TEST_ITEM' -or
        $config.sapBuild -eq '10.00.000') {
        throw 'Set the tested company database, smoke item code, and SAP build in the local add-on configuration.'
    }
    return $config
}

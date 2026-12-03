function Assert-PrivateEnvFile {
    param([Parameter(Mandatory = $true)] [string] $Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw 'Local .env file is missing.' }
    if ((Get-Item -LiteralPath $Path).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Local .env file must not be a reparse point.'
    }
    $user = [Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl = [IO.File]::GetAccessControl($Path)
    $rules = @($acl.GetAccessRules($true, $false, [Security.Principal.SecurityIdentifier]))
    if ($null -eq $user -or -not $acl.AreAccessRulesProtected -or
        -not $acl.GetOwner([Security.Principal.SecurityIdentifier]).Equals($user) -or
        $rules.Count -ne 1 -or
        -not $rules[0].IdentityReference.Equals($user) -or
        $rules[0].AccessControlType -ne [Security.AccessControl.AccessControlType]::Allow -or
        ($rules[0].FileSystemRights -band [Security.AccessControl.FileSystemRights]::FullControl) -ne
            [Security.AccessControl.FileSystemRights]::FullControl) {
        throw 'Local .env must be owned and readable only by the current Windows user.'
    }
}

function Get-LocalEnv {
    param([Parameter(Mandatory = $true)] [string] $Path)
    Assert-PrivateEnvFile -Path $Path
    $values = @{}
    foreach ($line in [IO.File]::ReadAllLines($Path, [Text.UTF8Encoding]::new($false, $true))) {
        if ($line.Length -eq 0 -or $line.StartsWith('#')) { continue }
        $separator = $line.IndexOf('=')
        if ($separator -le 0) { throw 'Local .env contains an invalid line.' }
        $key = $line.Substring(0, $separator)
        if ($key -cnotin @('SAP_B1_ADDON_IDENTIFIER', 'SAP_B1_SDK_DEV_CONNECTION') -or
            $values.ContainsKey($key)) { throw 'Local .env contains an unknown or duplicate key.' }
        $values[$key] = $line.Substring($separator + 1)
    }
    if ($values.Count -ne 2) { throw 'Local .env is missing a required key.' }
    return $values
}

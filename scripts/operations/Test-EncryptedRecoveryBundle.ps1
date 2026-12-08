[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$workspace = Join-Path ([IO.Path]::GetTempPath()) `
    "andreja-recovery-test-$([guid]::NewGuid().ToString('N'))"
try {
    [IO.Directory]::CreateDirectory($workspace) | Out-Null
    $dump = Join-Path $workspace 'source.dump'
    $keys = Join-Path $workspace 'keys'
    $passphrase = Join-Path $workspace 'passphrase.txt'
    $bundleOutput = Join-Path $workspace 'bundles'
    $restoreOutput = Join-Path $workspace 'restored'
    [IO.File]::WriteAllBytes($dump, [Text.Encoding]::UTF8.GetBytes(
        'synthetic-postgres-logical-dump'))
    [IO.Directory]::CreateDirectory($keys) | Out-Null
    Set-Content -LiteralPath (Join-Path $keys 'key-1.xml') `
        -Value '<key id="synthetic" />' -Encoding utf8NoBOM
    Set-Content -LiteralPath $passphrase `
        -Value 'synthetic-operator-recovery-passphrase-32' -Encoding utf8NoBOM
    $hash = (Get-FileHash -LiteralPath $dump -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $([IO.Path]::GetFileName($dump))" |
        Set-Content -LiteralPath "$dump.sha256" -Encoding ascii

    $bundle = & (Join-Path $PSScriptRoot 'New-EncryptedRecoveryBundle.ps1') `
        -DumpPath $dump `
        -DataProtectionKeysPath $keys `
        -PassphraseFile $passphrase `
        -OutputDirectory $bundleOutput
    if (-not (Test-Path -LiteralPath $bundle -PathType Leaf)) {
        throw 'The encrypted recovery bundle was not created.'
    }

    $restored = & (Join-Path $PSScriptRoot 'Restore-EncryptedRecoveryBundle.ps1') `
        -BundlePath $bundle `
        -PassphraseFile $passphrase `
        -OutputDirectory $restoreOutput
    $restoredDump = Join-Path $restored 'postgres.dump'
    $restoredKey = Join-Path $restored 'data-protection-keys\key-1.xml'
    $sourceDumpHash = (Get-FileHash -LiteralPath $dump -Algorithm SHA256).Hash
    $restoredDumpHash = (Get-FileHash -LiteralPath $restoredDump -Algorithm SHA256).Hash
    $sourceKey = Get-Content -LiteralPath (Join-Path $keys 'key-1.xml') -Raw
    $restoredKeyContent = Get-Content -LiteralPath $restoredKey -Raw
    if ($sourceDumpHash -ne $restoredDumpHash -or
        $sourceKey -ne $restoredKeyContent) {
        throw 'The restored dump or key ring differs from the source.'
    }

    $bundleBytes = [IO.File]::ReadAllBytes($bundle)
    $bundleBytes[$bundleBytes.Length - 1] =
        $bundleBytes[$bundleBytes.Length - 1] -bxor 1
    $tampered = "$bundle.tampered"
    [IO.File]::WriteAllBytes($tampered, $bundleBytes)
    Copy-Item -LiteralPath "$bundle.sha256" -Destination "$tampered.sha256" -Force
    $validBytes = (Get-FileHash `
        -LiteralPath $tampered `
        -Algorithm SHA256).Hash.ToLowerInvariant()
    "$validBytes  $([IO.Path]::GetFileName($tampered))" |
        Set-Content -LiteralPath "$tampered.sha256" -Encoding ascii
    try {
        & (Join-Path $PSScriptRoot 'Restore-EncryptedRecoveryBundle.ps1') `
            -BundlePath $tampered `
            -PassphraseFile $passphrase `
            -OutputDirectory (Join-Path $workspace 'tampered-output')
        throw 'The tampered encrypted bundle was accepted.'
    }
    catch {
        $acceptedTamperedBundle = (
            $_.Exception.Message -eq 'The tampered encrypted bundle was accepted.')
        $wrongTamperFailure = (
            $_.Exception.Message -notlike '*authentication or passphrase failed*')
        if ($acceptedTamperedBundle -or $wrongTamperFailure) {
            throw
        }
    }

    Write-Host 'Encrypted recovery bundle round-trip and tamper rejection passed.'
}
finally {
    Remove-Item -LiteralPath $workspace -Recurse -Force -ErrorAction SilentlyContinue
}

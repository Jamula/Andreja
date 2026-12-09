[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

function Assert-OwnerOnly {
    param([Parameter(Mandatory)][string] $Path)

    if ([OperatingSystem]::IsWindows()) {
        $identity = [Security.Principal.WindowsIdentity]::GetCurrent().Name
        $unexpected = @((Get-Acl -LiteralPath $Path).Access |
            Where-Object IdentityReference -ne $identity)
        if ($unexpected.Count -ne 0) {
            throw "Restored path is accessible through an unexpected Windows ACL: '$Path'."
        }
        return
    }

    $mode = [IO.File]::GetUnixFileMode($Path)
    if (([int] $mode -band 63) -ne 0) {
        throw "Restored path has group or other permissions: '$Path'."
    }
}

foreach ($scriptName in @(
        'New-EncryptedRecoveryBundle.ps1',
        'Restore-EncryptedRecoveryBundle.ps1')) {
    $tokens = $null
    $errors = $null
    $scriptPath = Join-Path $PSScriptRoot $scriptName
    [System.Management.Automation.Language.Parser]::ParseFile(
        $scriptPath,
        [ref] $tokens,
        [ref] $errors) | Out-Null
    if ($errors.Count -ne 0) {
        throw ($errors | ForEach-Object Message) -join [Environment]::NewLine
    }

    $scriptText = Get-Content -LiteralPath $scriptPath -Raw
    foreach ($forbidden in @(
            'ReadAllBytes',
            'docker compose',
            'pg_restore',
            'psql ')) {
        if ($scriptText.Contains($forbidden, [StringComparison]::Ordinal)) {
            throw "$scriptName must not contain '$forbidden'."
        }
    }
}

$newText = Get-Content -LiteralPath (
    Join-Path $PSScriptRoot 'New-EncryptedRecoveryBundle.ps1') -Raw
$restoreText = Get-Content -LiteralPath (
    Join-Path $PSScriptRoot 'Restore-EncryptedRecoveryBundle.ps1') -Raw
if ($newText.IndexOf(
        'Set-OwnerOnlyDirectory -Path $workRoot',
        [StringComparison]::Ordinal) -gt $newText.IndexOf(
        'Copy-Item -LiteralPath $resolvedDump',
        [StringComparison]::Ordinal)) {
    throw 'Recovery creation must restrict its working directory before plaintext copies.'
}
if ($restoreText.IndexOf(
        'Set-OwnerOnlyDirectory -Path $workRoot',
        [StringComparison]::Ordinal) -gt $restoreText.IndexOf(
        'Write-OwnerOnlyFile -Path $archivePath',
        [StringComparison]::Ordinal)) {
    throw 'Recovery restore must restrict its working directory before decryption.'
}

$workspace = Join-Path $PSScriptRoot `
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

    $missingChecksumDump = Join-Path $workspace 'missing-checksum.dump'
    Copy-Item -LiteralPath $dump -Destination $missingChecksumDump
    try {
        & (Join-Path $PSScriptRoot 'New-EncryptedRecoveryBundle.ps1') `
            -DumpPath $missingChecksumDump `
            -DataProtectionKeysPath $keys `
            -PassphraseFile $passphrase `
            -OutputDirectory (Join-Path $workspace 'missing-checksum-bundles')
        throw 'A dump without a checksum sidecar was accepted.'
    }
    catch {
        if ($_.Exception.Message -eq
            'A dump without a checksum sidecar was accepted.') {
            throw
        }
        if ($_.Exception.Message -ne 'Missing PostgreSQL dump checksum sidecar.') {
            throw
        }
    }

    $bundle = & (Join-Path $PSScriptRoot 'New-EncryptedRecoveryBundle.ps1') `
        -DumpPath $dump `
        -DataProtectionKeysPath $keys `
        -PassphraseFile $passphrase `
        -OutputDirectory $bundleOutput
    if (-not (Test-Path -LiteralPath $bundle -PathType Leaf)) {
        throw 'The encrypted recovery bundle was not created.'
    }

    $newScript = Join-Path $PSScriptRoot 'New-EncryptedRecoveryBundle.ps1'
    $concurrentBundles = @(1..2 | ForEach-Object -Parallel {
            & $using:newScript `
                -DumpPath $using:dump `
                -DataProtectionKeysPath $using:keys `
                -PassphraseFile $using:passphrase `
                -OutputDirectory $using:bundleOutput
        } -ThrottleLimit 2)
    $uniqueConcurrentBundles = @($concurrentBundles |
        Select-Object -Unique)
    if ($concurrentBundles.Count -ne 2 -or
        $uniqueConcurrentBundles.Count -ne 2) {
        throw 'Concurrent recovery bundle invocations did not use unique paths.'
    }
    foreach ($concurrentBundle in $concurrentBundles) {
        if (-not (Test-Path -LiteralPath $concurrentBundle -PathType Leaf) -or
            -not (Test-Path -LiteralPath "$concurrentBundle.sha256" -PathType Leaf) -or
            [IO.Path]::GetFileName($concurrentBundle) -cnotmatch
                '^andreja-recovery-\d{8}T\d{6}Z-[0-9a-f]{32}\.arb$') {
            throw 'A concurrent recovery bundle or checksum used an invalid path.'
        }
    }
    if (@(Get-ChildItem -LiteralPath $bundleOutput -Filter '*.tmp').Count -ne 0) {
        throw 'Concurrent recovery bundle invocations left a shared temporary file.'
    }

    $bundleMagic = [Text.Encoding]::ASCII.GetBytes('ANDREJA-RECOVERY-2')
    $bundleStream = [IO.File]::OpenRead($bundle)
    try {
        $actualMagic = [byte[]]::new($bundleMagic.Length)
        $bundleStream.ReadExactly($actualMagic, 0, $actualMagic.Length)
    }
    finally {
        $bundleStream.Dispose()
    }
    if ([Convert]::ToBase64String($actualMagic) -cne
        [Convert]::ToBase64String($bundleMagic)) {
        throw 'New recovery bundles must use the bounded streaming format.'
    }

    $restored = & (Join-Path $PSScriptRoot 'Restore-EncryptedRecoveryBundle.ps1') `
        -BundlePath $bundle `
        -PassphraseFile $passphrase `
        -OutputDirectory $restoreOutput
    $restoredDump = Join-Path $restored 'postgres.dump'
    $restoredDumpChecksum = Join-Path $restored 'postgres.dump.sha256'
    $restoredKey = Join-Path $restored 'data-protection-keys\key-1.xml'
    $sourceDumpHash = (Get-FileHash -LiteralPath $dump -Algorithm SHA256).Hash
    $restoredDumpHash = (Get-FileHash -LiteralPath $restoredDump -Algorithm SHA256).Hash
    $sourceKey = Get-Content -LiteralPath (Join-Path $keys 'key-1.xml') -Raw
    $restoredKeyContent = Get-Content -LiteralPath $restoredKey -Raw
    if ($sourceDumpHash -ne $restoredDumpHash -or
        $sourceKey -ne $restoredKeyContent) {
        throw 'The restored dump or key ring differs from the source.'
    }
    if (-not (Test-Path -LiteralPath $restoredDumpChecksum -PathType Leaf)) {
        throw 'The restored PostgreSQL checksum sidecar is missing.'
    }
    $restoredExpectedHash = (
        (Get-Content -LiteralPath $restoredDumpChecksum -Raw) -split '\s+')[0]
    if ($restoredExpectedHash -ne $restoredDumpHash.ToLowerInvariant()) {
        throw 'The restored PostgreSQL checksum sidecar is incorrect.'
    }
    Get-ChildItem -LiteralPath $restored -Force -Recurse |
        ForEach-Object { Assert-OwnerOnly -Path $_.FullName }
    Assert-OwnerOnly -Path $restored

    $bundleWithoutChecksum = Join-Path $workspace 'bundle-without-checksum.arb'
    Copy-Item -LiteralPath $bundle -Destination $bundleWithoutChecksum
    try {
        & (Join-Path $PSScriptRoot 'Restore-EncryptedRecoveryBundle.ps1') `
            -BundlePath $bundleWithoutChecksum `
            -PassphraseFile $passphrase `
            -OutputDirectory (Join-Path $workspace 'checksum-omission-output')
        throw 'A recovery bundle without a checksum sidecar was accepted.'
    }
    catch {
        if ($_.Exception.Message -eq
            'A recovery bundle without a checksum sidecar was accepted.') {
            throw
        }
        if ($_.Exception.Message -ne 'Missing recovery-bundle checksum sidecar.') {
            throw
        }
    }

    $bundleBytes = [IO.File]::ReadAllBytes($bundle)
    $bundleBytes[$bundleBytes.Length - 1] =
        $bundleBytes[$bundleBytes.Length - 1] -bxor 1
    $tampered = "$bundle.tampered"
    [IO.File]::WriteAllBytes($tampered, $bundleBytes)
    $tamperedHash = (Get-FileHash `
        -LiteralPath $tampered `
        -Algorithm SHA256).Hash.ToLowerInvariant()
    "$tamperedHash  $([IO.Path]::GetFileName($tampered))" |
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

    $legacyArchive = Join-Path $workspace 'legacy.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory(
        $restored,
        $legacyArchive,
        [IO.Compression.CompressionLevel]::Optimal,
        $false)
    $legacyMagic = [Text.Encoding]::ASCII.GetBytes('ANDREJA-RECOVERY-1')
    $legacyIterations = 210000
    $legacySalt = [Security.Cryptography.RandomNumberGenerator]::GetBytes(16)
    $legacyNonce = [Security.Cryptography.RandomNumberGenerator]::GetBytes(12)
    $legacyTag = [byte[]]::new(16)
    $legacyPlaintext = [IO.File]::ReadAllBytes($legacyArchive)
    $legacyCiphertext = [byte[]]::new($legacyPlaintext.Length)
    $passphraseBytes = [Text.Encoding]::UTF8.GetBytes(
        (Get-Content -LiteralPath $passphrase -Raw).TrimEnd("`r", "`n"))
    $legacyKey = [Security.Cryptography.Rfc2898DeriveBytes]::Pbkdf2(
        $passphraseBytes,
        $legacySalt,
        $legacyIterations,
        [Security.Cryptography.HashAlgorithmName]::SHA256,
        32)
    $legacyAes = [Security.Cryptography.AesGcm]::new($legacyKey, 16)
    try {
        $legacyAes.Encrypt(
            $legacyNonce,
            $legacyPlaintext,
            $legacyCiphertext,
            $legacyTag,
            $legacyMagic)
    }
    finally {
        $legacyAes.Dispose()
        [Security.Cryptography.CryptographicOperations]::ZeroMemory($legacyKey)
        [Security.Cryptography.CryptographicOperations]::ZeroMemory(
            $passphraseBytes)
    }
    $legacyBundle = Join-Path $workspace 'legacy.arb'
    $legacyOutput = [IO.File]::Open(
        $legacyBundle,
        [IO.FileMode]::CreateNew,
        [IO.FileAccess]::Write,
        [IO.FileShare]::None)
    try {
        $legacyOutput.Write($legacyMagic)
        $legacyOutput.Write([BitConverter]::GetBytes($legacyIterations))
        $legacyOutput.Write($legacySalt)
        $legacyOutput.Write($legacyNonce)
        $legacyOutput.Write($legacyTag)
        $legacyOutput.Write([BitConverter]::GetBytes(
            [long] $legacyCiphertext.LongLength))
        $legacyOutput.Write($legacyCiphertext)
    }
    finally {
        $legacyOutput.Dispose()
    }
    $legacyHash = (Get-FileHash -LiteralPath $legacyBundle `
        -Algorithm SHA256).Hash.ToLowerInvariant()
    "$legacyHash  $([IO.Path]::GetFileName($legacyBundle))" |
        Set-Content -LiteralPath "$legacyBundle.sha256" -Encoding ascii
    & (Join-Path $PSScriptRoot 'Restore-EncryptedRecoveryBundle.ps1') `
        -BundlePath $legacyBundle `
        -PassphraseFile $passphrase `
        -OutputDirectory (Join-Path $workspace 'legacy-restored') |
        Out-Null

    Write-Host 'Encrypted recovery syntax, permissions, integrity, and compatibility tests passed.'
}
finally {
    Remove-Item -LiteralPath $workspace -Recurse -Force -ErrorAction SilentlyContinue
}

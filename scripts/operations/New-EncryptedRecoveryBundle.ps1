[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $DumpPath,

    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Container })]
    [string] $DataProtectionKeysPath,

    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $PassphraseFile,

    [string] $OutputDirectory = 'backups/recovery'
)

$ErrorActionPreference = 'Stop'
$magic = [Text.Encoding]::ASCII.GetBytes('ANDREJA-RECOVERY-1')
$iterations = 210000
$keyDirectoryName = 'data-protection-keys'
$resolvedDump = (Resolve-Path -LiteralPath $DumpPath).Path
$resolvedKeys = (Resolve-Path -LiteralPath $DataProtectionKeysPath).Path
$resolvedPassphrase = (Resolve-Path -LiteralPath $PassphraseFile).Path
$keyEntries = @(Get-ChildItem -LiteralPath $resolvedKeys -Force)
if ($keyEntries.Count -eq 0) {
    throw 'The Data Protection key-ring directory is empty.'
}
$checksumPath = "$resolvedDump.sha256"
if (-not (Test-Path -LiteralPath $checksumPath -PathType Leaf)) {
    throw 'Missing PostgreSQL dump checksum sidecar.'
}

$expectedDumpHash = ((Get-Content -LiteralPath $checksumPath -Raw) -split '\s+')[0].ToLowerInvariant()
$actualDumpHash = (Get-FileHash -LiteralPath $resolvedDump -Algorithm SHA256).Hash.ToLowerInvariant()
if ($expectedDumpHash -notmatch '^[0-9a-f]{64}$' -or
    $expectedDumpHash -ne $actualDumpHash) {
    throw 'The PostgreSQL dump checksum does not match.'
}

$passphraseBytes = [Text.Encoding]::UTF8.GetBytes(
    (Get-Content -LiteralPath $resolvedPassphrase -Raw).TrimEnd("`r", "`n"))
if ($passphraseBytes.Length -lt 20 -or $passphraseBytes.Length -gt 1024) {
    [Security.Cryptography.CryptographicOperations]::ZeroMemory($passphraseBytes)
    throw 'The recovery passphrase must contain 20 to 1024 UTF-8 bytes.'
}

$outputRoot = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($outputRoot) | Out-Null
$workRoot = Join-Path ([IO.Path]::GetTempPath()) `
    "andreja-recovery-$([guid]::NewGuid().ToString('N'))"
$archiveRoot = Join-Path $workRoot 'archive'
$keyTarget = Join-Path $archiveRoot $keyDirectoryName
$stamp = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ')
$archivePath = Join-Path $workRoot 'recovery.zip'
$bundlePath = Join-Path $outputRoot "andreja-recovery-$stamp.arb"
$temporaryBundlePath = "$bundlePath.tmp"

$key = $null
try {
    [IO.Directory]::CreateDirectory($keyTarget) | Out-Null
    Copy-Item -LiteralPath $resolvedDump -Destination (Join-Path $archiveRoot 'postgres.dump')
    $keyEntries | Copy-Item -Destination $keyTarget -Recurse -Force

    $files = @(Get-ChildItem -LiteralPath $archiveRoot -File -Recurse |
        Sort-Object FullName | ForEach-Object {
            [ordered]@{
                path = [IO.Path]::GetRelativePath(
                    $archiveRoot,
                    $_.FullName).Replace('\', '/')
                sha256 = (Get-FileHash `
                    -LiteralPath $_.FullName `
                    -Algorithm SHA256).Hash.ToLowerInvariant()
                bytes = $_.Length
            }
        })
    [ordered]@{
        schema = 'andreja-encrypted-recovery-v1'
        createdAtUtc = [DateTimeOffset]::UtcNow.ToString('O')
        postgresDump = 'postgres.dump'
        dataProtectionKeys = $keyDirectoryName
        files = $files
    } | ConvertTo-Json -Depth 6 |
        Set-Content -LiteralPath (Join-Path $archiveRoot 'manifest.json') `
            -Encoding utf8NoBOM

    [IO.Compression.ZipFile]::CreateFromDirectory(
        $archiveRoot,
        $archivePath,
        [IO.Compression.CompressionLevel]::Optimal,
        $false)
    $plaintext = [IO.File]::ReadAllBytes($archivePath)
    $salt = [Security.Cryptography.RandomNumberGenerator]::GetBytes(16)
    $nonce = [Security.Cryptography.RandomNumberGenerator]::GetBytes(12)
    $tag = [byte[]]::new(16)
    $ciphertext = [byte[]]::new($plaintext.Length)
    $key = [Security.Cryptography.Rfc2898DeriveBytes]::Pbkdf2(
        $passphraseBytes,
        $salt,
        $iterations,
        [Security.Cryptography.HashAlgorithmName]::SHA256,
        32)
    $aes = [Security.Cryptography.AesGcm]::new($key, 16)
    try {
        $aes.Encrypt($nonce, $plaintext, $ciphertext, $tag, $magic)
    }
    finally {
        $aes.Dispose()
    }

    $output = [IO.File]::Open(
        $temporaryBundlePath,
        [IO.FileMode]::CreateNew,
        [IO.FileAccess]::Write,
        [IO.FileShare]::None)
    try {
        $output.Write($magic)
        $output.Write([BitConverter]::GetBytes($iterations))
        $output.Write($salt)
        $output.Write($nonce)
        $output.Write($tag)
        $output.Write([BitConverter]::GetBytes([long] $ciphertext.LongLength))
        $output.Write($ciphertext)
        $output.Flush($true)
    }
    finally {
        $output.Dispose()
    }
    [IO.File]::Move($temporaryBundlePath, $bundlePath, $false)
    $bundleHash = (Get-FileHash -LiteralPath $bundlePath -Algorithm SHA256)
    $bundleHash = $bundleHash.Hash.ToLowerInvariant()
    "$bundleHash  $([IO.Path]::GetFileName($bundlePath))" |
        Set-Content -LiteralPath "$bundlePath.sha256" -Encoding ascii
    Write-Output $bundlePath
}
finally {
    [Security.Cryptography.CryptographicOperations]::ZeroMemory($passphraseBytes)
    if ($null -ne $key) {
        [Security.Cryptography.CryptographicOperations]::ZeroMemory($key)
    }
    Remove-Item -LiteralPath $workRoot -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $temporaryBundlePath -Force -ErrorAction SilentlyContinue
}

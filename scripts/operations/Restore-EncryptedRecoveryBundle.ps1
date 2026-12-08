[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $BundlePath,

    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $PassphraseFile,

    [Parameter(Mandatory)]
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$magic = [Text.Encoding]::ASCII.GetBytes('ANDREJA-RECOVERY-1')
$resolvedBundle = (Resolve-Path -LiteralPath $BundlePath).Path
$checksumPath = "$resolvedBundle.sha256"
if (-not (Test-Path -LiteralPath $checksumPath -PathType Leaf)) {
    throw 'Missing recovery-bundle checksum sidecar.'
}

$expectedHash = ((Get-Content -LiteralPath $checksumPath -Raw) -split '\s+')[0].ToLowerInvariant()
$actualHash = (Get-FileHash `
    -LiteralPath $resolvedBundle `
    -Algorithm SHA256).Hash.ToLowerInvariant()
if ($expectedHash -notmatch '^[0-9a-f]{64}$' -or
    $expectedHash -ne $actualHash) {
    throw 'The recovery-bundle checksum does not match.'
}

$resolvedOutput = [IO.Path]::GetFullPath($OutputDirectory)
$outputExists = Test-Path -LiteralPath $resolvedOutput
$outputNotEmpty = $outputExists -and
    @(Get-ChildItem -LiteralPath $resolvedOutput -Force).Count -gt 0
if ($outputNotEmpty) {
    throw 'Recovery output must be absent or empty.'
}

$passphraseText = Get-Content `
    -LiteralPath (Resolve-Path -LiteralPath $PassphraseFile) `
    -Raw
$passphraseBytes = [Text.Encoding]::UTF8.GetBytes(
    $passphraseText.TrimEnd("`r", "`n"))
$workRoot = Join-Path ([IO.Path]::GetTempPath()) `
    "andreja-restore-$([guid]::NewGuid().ToString('N'))"
$archivePath = Join-Path $workRoot 'recovery.zip'
$extractionPath = Join-Path $workRoot 'extracted'
$key = $null
try {
    [IO.Directory]::CreateDirectory($workRoot) | Out-Null
    $bytes = [IO.File]::ReadAllBytes($resolvedBundle)
    $offset = 0
    if ($bytes.Length -lt 16 + 4 + 16 + 12 + 16 + 8) {
        throw 'The recovery bundle is truncated.'
    }

    $foundMagic = $bytes[$offset..($offset + $magic.Length - 1)]
    if ([Convert]::ToBase64String($magic) -cne
        [Convert]::ToBase64String($foundMagic)) {
        throw 'The recovery bundle format is invalid.'
    }
    $offset += $magic.Length
    $iterations = [BitConverter]::ToInt32($bytes, $offset)
    $offset += 4
    if ($iterations -lt 100000 -or $iterations -gt 1000000) {
        throw 'The recovery bundle iteration count is invalid.'
    }

    $salt = $bytes[$offset..($offset + 15)]
    $offset += 16
    $nonce = $bytes[$offset..($offset + 11)]
    $offset += 12
    $tag = $bytes[$offset..($offset + 15)]
    $offset += 16
    $ciphertextLength = [BitConverter]::ToInt64($bytes, $offset)
    $offset += 8
    if ($ciphertextLength -le 0 -or
        $ciphertextLength -ne ($bytes.Length - $offset)) {
        throw 'The recovery bundle length is invalid.'
    }

    $ciphertext = $bytes[$offset..($bytes.Length - 1)]
    $plaintext = [byte[]]::new([int] $ciphertextLength)
    $key = [Security.Cryptography.Rfc2898DeriveBytes]::Pbkdf2(
        $passphraseBytes,
        $salt,
        $iterations,
        [Security.Cryptography.HashAlgorithmName]::SHA256,
        32)
    try {
        $aes = [Security.Cryptography.AesGcm]::new($key, 16)
        try {
            $aes.Decrypt($nonce, $ciphertext, $tag, $plaintext, $magic)
        }
        finally {
            $aes.Dispose()
        }
    }
    catch [Security.Cryptography.CryptographicException] {
        throw 'The recovery bundle authentication or passphrase failed.'
    }

    [IO.File]::WriteAllBytes($archivePath, $plaintext)
    [IO.Directory]::CreateDirectory($extractionPath) | Out-Null
    $archive = [IO.Compression.ZipFile]::OpenRead($archivePath)
    try {
        foreach ($entry in $archive.Entries) {
            $normalized = $entry.FullName.Replace('\', '/')
            $unsafePath = [string]::IsNullOrWhiteSpace($normalized) -or
                $normalized.StartsWith('/') -or
                $normalized.StartsWith('../') -or
                $normalized.Contains('/../')
            if ($unsafePath) {
                throw 'The recovery archive contains an unsafe path.'
            }
        }
    }
    finally {
        $archive.Dispose()
    }
    [IO.Compression.ZipFile]::ExtractToDirectory($archivePath, $extractionPath)

    $manifestPath = Join-Path $extractionPath 'manifest.json'
    $manifest = Get-Content -LiteralPath $manifestPath -Raw |
        ConvertFrom-Json -Depth 10
    if ($manifest.schema -ne 'andreja-encrypted-recovery-v1') {
        throw 'The recovery manifest schema is invalid.'
    }

    $expectedFiles = @($manifest.files)
    $actualFiles = @(Get-ChildItem -LiteralPath $extractionPath -File -Recurse |
        Where-Object FullName -ne $manifestPath |
        ForEach-Object { [IO.Path]::GetRelativePath(
            $extractionPath,
            $_.FullName).Replace('\', '/') } |
        Sort-Object)
    $manifestFiles = @($expectedFiles.path | Sort-Object)
    if (Compare-Object $manifestFiles $actualFiles -SyncWindow 0) {
        throw 'The recovery manifest file inventory does not match the archive.'
    }

    foreach ($file in $expectedFiles) {
        $path = Join-Path `
            $extractionPath `
            $file.path.Replace('/', '\')
        $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($file.sha256 -ne $hash -or
            [long] $file.bytes -ne (Get-Item -LiteralPath $path).Length) {
            throw "Recovery integrity verification failed for '$($file.path)'."
        }
    }

    [IO.Directory]::CreateDirectory($resolvedOutput) | Out-Null
    Get-ChildItem -LiteralPath $extractionPath -Force | ForEach-Object {
        Copy-Item `
            -LiteralPath $_.FullName `
            -Destination $resolvedOutput `
            -Recurse `
            -Force
    }
    Write-Output $resolvedOutput
}
finally {
    [Security.Cryptography.CryptographicOperations]::ZeroMemory($passphraseBytes)
    if ($null -ne $key) {
        [Security.Cryptography.CryptographicOperations]::ZeroMemory($key)
    }
    Remove-Item -LiteralPath $workRoot -Recurse -Force -ErrorAction SilentlyContinue
}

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

function Set-OwnerOnlyDirectory {
    param(
        [Parameter(Mandatory)][string] $Path,
        [switch] $Recursive
    )

    if ([OperatingSystem]::IsWindows()) {
        $identity = [Security.Principal.WindowsIdentity]::GetCurrent().Name
        & icacls.exe $Path '/inheritance:r' '/grant:r' "${identity}:(OI)(CI)F" |
            Out-Null
        if ($LASTEXITCODE -ne 0) {
            throw "Unable to restrict directory permissions for '$Path'."
        }
        if ($Recursive) {
            Get-ChildItem -LiteralPath $Path -Force -Recurse | ForEach-Object {
                if ($_.Attributes -band [IO.FileAttributes]::Directory) {
                    & icacls.exe $_.FullName `
                        '/inheritance:r' `
                        '/grant:r' `
                        "${identity}:(OI)(CI)F" |
                        Out-Null
                }
                else {
                    & icacls.exe $_.FullName `
                        '/inheritance:r' `
                        '/grant:r' `
                        "${identity}:F" |
                        Out-Null
                }
                if ($LASTEXITCODE -ne 0) {
                    throw "Unable to restrict permissions for '$($_.FullName)'."
                }
            }
        }
        return
    }

    $directoryMode = [IO.UnixFileMode]::UserRead -bor
        [IO.UnixFileMode]::UserWrite -bor
        [IO.UnixFileMode]::UserExecute
    $fileMode = [IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite
    [IO.File]::SetUnixFileMode($Path, $directoryMode)
    if ($Recursive) {
        Get-ChildItem -LiteralPath $Path -Force -Recurse | ForEach-Object {
            $mode = if ($_.Attributes -band [IO.FileAttributes]::Directory) {
                $directoryMode
            }
            else {
                $fileMode
            }
            [IO.File]::SetUnixFileMode($_.FullName, $mode)
        }
    }
}

function Set-OwnerOnlyFile {
    param([Parameter(Mandatory)][string] $Path)

    if ([OperatingSystem]::IsWindows()) {
        $identity = [Security.Principal.WindowsIdentity]::GetCurrent().Name
        & icacls.exe $Path '/inheritance:r' '/grant:r' "${identity}:F" | Out-Null
        if ($LASTEXITCODE -ne 0) {
            throw "Unable to restrict file permissions for '$Path'."
        }
        return
    }

    $mode = [IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite
    [IO.File]::SetUnixFileMode($Path, $mode)
}

function Read-Exactly {
    param(
        [Parameter(Mandatory)][IO.Stream] $Stream,
        [Parameter(Mandatory)][byte[]] $Buffer
    )

    $offset = 0
    while ($offset -lt $Buffer.Length) {
        $read = $Stream.Read($Buffer, $offset, $Buffer.Length - $offset)
        if ($read -eq 0) {
            throw 'The recovery bundle is truncated.'
        }
        $offset += $read
    }
}

function Write-OwnerOnlyFile {
    param(
        [Parameter(Mandatory)][string] $Path,
        [Parameter(Mandatory)][byte[]] $Bytes
    )

    $stream = [IO.File]::Open(
        $Path,
        [IO.FileMode]::CreateNew,
        [IO.FileAccess]::Write,
        [IO.FileShare]::None)
    try {
        Set-OwnerOnlyFile -Path $Path
        $stream.Write($Bytes)
    }
    finally {
        $stream.Dispose()
    }
}

$magicV1 = [Text.Encoding]::ASCII.GetBytes('ANDREJA-RECOVERY-1')
$magicV2 = [Text.Encoding]::ASCII.GetBytes('ANDREJA-RECOVERY-2')
$currentChunkSize = 1048576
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
    Set-OwnerOnlyDirectory -Path $workRoot
    $bundleStream = [IO.File]::OpenRead($resolvedBundle)
    try {
        $foundMagic = [byte[]]::new($magicV2.Length)
        Read-Exactly -Stream $bundleStream -Buffer $foundMagic
        $isV1 = [Convert]::ToBase64String($magicV1) -ceq
            [Convert]::ToBase64String($foundMagic)
        $isV2 = [Convert]::ToBase64String($magicV2) -ceq
            [Convert]::ToBase64String($foundMagic)
        if (-not $isV1 -and -not $isV2) {
            throw 'The recovery bundle format is invalid.'
        }

        $iterationBytes = [byte[]]::new(4)
        $salt = [byte[]]::new(16)
        Read-Exactly -Stream $bundleStream -Buffer $iterationBytes
        Read-Exactly -Stream $bundleStream -Buffer $salt
        $iterations = [BitConverter]::ToInt32($iterationBytes, 0)
        if ($iterations -lt 100000 -or $iterations -gt 1000000) {
            throw 'The recovery bundle iteration count is invalid.'
        }
        $key = [Security.Cryptography.Rfc2898DeriveBytes]::Pbkdf2(
            $passphraseBytes,
            $salt,
            $iterations,
            [Security.Cryptography.HashAlgorithmName]::SHA256,
            32)

        if ($isV1) {
            $nonce = [byte[]]::new(12)
            $tag = [byte[]]::new(16)
            $lengthBytes = [byte[]]::new(8)
            Read-Exactly -Stream $bundleStream -Buffer $nonce
            Read-Exactly -Stream $bundleStream -Buffer $tag
            Read-Exactly -Stream $bundleStream -Buffer $lengthBytes
            $ciphertextLength = [BitConverter]::ToInt64($lengthBytes, 0)
            if ($ciphertextLength -le 0 -or
                $ciphertextLength -gt [int]::MaxValue -or
                $ciphertextLength -ne ($bundleStream.Length - $bundleStream.Position)) {
                throw 'The recovery bundle length is invalid.'
            }

            $ciphertext = [byte[]]::new([int] $ciphertextLength)
            Read-Exactly -Stream $bundleStream -Buffer $ciphertext
            $plaintext = [byte[]]::new($ciphertext.Length)
            $aes = [Security.Cryptography.AesGcm]::new($key, 16)
            try {
                try {
                    $aes.Decrypt(
                        $nonce,
                        $ciphertext,
                        $tag,
                        $plaintext,
                        $magicV1)
                }
                catch [Security.Cryptography.CryptographicException] {
                    throw 'The recovery bundle authentication or passphrase failed.'
                }
                Write-OwnerOnlyFile -Path $archivePath -Bytes $plaintext
            }
            finally {
                $aes.Dispose()
                [Security.Cryptography.CryptographicOperations]::ZeroMemory(
                    $plaintext)
            }
        }
        else {
            $noncePrefix = [byte[]]::new(8)
            $chunkSizeBytes = [byte[]]::new(4)
            $lengthBytes = [byte[]]::new(8)
            Read-Exactly -Stream $bundleStream -Buffer $noncePrefix
            Read-Exactly -Stream $bundleStream -Buffer $chunkSizeBytes
            Read-Exactly -Stream $bundleStream -Buffer $lengthBytes
            $chunkSize = [BitConverter]::ToInt32($chunkSizeBytes, 0)
            $plaintextLength = [BitConverter]::ToInt64($lengthBytes, 0)
            $headerLength = $foundMagic.Length + $iterationBytes.Length +
                $salt.Length + $noncePrefix.Length +
                $chunkSizeBytes.Length + $lengthBytes.Length
            if ($chunkSize -ne $currentChunkSize -or $plaintextLength -le 0) {
                throw 'The recovery bundle chunk metadata is invalid.'
            }
            $chunkCount = [long] [Math]::Ceiling(
                $plaintextLength / [double] $chunkSize)
            $remainingPayload = $bundleStream.Length - $bundleStream.Position
            if ($chunkCount -lt 1 -or
                $chunkCount -gt [uint32]::MaxValue -or
                $remainingPayload -lt $plaintextLength -or
                $remainingPayload - $plaintextLength -ne $chunkCount * 16L) {
                throw 'The recovery bundle length is invalid.'
            }

            $header = [byte[]]::new($headerLength)
            $headerOffset = 0
            [Array]::Copy(
                $foundMagic, 0, $header, $headerOffset, $foundMagic.Length)
            $headerOffset += $foundMagic.Length
            [Array]::Copy(
                $iterationBytes,
                0,
                $header,
                $headerOffset,
                $iterationBytes.Length)
            $headerOffset += $iterationBytes.Length
            [Array]::Copy($salt, 0, $header, $headerOffset, $salt.Length)
            $headerOffset += $salt.Length
            [Array]::Copy(
                $noncePrefix,
                0,
                $header,
                $headerOffset,
                $noncePrefix.Length)
            $headerOffset += $noncePrefix.Length
            [Array]::Copy(
                $chunkSizeBytes,
                0,
                $header,
                $headerOffset,
                $chunkSizeBytes.Length)
            $headerOffset += $chunkSizeBytes.Length
            [Array]::Copy(
                $lengthBytes, 0, $header, $headerOffset, $lengthBytes.Length)

            $archiveStream = [IO.File]::Open(
                $archivePath,
                [IO.FileMode]::CreateNew,
                [IO.FileAccess]::Write,
                [IO.FileShare]::None)
            try {
                Set-OwnerOnlyFile -Path $archivePath
                $aes = [Security.Cryptography.AesGcm]::new($key, 16)
                try {
                    [long] $remaining = $plaintextLength
                    [uint32] $chunkIndex = 0
                    while ($remaining -gt 0) {
                        $count = [Math]::Min([long] $chunkSize, $remaining)
                        $ciphertextChunk = [byte[]]::new([int] $count)
                        $plaintextChunk = [byte[]]::new([int] $count)
                        $tag = [byte[]]::new(16)
                        Read-Exactly -Stream $bundleStream -Buffer $ciphertextChunk
                        Read-Exactly -Stream $bundleStream -Buffer $tag
                        $nonce = [byte[]]::new(12)
                        [Array]::Copy(
                            $noncePrefix,
                            $nonce,
                            $noncePrefix.Length)
                        [Array]::Copy(
                            [BitConverter]::GetBytes($chunkIndex),
                            0,
                            $nonce,
                            $noncePrefix.Length,
                            4)
                        $aad = [byte[]]::new($header.Length + 4)
                        [Array]::Copy($header, $aad, $header.Length)
                        [Array]::Copy(
                            [BitConverter]::GetBytes($chunkIndex),
                            0,
                            $aad,
                            $header.Length,
                            4)
                        try {
                            try {
                                $aes.Decrypt(
                                    $nonce,
                                    $ciphertextChunk,
                                    $tag,
                                    $plaintextChunk,
                                    $aad)
                            }
                            catch [Security.Cryptography.CryptographicException] {
                                throw 'The recovery bundle authentication or passphrase failed.'
                            }
                            $archiveStream.Write($plaintextChunk)
                        }
                        finally {
                            [Security.Cryptography.CryptographicOperations]::ZeroMemory(
                                $plaintextChunk)
                        }
                        $remaining -= $count
                        $chunkIndex++
                    }
                }
                finally {
                    $aes.Dispose()
                }
                $archiveStream.Flush($true)
            }
            finally {
                $archiveStream.Dispose()
            }
        }
    }
    finally {
        $bundleStream.Dispose()
    }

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
    Set-OwnerOnlyDirectory -Path $extractionPath -Recursive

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
    Set-OwnerOnlyDirectory -Path $resolvedOutput
    Get-ChildItem -LiteralPath $extractionPath -Force | ForEach-Object {
        Copy-Item `
            -LiteralPath $_.FullName `
            -Destination $resolvedOutput `
            -Recurse `
            -Force
    }
    Set-OwnerOnlyDirectory -Path $resolvedOutput -Recursive
    Write-Output $resolvedOutput
}
finally {
    [Security.Cryptography.CryptographicOperations]::ZeroMemory($passphraseBytes)
    if ($null -ne $key) {
        [Security.Cryptography.CryptographicOperations]::ZeroMemory($key)
    }
    Remove-Item -LiteralPath $workRoot -Recurse -Force -ErrorAction SilentlyContinue
}

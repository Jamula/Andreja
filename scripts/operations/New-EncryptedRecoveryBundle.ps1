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

function Read-IntoBuffer {
    param(
        [Parameter(Mandatory)][IO.Stream] $Stream,
        [Parameter(Mandatory)][byte[]] $Buffer,
        [Parameter(Mandatory)][int] $Count
    )

    $offset = 0
    while ($offset -lt $Count) {
        $read = $Stream.Read($Buffer, $offset, $Count - $offset)
        if ($read -eq 0) {
            throw 'The recovery archive changed while it was being encrypted.'
        }
        $offset += $read
    }
}

$magic = [Text.Encoding]::ASCII.GetBytes('ANDREJA-RECOVERY-2')
$iterations = 600000
$chunkSize = 1048576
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
$invocationId = [guid]::NewGuid().ToString('N')
$workRoot = Join-Path ([IO.Path]::GetTempPath()) `
    "andreja-recovery-$invocationId"
$archiveRoot = Join-Path $workRoot 'archive'
$keyTarget = Join-Path $archiveRoot $keyDirectoryName
$stamp = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ')
$archivePath = Join-Path $workRoot 'recovery.zip'
$bundlePath = Join-Path $outputRoot "andreja-recovery-$stamp-$invocationId.arb"
$temporaryBundlePath = "$bundlePath.tmp"

$key = $null
try {
    [IO.Directory]::CreateDirectory($workRoot) | Out-Null
    Set-OwnerOnlyDirectory -Path $workRoot
    [IO.Directory]::CreateDirectory($keyTarget) | Out-Null
    $stagedDump = Join-Path $archiveRoot 'postgres.dump'
    Copy-Item -LiteralPath $resolvedDump -Destination $stagedDump
    $stagedDumpHash = (Get-FileHash `
        -LiteralPath $stagedDump `
        -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($stagedDumpHash -ne $actualDumpHash) {
        throw 'The staged PostgreSQL dump checksum does not match.'
    }
    "$stagedDumpHash  postgres.dump" |
        Set-Content -LiteralPath (Join-Path $archiveRoot 'postgres.dump.sha256') `
            -Encoding ascii
    $keyEntries | Copy-Item -Destination $keyTarget -Recurse -Force

    Set-OwnerOnlyDirectory -Path $workRoot -Recursive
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
    Set-OwnerOnlyFile -Path $archivePath

    $salt = [Security.Cryptography.RandomNumberGenerator]::GetBytes(16)
    $noncePrefix = [Security.Cryptography.RandomNumberGenerator]::GetBytes(8)
    $iterationBytes = [BitConverter]::GetBytes($iterations)
    $chunkSizeBytes = [BitConverter]::GetBytes($chunkSize)
    $plaintextLength = (Get-Item -LiteralPath $archivePath).Length
    $plaintextLengthBytes = [BitConverter]::GetBytes([long] $plaintextLength)
    $headerLength = $magic.Length + $iterationBytes.Length +
        $salt.Length + $noncePrefix.Length +
        $chunkSizeBytes.Length + $plaintextLengthBytes.Length
    $header = [byte[]]::new($headerLength)
    $headerOffset = 0
    [Array]::Copy($magic, 0, $header, $headerOffset, $magic.Length)
    $headerOffset += $magic.Length
    [Array]::Copy(
        $iterationBytes, 0, $header, $headerOffset, $iterationBytes.Length)
    $headerOffset += $iterationBytes.Length
    [Array]::Copy($salt, 0, $header, $headerOffset, $salt.Length)
    $headerOffset += $salt.Length
    [Array]::Copy(
        $noncePrefix, 0, $header, $headerOffset, $noncePrefix.Length)
    $headerOffset += $noncePrefix.Length
    [Array]::Copy(
        $chunkSizeBytes, 0, $header, $headerOffset, $chunkSizeBytes.Length)
    $headerOffset += $chunkSizeBytes.Length
    [Array]::Copy(
        $plaintextLengthBytes,
        0,
        $header,
        $headerOffset,
        $plaintextLengthBytes.Length)

    $key = [Security.Cryptography.Rfc2898DeriveBytes]::Pbkdf2(
        $passphraseBytes,
        $salt,
        $iterations,
        [Security.Cryptography.HashAlgorithmName]::SHA256,
        32)
    $output = [IO.File]::Open(
        $temporaryBundlePath,
        [IO.FileMode]::CreateNew,
        [IO.FileAccess]::Write,
        [IO.FileShare]::None)
    try {
        Set-OwnerOnlyFile -Path $temporaryBundlePath
        $output.Write($header)
        $plaintextStream = [IO.File]::OpenRead($archivePath)
        $aes = [Security.Cryptography.AesGcm]::new($key, 16)
        try {
            [long] $remaining = $plaintextLength
            [uint32] $chunkIndex = 0
            while ($remaining -gt 0) {
                $count = [Math]::Min([long] $chunkSize, $remaining)
                $plaintextChunk = [byte[]]::new([int] $count)
                Read-IntoBuffer -Stream $plaintextStream `
                    -Buffer $plaintextChunk -Count $plaintextChunk.Length
                $ciphertextChunk = [byte[]]::new($plaintextChunk.Length)
                $tag = [byte[]]::new(16)
                $nonce = [byte[]]::new(12)
                [Array]::Copy($noncePrefix, $nonce, $noncePrefix.Length)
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
                    $aes.Encrypt(
                        $nonce,
                        $plaintextChunk,
                        $ciphertextChunk,
                        $tag,
                        $aad)
                    $output.Write($ciphertextChunk)
                    $output.Write($tag)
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
            $plaintextStream.Dispose()
        }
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

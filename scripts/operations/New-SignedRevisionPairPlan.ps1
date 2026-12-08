[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Container })]
    [string] $CurrentBundleDirectory,

    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Container })]
    [string] $CandidateBundleDirectory,

    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $TrustedPolicyPath,

    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $TrustedRootPath,

    [Parameter(Mandatory)]
    [string] $OutputPath
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$verifyScript = Join-Path $repositoryRoot 'scripts\supply-chain\Test-OciEvidence.ps1'
$currentRoot = (Resolve-Path -LiteralPath $CurrentBundleDirectory).Path
$candidateRoot = (Resolve-Path -LiteralPath $CandidateBundleDirectory).Path

foreach ($bundleRoot in @($currentRoot, $candidateRoot)) {
    & $verifyScript `
        -BundleDirectory $bundleRoot `
        -TrustedPolicyPath $TrustedPolicyPath `
        -TrustedRootPath $TrustedRootPath `
        -ExpectedSigningMode keyless-sigstore |
        Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw 'A signed revision failed offline OCI evidence verification.'
    }
}

$current = Get-Content -LiteralPath (Join-Path $currentRoot 'evidence.json') -Raw |
    ConvertFrom-Json -Depth 100
$candidate = Get-Content -LiteralPath (Join-Path $candidateRoot 'evidence.json') -Raw |
    ConvertFrom-Json -Depth 100
if ($current.source.revision -eq $candidate.source.revision -or
    $current.image.digest -eq $candidate.image.digest) {
    throw 'Upgrade and rollback require two distinct verified source revisions and image digests.'
}
foreach ($evidence in @($current, $candidate)) {
    if ($evidence.source.ref -notmatch '^refs/tags/v[0-9]') {
        throw 'A signed revision is not bound to an authorized v* tag ref.'
    }
    if ($evidence.source.revision -notmatch '^[0-9a-f]{40,64}$' -or
        $evidence.image.digest -notmatch '^sha256:[0-9a-f]{64}$' -or
        [string]::IsNullOrWhiteSpace($evidence.image.immutableReference)) {
        throw 'A signed revision has incomplete immutable identity metadata.'
    }
}

$resolvedOutput = [IO.Path]::GetFullPath($OutputPath)
$outputDirectory = Split-Path -Parent $resolvedOutput
if ($outputDirectory) {
    [IO.Directory]::CreateDirectory($outputDirectory) | Out-Null
}
if (Test-Path -LiteralPath $resolvedOutput) {
    throw 'The signed revision-pair plan already exists; refusing to overwrite evidence.'
}

[ordered]@{
    schema = 'andreja-signed-revision-pair-plan-v1'
    createdAtUtc = [DateTimeOffset]::UtcNow.ToString('O')
    authorization = 'preflight-only; no tag push, publication, or Compose switch performed'
    rollback = [ordered]@{
        sourceRef = $current.source.ref
        sourceRevision = $current.source.revision
        imageDigest = $current.image.digest
        immutableReference = $current.image.immutableReference
        evidenceSha256 = (Get-FileHash -LiteralPath (
            Join-Path $currentRoot 'evidence.json') -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    candidate = [ordered]@{
        sourceRef = $candidate.source.ref
        sourceRevision = $candidate.source.revision
        imageDigest = $candidate.image.digest
        immutableReference = $candidate.image.immutableReference
        evidenceSha256 = (Get-FileHash -LiteralPath (
            Join-Path $candidateRoot 'evidence.json') -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    requiredNextEvidence = @(
        'recovery bundle SHA-256 and clean-restore receipt',
        'pre-update readiness, identity, audit, and portability checks',
        'candidate migration approval and readiness evidence',
        'candidate-to-rollback data and key continuity receipt'
    )
} | ConvertTo-Json -Depth 8 |
    Set-Content -LiteralPath $resolvedOutput -Encoding utf8NoBOM

Write-Output $resolvedOutput

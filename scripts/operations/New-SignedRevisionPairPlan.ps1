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
    [string] $CurrentTrustedPolicyPath,

    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $CandidateTrustedPolicyPath,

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

foreach ($bundle in @(
        [pscustomobject]@{
            Root = $currentRoot
            PolicyPath = $CurrentTrustedPolicyPath
        },
        [pscustomobject]@{
            Root = $candidateRoot
            PolicyPath = $CandidateTrustedPolicyPath
        })) {
    & $verifyScript `
        -BundleDirectory $bundle.Root `
        -TrustedPolicyPath $bundle.PolicyPath `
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
if ($current.source.commit -eq $candidate.source.commit -or
    $current.image.digest -eq $candidate.image.digest) {
    throw 'Upgrade and rollback require two distinct verified source commits and image digests.'
}
foreach ($evidence in @($current, $candidate)) {
    if ($evidence.source.ref -notmatch '^refs/tags/v[0-9]') {
        throw 'A signed revision is not bound to an authorized v* tag ref.'
    }
    if ($evidence.source.commit -notmatch '^[0-9a-f]{40,64}$' -or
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
    humanAuthorizationRequired = @(
        'Cyrus must explicitly authorize the protected v* tag for the current revision',
        'Cyrus must explicitly authorize a distinct protected v* tag for the candidate revision',
        'Cyrus must authorize the disposable-only signed Compose upgrade and rollback rehearsal',
        'the human authorization must name the exact refs, commits, image digests, trusted root, and evidence custody'
    )
    rollback = [ordered]@{
        sourceRef = $current.source.ref
        sourceCommit = $current.source.commit
        imageDigest = $current.image.digest
        immutableReference = $current.image.immutableReference
        trustedPolicySha256 = (Get-FileHash -LiteralPath (
            $CurrentTrustedPolicyPath) -Algorithm SHA256).Hash.ToLowerInvariant()
        evidenceSha256 = (Get-FileHash -LiteralPath (
            Join-Path $currentRoot 'evidence.json') -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    candidate = [ordered]@{
        sourceRef = $candidate.source.ref
        sourceCommit = $candidate.source.commit
        imageDigest = $candidate.image.digest
        immutableReference = $candidate.image.immutableReference
        trustedPolicySha256 = (Get-FileHash -LiteralPath (
            $CandidateTrustedPolicyPath) -Algorithm SHA256).Hash.ToLowerInvariant()
        evidenceSha256 = (Get-FileHash -LiteralPath (
            Join-Path $candidateRoot 'evidence.json') -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    requiredNextEvidence = @(
        'recovery bundle SHA-256 and clean-restore receipt',
        'pre-update readiness, identity, audit, and portability checks',
        'candidate migration approval and readiness evidence',
        'candidate-to-rollback data, Data Protection key, passkey, audit, and idempotency receipt',
        'human assistive-technology walkthrough receipt for the exact candidate digest'
    )
} | ConvertTo-Json -Depth 8 |
    Set-Content -LiteralPath $resolvedOutput -Encoding utf8NoBOM

Write-Output $resolvedOutput

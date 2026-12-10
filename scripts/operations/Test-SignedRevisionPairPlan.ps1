[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$planScript = Join-Path $PSScriptRoot 'New-SignedRevisionPairPlan.ps1'
$tokens = $null
$errors = $null
[System.Management.Automation.Language.Parser]::ParseFile(
    $planScript,
    [ref] $tokens,
    [ref] $errors) | Out-Null
if ($errors.Count -ne 0) {
    throw ($errors | ForEach-Object Message) -join [Environment]::NewLine
}

$text = Get-Content -LiteralPath $planScript -Raw
foreach ($forbidden in @(
        'cosign sign',
        'docker compose up',
        'docker compose down',
        'git tag',
        'git push')) {
    if ($text.Contains($forbidden, [StringComparison]::Ordinal)) {
        throw "Signed revision preflight must not contain '$forbidden'."
    }
}

$workspace = Join-Path $PSScriptRoot `
    "andreja-revision-pair-test-$([guid]::NewGuid().ToString('N'))"
try {
    $fixtureRoot = Join-Path $workspace 'fixture-repository'
    $fixtureOperations = Join-Path $fixtureRoot 'scripts\operations'
    $fixtureSupplyChain = Join-Path $fixtureRoot 'scripts\supply-chain'
    $currentRoot = Join-Path $workspace 'current'
    $candidateRoot = Join-Path $workspace 'candidate'
    $currentTrustedPolicy = Join-Path $workspace 'current-trusted-policy.json'
    $candidateTrustedPolicy = Join-Path $workspace 'candidate-trusted-policy.json'
    $trustedRoot = Join-Path $workspace 'trusted-root.json'
    $outputPath = Join-Path $workspace 'pair-plan.json'
    [IO.Directory]::CreateDirectory($fixtureOperations) | Out-Null
    [IO.Directory]::CreateDirectory($fixtureSupplyChain) | Out-Null
    [IO.Directory]::CreateDirectory($currentRoot) | Out-Null
    [IO.Directory]::CreateDirectory($candidateRoot) | Out-Null
    Copy-Item -LiteralPath $planScript `
        -Destination (Join-Path $fixtureOperations 'New-SignedRevisionPairPlan.ps1')
    @'
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $BundleDirectory,
    [string] $TrustedPolicyPath,
    [string] $TrustedRootPath,
    [string] $ExpectedSigningMode
)

$bundleName = Split-Path -Leaf $BundleDirectory
$policy = Get-Content -LiteralPath $TrustedPolicyPath -Raw |
    ConvertFrom-Json
if ($policy.policy -ne $bundleName) {
    throw "The $bundleName bundle was verified with the wrong trusted policy."
}
$global:LASTEXITCODE = 0
'@ | Set-Content -LiteralPath (
        Join-Path $fixtureSupplyChain 'Test-OciEvidence.ps1') -Encoding utf8NoBOM
    '{"policy":"current"}' |
        Set-Content -LiteralPath $currentTrustedPolicy -Encoding utf8NoBOM
    '{"policy":"candidate"}' |
        Set-Content -LiteralPath $candidateTrustedPolicy -Encoding utf8NoBOM
    '{}' | Set-Content -LiteralPath $trustedRoot -Encoding utf8NoBOM

    $currentCommit = '1111111111111111111111111111111111111111'
    $candidateCommit = '2222222222222222222222222222222222222222'
    $currentDigest = "sha256:$('a' * 64)"
    $candidateDigest = "sha256:$('b' * 64)"
    function Write-Evidence {
        param(
            [Parameter(Mandatory)][string] $Root,
            [Parameter(Mandatory)][string] $Commit,
            [Parameter(Mandatory)][string] $Digest,
            [Parameter(Mandatory)][string] $Ref
        )

        [ordered]@{
            source = [ordered]@{
                commit = $Commit
                ref = $Ref
            }
            image = [ordered]@{
                digest = $Digest
                immutableReference = "andreja@$Digest"
            }
        } | ConvertTo-Json -Depth 8 |
            Set-Content -LiteralPath (Join-Path $Root 'evidence.json') `
                -Encoding utf8NoBOM
    }

    Write-Evidence -Root $currentRoot -Commit $currentCommit `
        -Digest $currentDigest -Ref 'refs/tags/v1.0.0'
    Write-Evidence -Root $candidateRoot -Commit $candidateCommit `
        -Digest $candidateDigest -Ref 'refs/tags/v1.1.0'
    $fixturePlanScript = Join-Path `
        $fixtureOperations `
        'New-SignedRevisionPairPlan.ps1'
    & $fixturePlanScript `
        -CurrentBundleDirectory $currentRoot `
        -CandidateBundleDirectory $candidateRoot `
        -CurrentTrustedPolicyPath $currentTrustedPolicy `
        -CandidateTrustedPolicyPath $candidateTrustedPolicy `
        -TrustedRootPath $trustedRoot `
        -OutputPath $outputPath |
        Out-Null

    $plan = Get-Content -LiteralPath $outputPath -Raw |
        ConvertFrom-Json -Depth 10
    if ($plan.rollback.sourceCommit -ne $currentCommit -or
        $plan.candidate.sourceCommit -ne $candidateCommit) {
        throw 'The signed revision-pair plan did not preserve source.commit identities.'
    }
    $currentPolicyHash = (Get-FileHash -LiteralPath $currentTrustedPolicy `
        -Algorithm SHA256).Hash.ToLowerInvariant()
    $candidatePolicyHash = (Get-FileHash -LiteralPath $candidateTrustedPolicy `
        -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($plan.rollback.trustedPolicySha256 -ne $currentPolicyHash -or
        $plan.candidate.trustedPolicySha256 -ne $candidatePolicyHash) {
        throw 'The signed revision-pair plan did not preserve per-revision policy identity.'
    }

    Remove-Item -LiteralPath $outputPath -Force
    Write-Evidence -Root $candidateRoot -Commit $currentCommit `
        -Digest $candidateDigest -Ref 'refs/tags/v1.1.0'
    try {
        & $fixturePlanScript `
            -CurrentBundleDirectory $currentRoot `
            -CandidateBundleDirectory $candidateRoot `
            -CurrentTrustedPolicyPath $currentTrustedPolicy `
            -CandidateTrustedPolicyPath $candidateTrustedPolicy `
            -TrustedRootPath $trustedRoot `
            -OutputPath $outputPath
        throw 'A signed revision pair with the same source commit was accepted.'
    }
    catch {
        if ($_.Exception.Message -eq
            'A signed revision pair with the same source commit was accepted.') {
            throw
        }
        if ($_.Exception.Message -notlike
            '*two distinct verified source commits*') {
            throw
        }
    }

    Remove-Item -LiteralPath $outputPath -Force -ErrorAction SilentlyContinue
    [ordered]@{
        source = [ordered]@{
            revision = $candidateCommit
            ref = 'refs/tags/v1.1.0'
        }
        image = [ordered]@{
            digest = $candidateDigest
            immutableReference = "andreja@$candidateDigest"
        }
    } | ConvertTo-Json -Depth 8 |
        Set-Content -LiteralPath (Join-Path $candidateRoot 'evidence.json') `
            -Encoding utf8NoBOM
    try {
        & $fixturePlanScript `
            -CurrentBundleDirectory $currentRoot `
            -CandidateBundleDirectory $candidateRoot `
            -CurrentTrustedPolicyPath $currentTrustedPolicy `
            -CandidateTrustedPolicyPath $candidateTrustedPolicy `
            -TrustedRootPath $trustedRoot `
            -OutputPath $outputPath
        throw 'A source.revision-only evidence manifest was accepted.'
    }
    catch {
        if ($_.Exception.Message -eq
            'A source.revision-only evidence manifest was accepted.') {
            throw
        }
        if ($_.Exception.Message -notlike '*incomplete immutable identity metadata*') {
            throw
        }
    }

    Write-Host 'Signed revision-pair source.commit, syntax, and non-mutating boundary tests passed.'
}
finally {
    Remove-Item -LiteralPath $workspace -Recurse -Force -ErrorAction SilentlyContinue
}

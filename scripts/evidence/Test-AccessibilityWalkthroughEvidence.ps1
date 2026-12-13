[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$scriptPath = Join-Path $PSScriptRoot 'New-AccessibilityWalkthroughEvidence.ps1'
$workspace = Join-Path $PSScriptRoot `
    "andreja-accessibility-test-$([guid]::NewGuid().ToString('N'))"

function Copy-Fixture([object] $Fixture) {
    return $Fixture |
        ConvertTo-Json -Depth 20 |
        ConvertFrom-Json -Depth 20
}

function Assert-RejectedInput(
    [object] $Fixture,
    [string] $Name,
    [string] $ExpectedMessage) {
    $caseInputPath = Join-Path $workspace "$Name-input.json"
    $caseOutputPath = Join-Path $workspace "$Name-evidence.json"
    $Fixture | ConvertTo-Json -Depth 20 |
        Set-Content -LiteralPath $caseInputPath -Encoding utf8NoBOM

    try {
        & $scriptPath `
            -InputPath $caseInputPath `
            -OutputPath $caseOutputPath |
            Out-Null
        throw 'The invalid input was accepted.'
    }
    catch {
        if ($_.Exception.Message -eq 'The invalid input was accepted.') {
            throw
        }
        if ($_.Exception.Message -notlike "*$ExpectedMessage*") {
            throw
        }
    }

    if (Test-Path -LiteralPath $caseOutputPath) {
        throw "Rejected input '$Name' produced an evidence artifact."
    }
}

try {
    [IO.Directory]::CreateDirectory($workspace) | Out-Null
    $inputPath = Join-Path $workspace 'input.json'
    $outputPath = Join-Path $workspace 'evidence.json'
    $checks = [ordered]@{}
    foreach ($name in @(
            'landmarksAndHeadings',
            'controlNamesAndRoles',
            'keyboardOrderAndFocus',
            'proposalFocus',
            'statusAnnouncements',
            'providerFailureAnnouncement',
            'passkeySignIn',
            'reconnect',
            'phoneViewport',
            'tabletViewport',
            'desktopViewport',
            'syntheticDataReview')) {
        $checks[$name] = [ordered]@{
            passed = $true
            notes = 'Synthetic contract fixture.'
        }
    }
    $fixture = [ordered]@{
        schema = 'andreja-accessibility-walkthrough-input-v1'
        sourceCommit = '1' * 40
        appImage = "andreja@sha256:$('a' * 64)"
        reviewedAtUtc = '2026-12-12T20:00:00Z'
        reviewer = 'Synthetic Human Reviewer'
        humanReviewAttested = $true
        browser = 'Synthetic Edge fixture'
        assistiveTechnology = [ordered]@{
            name = 'Synthetic screen reader'
            version = '1.0'
        }
        syntheticData = $true
        externalProviderUsed = $false
        checks = $checks
        limitations = @('Contract test only; synthetic human evidence.')
    }
    $fixture | ConvertTo-Json -Depth 20 |
        Set-Content -LiteralPath $inputPath -Encoding utf8NoBOM

    & $scriptPath -InputPath $inputPath -OutputPath $outputPath | Out-Null
    $evidence = Get-Content -LiteralPath $outputPath -Raw |
        ConvertFrom-Json -Depth 20
    if ($evidence.status -ne 'passed' -or
        @($evidence.checks.PSObject.Properties).Count -ne 12 -or
        $evidence.syntheticData -ne $true -or
        $evidence.reviewer -ne $fixture.reviewer -or
        $evidence.humanReviewAttested -ne $true) {
        throw "The normalized accessibility evidence differs from the reviewed input: $(
            $evidence | ConvertTo-Json -Depth 20 -Compress)"
    }

    $blockedInput = Copy-Fixture $fixture
    $blockedInput.checks.providerFailureAnnouncement.passed = $false
    $blockedInput.checks.providerFailureAnnouncement.notes =
        'Synthetic blocked result preserved for evidence.'
    $blockedInput.humanReviewAttested = $false
    $blockedInputPath = Join-Path $workspace 'blocked-input.json'
    $blockedOutputPath = Join-Path $workspace 'blocked-evidence.json'
    $blockedInput | ConvertTo-Json -Depth 20 |
        Set-Content -LiteralPath $blockedInputPath -Encoding utf8NoBOM
    & $scriptPath `
        -InputPath $blockedInputPath `
        -OutputPath $blockedOutputPath |
        Out-Null
    $blocked = Get-Content -LiteralPath $blockedOutputPath -Raw |
        ConvertFrom-Json -Depth 20
    if ($blocked.status -ne 'blocked' -or
        $blocked.reviewer -ne $fixture.reviewer -or
        $blocked.humanReviewAttested -ne $false) {
        throw 'Failed human evidence or its attribution was not preserved truthfully.'
    }

    foreach ($case in @(
            @{ Name = 'synthetic-singleton-array'; Property = 'syntheticData'; Value = @($false) },
            @{ Name = 'synthetic-empty-array'; Property = 'syntheticData'; Value = @() },
            @{ Name = 'external-singleton-array'; Property = 'externalProviderUsed'; Value = @($false) },
            @{ Name = 'external-empty-array'; Property = 'externalProviderUsed'; Value = @() })) {
        $invalid = Copy-Fixture $fixture
        $invalid.($case.Property) = $case.Value
        Assert-RejectedInput `
            -Fixture $invalid `
            -Name $case.Name `
            -ExpectedMessage 'must be scalar Booleans'
    }

    $unattributed = Copy-Fixture $fixture
    $unattributed.reviewer = '   '
    Assert-RejectedInput `
        -Fixture $unattributed `
        -Name 'missing-reviewer' `
        -ExpectedMessage 'human reviewer attribution is required'

    $unattested = Copy-Fixture $fixture
    $unattested.humanReviewAttested = $false
    $unattestedInputPath = Join-Path $workspace 'unattested-input.json'
    $unattestedOutputPath = Join-Path $workspace 'unattested-evidence.json'
    $unattested | ConvertTo-Json -Depth 20 |
        Set-Content -LiteralPath $unattestedInputPath -Encoding utf8NoBOM
    & $scriptPath `
        -InputPath $unattestedInputPath `
        -OutputPath $unattestedOutputPath |
        Out-Null
    $unattestedEvidence = Get-Content -LiteralPath $unattestedOutputPath -Raw |
        ConvertFrom-Json -Depth 20
    if ($unattestedEvidence.status -ne 'blocked' -or
        $unattestedEvidence.humanReviewAttested -ne $false) {
        throw 'Passed checks without human-review attestation were not preserved as blocked.'
    }

    $arrayAttestation = Copy-Fixture $fixture
    $arrayAttestation.humanReviewAttested = @($true)
    Assert-RejectedInput `
        -Fixture $arrayAttestation `
        -Name 'array-attestation' `
        -ExpectedMessage 'humanReviewAttested must be a scalar Boolean'

    $sha256Commit = Copy-Fixture $fixture
    $sha256Commit.sourceCommit = '2' * 64
    $sha256CommitInputPath = Join-Path $workspace 'sha256-commit-input.json'
    $sha256CommitOutputPath = Join-Path $workspace 'sha256-commit-evidence.json'
    $sha256Commit | ConvertTo-Json -Depth 20 |
        Set-Content -LiteralPath $sha256CommitInputPath -Encoding utf8NoBOM
    & $scriptPath `
        -InputPath $sha256CommitInputPath `
        -OutputPath $sha256CommitOutputPath |
        Out-Null
    if (-not (Test-Path -LiteralPath $sha256CommitOutputPath -PathType Leaf)) {
        throw 'A 64-character source commit was rejected.'
    }

    foreach ($invalidCommit in @(
            [pscustomobject]@{ Name = 'commit-39'; Value = '1' * 39 },
            [pscustomobject]@{ Name = 'commit-41'; Value = '1' * 41 },
            [pscustomobject]@{ Name = 'commit-63'; Value = '1' * 63 },
            [pscustomobject]@{ Name = 'commit-65'; Value = '1' * 65 },
            [pscustomobject]@{ Name = 'commit-uppercase'; Value = 'A' * 40 })) {
        $invalid = Copy-Fixture $fixture
        $invalid.sourceCommit = $invalidCommit.Value
        Assert-RejectedInput `
            -Fixture $invalid `
            -Name $invalidCommit.Name `
            -ExpectedMessage 'full source commit is required'
    }

    foreach ($invalidImage in @(
            [pscustomobject]@{
                Name = 'image-missing-digest'
                Value = 'andreja'
            },
            [pscustomobject]@{
                Name = 'image-uppercase-algorithm'
                Value = "andreja@SHA256:$('a' * 64)"
            },
            [pscustomobject]@{
                Name = 'image-uppercase-digest'
                Value = "andreja@sha256:$('A' * 64)"
            },
            [pscustomobject]@{
                Name = 'image-short-digest'
                Value = "andreja@sha256:$('a' * 63)"
            },
            [pscustomobject]@{
                Name = 'image-long-digest'
                Value = "andreja@sha256:$('a' * 65)"
            })) {
        $invalid = Copy-Fixture $fixture
        $invalid.appImage = $invalidImage.Value
        Assert-RejectedInput `
            -Fixture $invalid `
            -Name $invalidImage.Name `
            -ExpectedMessage 'immutable application image reference is required'
    }

    try {
        & $scriptPath -InputPath $inputPath -OutputPath $outputPath
        throw 'The existing evidence file was overwritten.'
    }
    catch {
        if ($_.Exception.Message -eq 'The existing evidence file was overwritten.') {
            throw
        }
        if ($_.Exception.Message -notlike '*refusing to overwrite*') {
            throw
        }
    }

    Write-Host 'Accessibility walkthrough normalization, attribution, and blocked-evidence tests passed.'
}
finally {
    Remove-Item -LiteralPath $workspace -Recurse -Force -ErrorAction SilentlyContinue
}

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$scriptPath = Join-Path $PSScriptRoot 'New-AccessibilityWalkthroughEvidence.ps1'
$workspace = Join-Path $PSScriptRoot `
    "andreja-accessibility-test-$([guid]::NewGuid().ToString('N'))"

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
    [ordered]@{
        schema = 'andreja-accessibility-walkthrough-input-v1'
        sourceCommit = '1' * 40
        appImage = "andreja@sha256:$('a' * 64)"
        reviewedAtUtc = '2026-12-12T20:00:00Z'
        browser = 'Synthetic Edge fixture'
        assistiveTechnology = [ordered]@{
            name = 'Synthetic screen reader'
            version = '1.0'
        }
        syntheticData = $true
        externalProviderUsed = $false
        checks = $checks
        limitations = @('Contract test only; no human assistive-technology claim.')
    } | ConvertTo-Json -Depth 20 |
        Set-Content -LiteralPath $inputPath -Encoding utf8NoBOM

    & $scriptPath -InputPath $inputPath -OutputPath $outputPath | Out-Null
    $evidence = Get-Content -LiteralPath $outputPath -Raw |
        ConvertFrom-Json -Depth 20
    if ($evidence.status -ne 'passed' -or
        @($evidence.checks.PSObject.Properties).Count -ne 12 -or
        $evidence.syntheticData -ne $true) {
        throw "The normalized accessibility evidence differs from the reviewed input: $(
            $evidence | ConvertTo-Json -Depth 20 -Compress)"
    }

    $blockedInput = Get-Content -LiteralPath $inputPath -Raw |
        ConvertFrom-Json -Depth 20
    $blockedInput.checks.providerFailureAnnouncement.passed = $false
    $blockedInput.checks.providerFailureAnnouncement.notes =
        'Synthetic blocked result preserved for evidence.'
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
    if ($blocked.status -ne 'blocked') {
        throw 'A failed human walkthrough was not preserved as blocked evidence.'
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

    Write-Host 'Accessibility walkthrough normalization and blocked-evidence tests passed.'
}
finally {
    Remove-Item -LiteralPath $workspace -Recurse -Force -ErrorAction SilentlyContinue
}

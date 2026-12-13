[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $InputPath,

    [Parameter(Mandatory)]
    [string] $OutputPath
)

$ErrorActionPreference = 'Stop'

$resolvedInput = (Resolve-Path -LiteralPath $InputPath).Path
$resolvedOutput = [IO.Path]::GetFullPath($OutputPath)
if (Test-Path -LiteralPath $resolvedOutput) {
    throw 'Accessibility walkthrough evidence already exists; refusing to overwrite it.'
}

$input = Get-Content -LiteralPath $resolvedInput -Raw |
    ConvertFrom-Json -Depth 20
if ($input.schema -ne 'andreja-accessibility-walkthrough-input-v1') {
    throw 'The accessibility walkthrough input schema is invalid.'
}
if ($input.syntheticData -isnot [bool] -or
    $input.externalProviderUsed -isnot [bool]) {
    throw 'syntheticData and externalProviderUsed must be scalar Booleans.'
}
if ($input.syntheticData -ne $true -or $input.externalProviderUsed -ne $false) {
    throw 'The walkthrough must use synthetic data and no external provider.'
}
if ($input.reviewer -isnot [string] -or
    [string]::IsNullOrWhiteSpace($input.reviewer)) {
    throw 'A human reviewer attribution is required.'
}
if ($input.humanReviewAttested -isnot [bool]) {
    throw 'humanReviewAttested must be a scalar Boolean.'
}
if ([string]::IsNullOrWhiteSpace($input.sourceCommit) -or
    $input.sourceCommit -cnotmatch '^(?:[0-9a-f]{40}|[0-9a-f]{64})$') {
    throw 'A full source commit is required.'
}
if ([string]::IsNullOrWhiteSpace($input.appImage) -or
    $input.appImage -cnotmatch '^[^\s@]+@sha256:[0-9a-f]{64}$') {
    throw 'An immutable application image reference is required.'
}
if ([string]::IsNullOrWhiteSpace($input.browser) -or
    [string]::IsNullOrWhiteSpace($input.assistiveTechnology.name) -or
    [string]::IsNullOrWhiteSpace($input.assistiveTechnology.version)) {
    throw 'Browser and assistive-technology identity are required.'
}

$reviewedAt = [DateTimeOffset]::MinValue
if (-not [DateTimeOffset]::TryParse(
        [string] $input.reviewedAtUtc,
        [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::AssumeUniversal,
        [ref] $reviewedAt)) {
    throw 'reviewedAtUtc must be a valid timestamp.'
}

$requiredChecks = @(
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
    'syntheticDataReview'
)
$checkNames = @($input.checks.PSObject.Properties.Name)
if ((Compare-Object ($requiredChecks | Sort-Object) ($checkNames | Sort-Object) -SyncWindow 0)) {
    throw 'The walkthrough check inventory is incomplete or has unknown checks.'
}

$normalizedChecks = [ordered]@{}
$allPassed = $true
foreach ($name in $requiredChecks) {
    $check = $input.checks.$name
    if ($check.PSObject.Properties.Name -notcontains 'passed' -or
        $check.passed -isnot [bool] -or
        [string]::IsNullOrWhiteSpace($check.notes)) {
        throw "Walkthrough check '$name' needs a Boolean result and notes."
    }
    $normalizedChecks[$name] = [ordered]@{
        passed = $check.passed
        notes = [string] $check.notes
    }
    $allPassed = $allPassed -and $check.passed
}

$outputDirectory = Split-Path -Parent $resolvedOutput
if ($outputDirectory) {
    [IO.Directory]::CreateDirectory($outputDirectory) | Out-Null
}

[ordered]@{
    schema = 'andreja-accessibility-walkthrough-v1'
    createdAtUtc = [DateTimeOffset]::UtcNow.ToString('O')
    status = if ($allPassed -and $input.humanReviewAttested) { 'passed' } else { 'blocked' }
    approval = 'evidence-only; this record does not claim release or accessibility certification'
    sourceCommit = $input.sourceCommit
    appImage = $input.appImage
    reviewedAtUtc = $reviewedAt.ToUniversalTime().ToString('O')
    reviewer = $input.reviewer
    humanReviewAttested = $input.humanReviewAttested
    browser = $input.browser
    assistiveTechnology = [ordered]@{
        name = $input.assistiveTechnology.name
        version = $input.assistiveTechnology.version
    }
    syntheticData = $true
    externalProviderUsed = $false
    checks = $normalizedChecks
    limitations = @($input.limitations | ForEach-Object { [string] $_ })
    inputSha256 = (Get-FileHash -LiteralPath $resolvedInput `
        -Algorithm SHA256).Hash.ToLowerInvariant()
} | ConvertTo-Json -Depth 20 |
    Set-Content -LiteralPath $resolvedOutput -Encoding utf8NoBOM

Write-Output $resolvedOutput

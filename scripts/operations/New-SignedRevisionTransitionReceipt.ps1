[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $PairPlanPath,

    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $BaselineEvidencePath,

    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $UpgradeEvidencePath,

    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $RollbackEvidencePath,

    [Parameter(Mandatory)]
    [string] $OutputPath
)

$ErrorActionPreference = 'Stop'

function Read-Json {
    param([Parameter(Mandatory)][string] $Path)

    return Get-Content -LiteralPath (Resolve-Path -LiteralPath $Path) -Raw |
        ConvertFrom-Json -Depth 50
}

function Get-ExactProperty {
    param(
        [Parameter(Mandatory)] $InputObject,
        [Parameter(Mandatory)][string] $Name,
        [Parameter(Mandatory)][string] $Label
    )

    $matches = @(
        $InputObject.PSObject.Properties |
            Where-Object { $_.Name -ceq $Name }
    )
    if ($matches.Count -ne 1) {
        throw "The $Label '$Name' property is missing or duplicated."
    }

    return $matches[0]
}

function Assert-PlanRevision {
    param(
        [Parameter(Mandatory)] $Revision,
        [Parameter(Mandatory)][string] $Label
    )

    if ($Revision -isnot [pscustomobject]) {
        throw "The $Label signed revision must be an object."
    }

    $sourceRef = (Get-ExactProperty -InputObject $Revision `
            -Name 'sourceRef' -Label "$Label signed revision").Value
    $sourceCommit = (Get-ExactProperty -InputObject $Revision `
            -Name 'sourceCommit' -Label "$Label signed revision").Value
    $imageDigest = (Get-ExactProperty -InputObject $Revision `
            -Name 'imageDigest' -Label "$Label signed revision").Value
    if ($sourceRef -isnot [string] -or
        $sourceCommit -isnot [string] -or
        $imageDigest -isnot [string]) {
        throw "The $Label signed revision identity fields must be strings."
    }
    if ($sourceRef -cnotmatch '^refs/tags/v[0-9]' -or
        $sourceCommit -cnotmatch '^(?:[0-9a-f]{40}|[0-9a-f]{64})$' -or
        $imageDigest -cnotmatch '^sha256:[0-9a-f]{64}$') {
        throw "The $Label signed revision has incomplete immutable identity metadata."
    }
}

function Assert-Revision {
    param(
        [Parameter(Mandatory)] $Actual,
        [Parameter(Mandatory)] $Expected,
        [Parameter(Mandatory)][string] $Label
    )

    if ($Actual -isnot [pscustomobject]) {
        throw "The $Label revision must be an object."
    }

    $actualValues = @{}
    foreach ($field in @('sourceCommit', 'sourceRef', 'imageDigest')) {
        $actualProperty = Get-ExactProperty -InputObject $Actual `
            -Name $field -Label "$Label revision"
        if ($actualProperty.Value -isnot [string]) {
            throw "The $Label revision identity fields must be strings."
        }
        $actualValues[$field] = $actualProperty.Value
    }
    if ($actualValues.sourceRef -notmatch '^refs/tags/v[0-9]' -or
        $actualValues.sourceCommit -cnotmatch '^(?:[0-9a-f]{40}|[0-9a-f]{64})$' -or
        $actualValues.imageDigest -notmatch '^sha256:[0-9a-f]{64}$') {
        throw "The $Label revision has incomplete immutable identity metadata."
    }

    foreach ($field in @('sourceCommit', 'sourceRef', 'imageDigest')) {
        $expectedProperty = Get-ExactProperty -InputObject $Expected `
            -Name $field -Label 'signed pair plan revision'
        if (-not [string]::Equals(
                $actualValues[$field],
                $expectedProperty.Value,
                [StringComparison]::Ordinal)) {
            throw "The $Label revision does not match the signed pair plan."
        }
    }
}

function Test-JsonEquivalent {
    param(
        [AllowNull()] $Actual,
        [AllowNull()] $Expected
    )

    $actualIsNull = $null -eq $Actual
    $expectedIsNull = $null -eq $Expected
    if ($actualIsNull -or $expectedIsNull) {
        return $actualIsNull -and $expectedIsNull
    }

    $actualIsObject = $Actual -is [pscustomobject]
    $expectedIsObject = $Expected -is [pscustomobject]
    if ($actualIsObject -or $expectedIsObject) {
        if (-not $actualIsObject -or -not $expectedIsObject) {
            return $false
        }

        $actualProperties = @($Actual.PSObject.Properties)
        $expectedProperties = @($Expected.PSObject.Properties)
        if ($actualProperties.Count -ne $expectedProperties.Count) {
            return $false
        }

        foreach ($actualProperty in $actualProperties) {
            $expectedMatches = @(
                $expectedProperties |
                    Where-Object { $_.Name -ceq $actualProperty.Name }
            )
            if ($expectedMatches.Count -ne 1 -or
                -not (Test-JsonEquivalent `
                    -Actual $actualProperty.Value `
                    -Expected $expectedMatches[0].Value)) {
                return $false
            }
        }

        return $true
    }

    $actualIsArray = $Actual -is [array]
    $expectedIsArray = $Expected -is [array]
    if ($actualIsArray -or $expectedIsArray) {
        if (-not $actualIsArray -or
            -not $expectedIsArray -or
            $Actual.Count -ne $Expected.Count) {
            return $false
        }

        for ($index = 0; $index -lt $Actual.Count; $index++) {
            if (-not (Test-JsonEquivalent `
                    -Actual $Actual[$index] `
                    -Expected $Expected[$index])) {
                return $false
            }
        }

        return $true
    }

    if ($Actual -is [string] -or $Expected -is [string]) {
        if ($Actual -isnot [string] -or $Expected -isnot [string]) {
            return $false
        }
        return [string]::Equals(
            $Actual,
            $Expected,
            [StringComparison]::Ordinal)
    }

    if ($Actual.GetType() -ne $Expected.GetType()) {
        return $false
    }

    return $Actual -ceq $Expected
}

function Assert-ContinuityInventory {
    param([Parameter(Mandatory)] $Evidence, [Parameter(Mandatory)][string] $Label)

    $inventory = $Evidence.continuity
    if ($inventory -isnot [pscustomobject] -or
        $inventory.PSObject.Properties.Name.Count -eq 0) {
        throw "The $Label continuity inventory must be a complete object."
    }

    $countFields = @(
        'passkeyCredentials',
        'tasks',
        'taskAudit',
        'proposalReceipts'
    )
    foreach ($field in $countFields) {
        $property = Get-ExactProperty -InputObject $inventory `
            -Name $field -Label "$Label continuity inventory"
        $value = $property.Value
        if ($value -isnot [long] -and $value -isnot [int]) {
            throw "The $Label continuity inventory '$field' must be an integer."
        }
        if ($value -lt 1) {
            throw "The $Label continuity inventory '$field' must be a positive integer."
        }
    }

    $keyHashProperty = Get-ExactProperty -InputObject $inventory `
        -Name 'dataProtectionKeySha256' -Label "$Label continuity inventory"
    $keyHashes = $keyHashProperty.Value
    if ($keyHashes -isnot [array] -or $keyHashes.Count -lt 1 -or
        @($keyHashes | Where-Object {
            $_ -isnot [string] -or $_ -cnotmatch '^[0-9a-f]{64}$'
        }).Count -ne 0) {
        throw "The $Label continuity inventory must include complete Data Protection key hashes."
    }

    $seenHashes = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::Ordinal)
    foreach ($keyHash in $keyHashes) {
        if (-not $seenHashes.Add($keyHash)) {
            throw "The $Label continuity inventory has duplicate Data Protection key hashes."
        }
    }
}

function ConvertTo-NormalizedContinuityInventory {
    param([Parameter(Mandatory)] $Inventory)

    $normalized = [ordered]@{}
    foreach ($property in $Inventory.PSObject.Properties) {
        $value = $property.Value
        if ($property.Name -ceq 'dataProtectionKeySha256') {
            $value = @($value | Sort-Object)
        }
        $normalized[$property.Name] = $value
    }

    return [pscustomobject] $normalized
}

function Assert-DistinctPlanRevisions {
    param(
        [Parameter(Mandatory)] $Rollback,
        [Parameter(Mandatory)][string] $RollbackLabel,
        [Parameter(Mandatory)] $Candidate,
        [Parameter(Mandatory)][string] $CandidateLabel
    )

    foreach ($field in @('sourceRef', 'sourceCommit', 'imageDigest')) {
        if ([string]::Equals(
                $Rollback.$field,
                $Candidate.$field,
                [StringComparison]::Ordinal)) {
            throw "The $RollbackLabel and $CandidateLabel signed revisions must have distinct $field values."
        }
    }
}

function Assert-TransitionEvidenceMetadata {
    param(
        [Parameter(Mandatory)] $Evidence,
        [Parameter(Mandatory)][string] $Label
    )

    if ($Evidence -isnot [pscustomobject]) {
        throw "The $Label transition evidence must be an object."
    }

    foreach ($field in @('schema', 'status', 'operation')) {
        $property = Get-ExactProperty -InputObject $Evidence `
            -Name $field -Label "$Label transition evidence"
        if ($property.Value -isnot [string]) {
            throw "The $Label transition evidence '$field' must be a scalar string."
        }
    }

    foreach ($field in @('disposable', 'externalProviderUsed')) {
        $property = Get-ExactProperty -InputObject $Evidence `
            -Name $field -Label "$Label transition evidence"
        if ($property.Value -isnot [bool]) {
            throw "The $Label transition evidence '$field' must be a scalar Boolean."
        }
    }
}

function Assert-PassedChecks {
    param([Parameter(Mandatory)] $Evidence, [Parameter(Mandatory)][string] $Label)

    $checksProperty = Get-ExactProperty -InputObject $Evidence `
        -Name 'checks' -Label "$Label transition evidence"
    $checks = $checksProperty.Value
    if ($checks -isnot [pscustomobject]) {
        throw "The $Label transition checks must be an object."
    }

    $requiredChecks = @(
        'readiness',
        'passkeySignIn',
        'taskContinuity',
        'auditContinuity',
        'idempotencyReceipts',
        'dataProtectionKeys'
    )
    foreach ($check in $requiredChecks) {
        $property = Get-ExactProperty -InputObject $checks `
            -Name $check -Label "$Label transition checks"
        if ($property.Value -isnot [bool]) {
            throw "The $Label transition check '$check' must be a scalar Boolean."
        }
    }
    foreach ($check in $requiredChecks) {
        if ($checks.$check -ne $true) {
            throw "The $Label transition check '$check' did not pass."
        }
    }
}

$plan = Read-Json $PairPlanPath
if ($plan -isnot [pscustomobject]) {
    throw 'The signed revision pair plan must be an object.'
}
if ($plan.schema -cne 'andreja-signed-revision-pair-plan-v1') {
    throw 'The signed revision pair plan schema is invalid.'
}

$planRollbackProperty = Get-ExactProperty -InputObject $plan `
    -Name 'rollback' -Label 'signed revision pair plan'
$planCandidateProperty = Get-ExactProperty -InputObject $plan `
    -Name 'candidate' -Label 'signed revision pair plan'
$planRollback = $planRollbackProperty.Value
$planCandidate = $planCandidateProperty.Value
Assert-PlanRevision -Revision $planRollback -Label 'rollback'
Assert-PlanRevision -Revision $planCandidate -Label 'candidate'
Assert-DistinctPlanRevisions `
    -Rollback $planRollback `
    -RollbackLabel 'rollback' `
    -Candidate $planCandidate `
    -CandidateLabel 'candidate'

$resolvedBaseline = (Resolve-Path -LiteralPath $BaselineEvidencePath).Path
$resolvedUpgrade = (Resolve-Path -LiteralPath $UpgradeEvidencePath).Path
$resolvedRollback = (Resolve-Path -LiteralPath $RollbackEvidencePath).Path
$baseline = Read-Json $resolvedBaseline
$upgrade = Read-Json $resolvedUpgrade
$rollback = Read-Json $resolvedRollback
Assert-TransitionEvidenceMetadata -Evidence $baseline -Label 'baseline'
Assert-TransitionEvidenceMetadata -Evidence $upgrade -Label 'upgrade'
Assert-TransitionEvidenceMetadata -Evidence $rollback -Label 'rollback'
foreach ($evidence in @($baseline, $upgrade, $rollback)) {
    if ($evidence.schema -cne 'andreja-compose-transition-evidence-v1' -or
        $evidence.disposable -ne $true -or
        $evidence.externalProviderUsed -ne $false -or
        $evidence.status -cne 'passed') {
        throw 'Every transition input must be passed, disposable, and provider-free evidence.'
    }
}
if ($baseline.operation -cne 'baseline' -or
    $upgrade.operation -cne 'upgrade' -or
    $rollback.operation -cne 'rollback') {
    throw 'Transition evidence operation order is invalid.'
}

Assert-Revision -Actual $baseline.revision -Expected $planRollback -Label 'baseline'
Assert-Revision -Actual $upgrade.revision -Expected $planCandidate -Label 'upgrade'
Assert-Revision -Actual $rollback.revision -Expected $planRollback -Label 'rollback'
Assert-PassedChecks -Evidence $baseline -Label 'baseline'
Assert-PassedChecks -Evidence $upgrade -Label 'upgrade'
Assert-PassedChecks -Evidence $rollback -Label 'rollback'
Assert-ContinuityInventory -Evidence $baseline -Label 'baseline'
Assert-ContinuityInventory -Evidence $upgrade -Label 'upgrade'
Assert-ContinuityInventory -Evidence $rollback -Label 'rollback'

$baselineContinuity = ConvertTo-NormalizedContinuityInventory `
    -Inventory $baseline.continuity
foreach ($inventory in @(
        $upgrade.continuity,
        $rollback.continuity)) {
    $normalizedContinuity = ConvertTo-NormalizedContinuityInventory `
        -Inventory $inventory
    if (-not (Test-JsonEquivalent `
            -Actual $normalizedContinuity `
            -Expected $baselineContinuity)) {
        throw 'Upgrade or rollback continuity inventory differs from the baseline.'
    }
}

$resolvedOutput = [IO.Path]::GetFullPath($OutputPath)
if (Test-Path -LiteralPath $resolvedOutput) {
    throw 'The signed Compose transition receipt already exists; refusing to overwrite it.'
}
$outputDirectory = Split-Path -Parent $resolvedOutput
if ($outputDirectory) {
    [IO.Directory]::CreateDirectory($outputDirectory) | Out-Null
}

[ordered]@{
    schema = 'andreja-signed-compose-transition-v1'
    status = 'verified'
    approval = 'evidence-only; no tag, release, publication, production startup, or M02 exit approval'
    verifiedAtUtc = [DateTimeOffset]::UtcNow.ToString('O')
    pairPlanSha256 = (Get-FileHash -LiteralPath (
        Resolve-Path -LiteralPath $PairPlanPath) -Algorithm SHA256).Hash.ToLowerInvariant()
    baselineEvidenceSha256 = (Get-FileHash -LiteralPath $resolvedBaseline `
        -Algorithm SHA256).Hash.ToLowerInvariant()
    upgradeEvidenceSha256 = (Get-FileHash -LiteralPath $resolvedUpgrade `
        -Algorithm SHA256).Hash.ToLowerInvariant()
    rollbackEvidenceSha256 = (Get-FileHash -LiteralPath $resolvedRollback `
        -Algorithm SHA256).Hash.ToLowerInvariant()
    baseline = $baseline
    upgrade = $upgrade
    rollback = $rollback
} | ConvertTo-Json -Depth 50 |
    Set-Content -LiteralPath $resolvedOutput -Encoding utf8NoBOM

Write-Output $resolvedOutput

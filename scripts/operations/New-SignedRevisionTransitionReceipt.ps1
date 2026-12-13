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

function Assert-Revision {
    param(
        [Parameter(Mandatory)] $Actual,
        [Parameter(Mandatory)] $Expected,
        [Parameter(Mandatory)][string] $Label
    )

    if ($Actual.sourceCommit -ne $Expected.sourceCommit -or
        $Actual.sourceRef -ne $Expected.sourceRef -or
        $Actual.imageDigest -ne $Expected.imageDigest) {
        throw "The $Label revision does not match the signed pair plan."
    }
}

function Assert-PassedChecks {
    param([Parameter(Mandatory)] $Evidence, [Parameter(Mandatory)][string] $Label)

    $requiredChecks = @(
        'readiness',
        'passkeySignIn',
        'taskContinuity',
        'auditContinuity',
        'idempotencyReceipts',
        'dataProtectionKeys'
    )
    foreach ($check in $requiredChecks) {
        if ($Evidence.checks.$check -ne $true) {
            throw "The $Label transition check '$check' did not pass."
        }
    }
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
        $property = $inventory.PSObject.Properties[$field]
        if ($null -eq $property) {
            throw "The $Label continuity inventory is missing '$field'."
        }

        $value = $property.Value
        if ($value -isnot [long] -and $value -isnot [int]) {
            throw "The $Label continuity inventory '$field' must be an integer."
        }
        if ($value -lt 1) {
            throw "The $Label continuity inventory '$field' must be a positive integer."
        }
    }

    $keyHashProperty = $inventory.PSObject.Properties['dataProtectionKeySha256']
    if ($null -eq $keyHashProperty) {
        throw "The $Label continuity inventory is missing 'dataProtectionKeySha256'."
    }
    $keyHashes = $keyHashProperty.Value
    if ($keyHashes -isnot [array] -or $keyHashes.Count -lt 1 -or
        @($keyHashes | Where-Object {
            $_ -isnot [string] -or $_ -notmatch '^[0-9a-f]{64}$'
        }).Count -ne 0) {
        throw "The $Label continuity inventory must include complete Data Protection key hashes."
    }
}

$plan = Read-Json $PairPlanPath
if ($plan.schema -ne 'andreja-signed-revision-pair-plan-v1') {
    throw 'The signed revision pair plan schema is invalid.'
}

$resolvedBaseline = (Resolve-Path -LiteralPath $BaselineEvidencePath).Path
$resolvedUpgrade = (Resolve-Path -LiteralPath $UpgradeEvidencePath).Path
$resolvedRollback = (Resolve-Path -LiteralPath $RollbackEvidencePath).Path
$baseline = Read-Json $resolvedBaseline
$upgrade = Read-Json $resolvedUpgrade
$rollback = Read-Json $resolvedRollback
foreach ($evidence in @($baseline, $upgrade, $rollback)) {
    if ($evidence.schema -ne 'andreja-compose-transition-evidence-v1' -or
        $evidence.disposable -ne $true -or
        $evidence.externalProviderUsed -ne $false -or
        $evidence.status -ne 'passed') {
        throw 'Every transition input must be passed, disposable, and provider-free evidence.'
    }
}
if ($baseline.operation -ne 'baseline' -or
    $upgrade.operation -ne 'upgrade' -or
    $rollback.operation -ne 'rollback') {
    throw 'Transition evidence operation order is invalid.'
}

Assert-Revision -Actual $baseline.revision -Expected $plan.rollback -Label 'baseline'
Assert-Revision -Actual $upgrade.revision -Expected $plan.candidate -Label 'upgrade'
Assert-Revision -Actual $rollback.revision -Expected $plan.rollback -Label 'rollback'
Assert-PassedChecks -Evidence $baseline -Label 'baseline'
Assert-PassedChecks -Evidence $upgrade -Label 'upgrade'
Assert-PassedChecks -Evidence $rollback -Label 'rollback'
Assert-ContinuityInventory -Evidence $baseline -Label 'baseline'
Assert-ContinuityInventory -Evidence $upgrade -Label 'upgrade'
Assert-ContinuityInventory -Evidence $rollback -Label 'rollback'

foreach ($inventory in @(
        $upgrade.continuity,
        $rollback.continuity)) {
    if (($inventory | ConvertTo-Json -Depth 20 -Compress) -cne
        ($baseline.continuity | ConvertTo-Json -Depth 20 -Compress)) {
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

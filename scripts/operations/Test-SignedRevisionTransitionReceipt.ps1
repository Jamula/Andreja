[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$scriptPath = Join-Path $PSScriptRoot 'New-SignedRevisionTransitionReceipt.ps1'
$workspace = Join-Path $PSScriptRoot `
    "andreja-transition-receipt-test-$([guid]::NewGuid().ToString('N'))"

try {
    [IO.Directory]::CreateDirectory($workspace) | Out-Null
    $currentCommit = '1' * 40
    $candidateCommit = '2' * 40
    $currentDigest = "sha256:$('a' * 64)"
    $candidateDigest = "sha256:$('b' * 64)"
    $continuity = [ordered]@{
        passkeyCredentials = 1
        tasks = 1
        taskAudit = 3
        proposalReceipts = 1
        dataProtectionKeySha256 = @('c' * 64)
    }
    $planPath = Join-Path $workspace 'pair-plan.json'
    [ordered]@{
        schema = 'andreja-signed-revision-pair-plan-v1'
        rollback = [ordered]@{
            sourceRef = 'refs/tags/v0.1.0-alpha.1'
            sourceCommit = $currentCommit
            imageDigest = $currentDigest
        }
        candidate = [ordered]@{
            sourceRef = 'refs/tags/v0.1.0-alpha.2'
            sourceCommit = $candidateCommit
            imageDigest = $candidateDigest
        }
    } | ConvertTo-Json -Depth 20 |
        Set-Content -LiteralPath $planPath -Encoding utf8NoBOM

    function New-TransitionEvidence {
        param(
            [Parameter(Mandatory)][string] $Path,
            [Parameter(Mandatory)][string] $Operation,
            [Parameter(Mandatory)][string] $Commit,
            [Parameter(Mandatory)][string] $Ref,
            [Parameter(Mandatory)][string] $Digest
        )

        [ordered]@{
            schema = 'andreja-compose-transition-evidence-v1'
            status = 'passed'
            disposable = $true
            externalProviderUsed = $false
            operation = $Operation
            revision = [ordered]@{
                sourceRef = $Ref
                sourceCommit = $Commit
                imageDigest = $Digest
            }
            checks = [ordered]@{
                readiness = $true
                passkeySignIn = $true
                taskContinuity = $true
                auditContinuity = $true
                idempotencyReceipts = $true
                dataProtectionKeys = $true
            }
            continuity = $continuity
        } | ConvertTo-Json -Depth 20 |
            Set-Content -LiteralPath $Path -Encoding utf8NoBOM
    }

    $baselinePath = Join-Path $workspace 'baseline.json'
    $upgradePath = Join-Path $workspace 'upgrade.json'
    $rollbackPath = Join-Path $workspace 'rollback.json'
    New-TransitionEvidence -Path $baselinePath -Operation 'baseline' `
        -Commit $currentCommit -Ref 'refs/tags/v0.1.0-alpha.1' -Digest $currentDigest
    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    New-TransitionEvidence -Path $rollbackPath -Operation 'rollback' `
        -Commit $currentCommit -Ref 'refs/tags/v0.1.0-alpha.1' -Digest $currentDigest

    $outputPath = Join-Path $workspace 'receipt.json'
    & $scriptPath `
        -PairPlanPath $planPath `
        -BaselineEvidencePath $baselinePath `
        -UpgradeEvidencePath $upgradePath `
        -RollbackEvidencePath $rollbackPath `
        -OutputPath $outputPath |
        Out-Null
    $receipt = Get-Content -LiteralPath $outputPath -Raw |
        ConvertFrom-Json -Depth 20
    if ($receipt.status -ne 'verified' -or
        $receipt.rollback.revision.sourceCommit -ne $currentCommit) {
        throw 'The signed transition receipt did not preserve the verified revision identity.'
    }

    $blockedPath = Join-Path $workspace 'blocked-receipt.json'
    $blocked = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $blocked.checks.dataProtectionKeys = $false
    $blocked | ConvertTo-Json -Depth 20 |
        Set-Content -LiteralPath $upgradePath -Encoding utf8NoBOM
    try {
        & $scriptPath `
            -PairPlanPath $planPath `
            -BaselineEvidencePath $baselinePath `
            -UpgradeEvidencePath $upgradePath `
            -RollbackEvidencePath $rollbackPath `
            -OutputPath $blockedPath
        throw 'An incomplete signed transition was accepted.'
    }
    catch {
        if ($_.Exception.Message -eq 'An incomplete signed transition was accepted.') {
            throw
        }
        if ($_.Exception.Message -notlike "*check 'dataProtectionKeys' did not pass*") {
            throw
        }
    }

    function Assert-TransitionRejected {
        param(
            [Parameter(Mandatory)] $Evidence,
            [Parameter(Mandatory)][string] $OutputName,
            [Parameter(Mandatory)][string] $ExpectedMessage
        )

        $Evidence | ConvertTo-Json -Depth 20 |
            Set-Content -LiteralPath $upgradePath -Encoding utf8NoBOM
        $rejectedPath = Join-Path $workspace $OutputName
        try {
            & $scriptPath `
                -PairPlanPath $planPath `
                -BaselineEvidencePath $baselinePath `
                -UpgradeEvidencePath $upgradePath `
                -RollbackEvidencePath $rollbackPath `
                -OutputPath $rejectedPath
            throw 'An invalid continuity inventory was accepted.'
        }
        catch {
            if ($_.Exception.Message -eq 'An invalid continuity inventory was accepted.') {
                throw
            }
            if ($_.Exception.Message -notlike $ExpectedMessage) {
                throw
            }
        }
    }

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    $missingInventory = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $missingInventory.PSObject.Properties.Remove('continuity')
    Assert-TransitionRejected -Evidence $missingInventory `
        -OutputName 'missing-inventory-receipt.json' `
        -ExpectedMessage '*continuity inventory must be a complete object*'

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    $emptyInventory = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $emptyInventory.continuity = [pscustomobject]@{}
    Assert-TransitionRejected -Evidence $emptyInventory `
        -OutputName 'empty-inventory-receipt.json' `
        -ExpectedMessage '*continuity inventory must be a complete object*'

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    $invalidCount = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $invalidCount.continuity.tasks = '1'
    Assert-TransitionRejected -Evidence $invalidCount `
        -OutputName 'invalid-count-receipt.json' `
        -ExpectedMessage "*continuity inventory 'tasks' must be an integer*"

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    $invalidKeyHashes = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $invalidKeyHashes.continuity.dataProtectionKeySha256 = 'c' * 64
    Assert-TransitionRejected -Evidence $invalidKeyHashes `
        -OutputName 'invalid-key-hashes-receipt.json' `
        -ExpectedMessage '*continuity inventory must include complete Data Protection key hashes*'

    Write-Host 'Signed Compose transition identity and continuity receipt tests passed.'
}
finally {
    Remove-Item -LiteralPath $workspace -Recurse -Force -ErrorAction SilentlyContinue
}

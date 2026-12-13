[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$scriptPath = Join-Path $PSScriptRoot 'New-SignedRevisionTransitionReceipt.ps1'
$workspace = Join-Path $PSScriptRoot `
    "andreja-transition-receipt-test-$([guid]::NewGuid().ToString('N'))"

try {
    [IO.Directory]::CreateDirectory($workspace) | Out-Null
    $currentCommit = '1' * 40
    $candidateCommit = 'a' * 40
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
    $validPlanJson = Get-Content -LiteralPath $planPath -Raw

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

    $sha256Plan = $validPlanJson | ConvertFrom-Json -Depth 20
    $sha256Plan.candidate.sourceCommit = 'b' * 64
    $sha256Plan | ConvertTo-Json -Depth 20 |
        Set-Content -LiteralPath $planPath -Encoding utf8NoBOM
    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit ('b' * 64) `
        -Ref 'refs/tags/v0.1.0-alpha.2' `
        -Digest $candidateDigest
    $sha256OutputPath = Join-Path $workspace 'sha256-commit-receipt.json'
    & $scriptPath `
        -PairPlanPath $planPath `
        -BaselineEvidencePath $baselinePath `
        -UpgradeEvidencePath $upgradePath `
        -RollbackEvidencePath $rollbackPath `
        -OutputPath $sha256OutputPath |
        Out-Null
    if (-not (Test-Path -LiteralPath $sha256OutputPath -PathType Leaf)) {
        throw 'A 64-character signed revision source commit was rejected.'
    }
    $validPlanJson | Set-Content -LiteralPath $planPath -Encoding utf8NoBOM
    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit `
        -Ref 'refs/tags/v0.1.0-alpha.2' `
        -Digest $candidateDigest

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

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest

    function Assert-TransitionRejected {
        param(
            [Parameter(Mandatory)] $Evidence,
            [Parameter(Mandatory)][string] $OutputName,
            [Parameter(Mandatory)][string] $ExpectedMessage,
            [string] $EvidencePath = $upgradePath
        )

        $originalEvidence = Get-Content -LiteralPath $EvidencePath -Raw
        $Evidence | ConvertTo-Json -Depth 20 |
            Set-Content -LiteralPath $EvidencePath -Encoding utf8NoBOM
        $rejectedPath = Join-Path $workspace $OutputName
        try {
            try {
                & $scriptPath `
                    -PairPlanPath $planPath `
                    -BaselineEvidencePath $baselinePath `
                    -UpgradeEvidencePath $upgradePath `
                    -RollbackEvidencePath $rollbackPath `
                    -OutputPath $rejectedPath
                throw 'An invalid transition input was accepted.'
            }
            catch {
                if ($_.Exception.Message -eq
                    'An invalid transition input was accepted.') {
                    throw
                }
                if ($_.Exception.Message -notlike $ExpectedMessage) {
                    throw
                }
            }
        }
        finally {
            $originalEvidence |
                Set-Content -LiteralPath $EvidencePath -Encoding utf8NoBOM
        }
    }

    function Assert-PlanRejected {
        param(
            [Parameter(Mandatory)] $Plan,
            [Parameter(Mandatory)][string] $OutputName,
            [Parameter(Mandatory)][string] $ExpectedMessage
        )

        $Plan | ConvertTo-Json -Depth 20 |
            Set-Content -LiteralPath $planPath -Encoding utf8NoBOM
        $rejectedPath = Join-Path $workspace $OutputName
        try {
            & $scriptPath `
                -PairPlanPath $planPath `
                -BaselineEvidencePath $baselinePath `
                -UpgradeEvidencePath $upgradePath `
                -RollbackEvidencePath $rollbackPath `
                -OutputPath $rejectedPath
            throw 'An invalid signed revision pair plan was accepted.'
        }
        catch {
            if ($_.Exception.Message -eq
                'An invalid signed revision pair plan was accepted.') {
                throw
            }
            if ($_.Exception.Message -notlike $ExpectedMessage) {
                throw
            }
        }
    }

    foreach ($revisionName in @('rollback', 'candidate')) {
        foreach ($field in @('sourceRef', 'sourceCommit', 'imageDigest')) {
            $incompletePlan = $validPlanJson | ConvertFrom-Json -Depth 20
            $incompletePlan.$revisionName.PSObject.Properties.Remove($field)
            Assert-PlanRejected -Plan $incompletePlan `
                -OutputName "incomplete-$revisionName-$field.json" `
                -ExpectedMessage "*$revisionName signed revision '$field' property is missing or duplicated*"
        }
    }

    foreach ($invalidIdentity in @(
            [pscustomobject]@{
                Field = 'sourceRef'
                Value = 'refs/heads/main'
            },
            [pscustomobject]@{
                Field = 'sourceCommit'
                Value = 'not-a-commit'
            },
            [pscustomobject]@{
                Field = 'sourceCommit'
                Value = '1' * 41
            },
            [pscustomobject]@{
                Field = 'sourceCommit'
                Value = '1' * 63
            },
            [pscustomobject]@{
                Field = 'sourceCommit'
                Value = '1' * 65
            },
            [pscustomobject]@{
                Field = 'sourceCommit'
                Value = 'A' * 40
            },
            [pscustomobject]@{
                Field = 'imageDigest'
                Value = 'sha256:not-a-digest'
            })) {
        $incompletePlan = $validPlanJson | ConvertFrom-Json -Depth 20
        $incompletePlan.candidate.($invalidIdentity.Field) = $invalidIdentity.Value
        Assert-PlanRejected -Plan $incompletePlan `
            -OutputName "malformed-$($invalidIdentity.Field).json" `
            -ExpectedMessage '*candidate signed revision has incomplete immutable identity metadata*'
    }

    $invalidPlanType = $validPlanJson | ConvertFrom-Json -Depth 20
    $invalidPlanType.rollback.sourceCommit = 123
    Assert-PlanRejected -Plan $invalidPlanType `
        -OutputName 'invalid-plan-identity-type.json' `
        -ExpectedMessage '*rollback signed revision identity fields must be strings*'

    foreach ($field in @('sourceRef', 'sourceCommit', 'imageDigest')) {
        $duplicatePlan = $validPlanJson | ConvertFrom-Json -Depth 20
        $duplicatePlan.candidate.$field = $duplicatePlan.rollback.$field
        Assert-PlanRejected -Plan $duplicatePlan `
            -OutputName "duplicate-plan-$field.json" `
            -ExpectedMessage "*must have distinct $field values*"
    }

    $validPlanJson | Set-Content -LiteralPath $planPath -Encoding utf8NoBOM

    foreach ($identityCase in @(
            [pscustomobject]@{
                Field = 'sourceRef'
                Value = 'REFS/TAGS/v0.1.0-alpha.2'
            },
            [pscustomobject]@{
                Field = 'sourceCommit'
                Value = $candidateCommit.ToUpperInvariant()
            },
            [pscustomobject]@{
                Field = 'imageDigest'
                Value = $candidateDigest.ToUpperInvariant()
            })) {
        New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
            -Commit $candidateCommit `
            -Ref 'refs/tags/v0.1.0-alpha.2' `
            -Digest $candidateDigest
        $caseMismatch = Get-Content -LiteralPath $upgradePath -Raw |
            ConvertFrom-Json -Depth 20
        $caseMismatch.revision.($identityCase.Field) = $identityCase.Value
        $expectedMessage = if ($identityCase.Field -ceq 'sourceCommit') {
            '*revision has incomplete immutable identity metadata*'
        }
        else {
            '*revision does not match the signed pair plan*'
        }
        Assert-TransitionRejected -Evidence $caseMismatch `
            -OutputName "case-mismatch-$($identityCase.Field).json" `
            -ExpectedMessage $expectedMessage
    }

    foreach ($field in @('sourceRef', 'sourceCommit', 'imageDigest')) {
        New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
            -Commit $candidateCommit `
            -Ref 'refs/tags/v0.1.0-alpha.2' `
            -Digest $candidateDigest
        $missingIdentity = Get-Content -LiteralPath $upgradePath -Raw |
            ConvertFrom-Json -Depth 20
        $missingIdentity.revision.PSObject.Properties.Remove($field)
        Assert-TransitionRejected -Evidence $missingIdentity `
            -OutputName "missing-revision-$field.json" `
            -ExpectedMessage "*upgrade revision '$field' property is missing or duplicated*"
    }

    foreach ($invalidIdentity in @(
            [pscustomobject]@{
                Field = 'sourceRef'
                Value = $null
            },
            [pscustomobject]@{
                Field = 'sourceCommit'
                Value = @($candidateCommit)
            },
            [pscustomobject]@{
                Field = 'imageDigest'
                Value = 123
            },
            [pscustomobject]@{
                Field = 'sourceRef'
                Value = 'refs/heads/main'
            },
            [pscustomobject]@{
                Field = 'sourceCommit'
                Value = 'not-a-commit'
            },
            [pscustomobject]@{
                Field = 'sourceCommit'
                Value = '1' * 41
            },
            [pscustomobject]@{
                Field = 'sourceCommit'
                Value = '1' * 63
            },
            [pscustomobject]@{
                Field = 'sourceCommit'
                Value = '1' * 65
            },
            [pscustomobject]@{
                Field = 'sourceCommit'
                Value = 'A' * 40
            },
            [pscustomobject]@{
                Field = 'imageDigest'
                Value = 'sha256:not-a-digest'
            })) {
        New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
            -Commit $candidateCommit `
            -Ref 'refs/tags/v0.1.0-alpha.2' `
            -Digest $candidateDigest
        $invalidRevision = Get-Content -LiteralPath $upgradePath -Raw |
            ConvertFrom-Json -Depth 20
        $invalidRevision.revision.($invalidIdentity.Field) =
            $invalidIdentity.Value
        $expectedMessage = if ($invalidIdentity.Value -is [string]) {
            '*upgrade revision has incomplete immutable identity metadata*'
        }
        else {
            '*upgrade revision identity fields must be strings*'
        }
        Assert-TransitionRejected -Evidence $invalidRevision `
            -OutputName "invalid-revision-$($invalidIdentity.Field)-$([guid]::NewGuid().ToString('N')).json" `
            -ExpectedMessage $expectedMessage
    }

    foreach ($field in @(
            'readiness',
            'passkeySignIn',
            'taskContinuity',
            'auditContinuity',
            'idempotencyReceipts',
            'dataProtectionKeys')) {
        New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
            -Commit $candidateCommit `
            -Ref 'refs/tags/v0.1.0-alpha.2' `
            -Digest $candidateDigest
        $arrayCheck = Get-Content -LiteralPath $upgradePath -Raw |
            ConvertFrom-Json -Depth 20
        $arrayCheck.checks.$field = @($false)
        Assert-TransitionRejected -Evidence $arrayCheck `
            -OutputName "array-check-$field.json" `
            -ExpectedMessage "*upgrade transition check '$field' must be a scalar Boolean*"

        $malformedCheck = Get-Content -LiteralPath $upgradePath -Raw |
            ConvertFrom-Json -Depth 20
        $malformedCheck.checks.$field = 'true'
        Assert-TransitionRejected -Evidence $malformedCheck `
            -OutputName "malformed-check-$field.json" `
            -ExpectedMessage "*upgrade transition check '$field' must be a scalar Boolean*"

        $missingCheck = Get-Content -LiteralPath $upgradePath -Raw |
            ConvertFrom-Json -Depth 20
        $missingCheck.checks.PSObject.Properties.Remove($field)
        Assert-TransitionRejected -Evidence $missingCheck `
            -OutputName "missing-check-$field.json" `
            -ExpectedMessage "*upgrade transition checks '$field' property is missing or duplicated*"
    }

    $validEvidence = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    foreach ($field in @('schema', 'status', 'operation')) {
        New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
            -Commit $candidateCommit `
            -Ref 'refs/tags/v0.1.0-alpha.2' `
            -Digest $candidateDigest
        $validScalar = $validEvidence.$field
        foreach ($invalidCase in @(
                [pscustomobject]@{ Value = [object[]]@() },
                [pscustomobject]@{ Value = [object[]]@($validScalar) },
                [pscustomobject]@{ Value = 123 })) {
            $invalidMetadata = Get-Content -LiteralPath $upgradePath -Raw |
                ConvertFrom-Json -Depth 20
            $invalidMetadata.$field = $invalidCase.Value
            Assert-TransitionRejected -Evidence $invalidMetadata `
                -OutputName "invalid-$field-$([guid]::NewGuid().ToString('N')).json" `
                -ExpectedMessage "*upgrade transition evidence '$field' must be a scalar string*"
        }
    }

    foreach ($field in @('disposable', 'externalProviderUsed')) {
        $validScalar = $validEvidence.$field
        New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
            -Commit $candidateCommit `
            -Ref 'refs/tags/v0.1.0-alpha.2' `
            -Digest $candidateDigest
        foreach ($invalidCase in @(
                [pscustomobject]@{ Value = [object[]]@() },
                [pscustomobject]@{ Value = [object[]]@($validScalar) },
                [pscustomobject]@{ Value = 'true' })) {
            $invalidFlag = Get-Content -LiteralPath $upgradePath -Raw |
                ConvertFrom-Json -Depth 20
            $invalidFlag.$field = $invalidCase.Value
            Assert-TransitionRejected -Evidence $invalidFlag `
                -OutputName "invalid-$field-$([guid]::NewGuid().ToString('N')).json" `
                -ExpectedMessage "*upgrade transition evidence '$field' must be a scalar Boolean*"
        }
    }

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    $missingInventory = Get-Content -LiteralPath $baselinePath -Raw |
        ConvertFrom-Json -Depth 20
    $missingInventory.PSObject.Properties.Remove('continuity')
    Assert-TransitionRejected -Evidence $missingInventory `
        -OutputName 'missing-inventory-receipt.json' `
        -ExpectedMessage '*continuity inventory must be a complete object*' `
        -EvidencePath $baselinePath

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    $emptyInventory = Get-Content -LiteralPath $rollbackPath -Raw |
        ConvertFrom-Json -Depth 20
    $emptyInventory.continuity = [pscustomobject]@{}
    Assert-TransitionRejected -Evidence $emptyInventory `
        -OutputName 'empty-inventory-receipt.json' `
        -ExpectedMessage '*continuity inventory must be a complete object*' `
        -EvidencePath $rollbackPath

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    $arrayInventory = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $arrayInventory.continuity = @()
    Assert-TransitionRejected -Evidence $arrayInventory `
        -OutputName 'array-inventory-receipt.json' `
        -ExpectedMessage '*continuity inventory must be a complete object*'

    foreach ($field in @(
            'passkeyCredentials',
            'tasks',
            'taskAudit',
            'proposalReceipts',
            'dataProtectionKeySha256')) {
        New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
            -Commit $candidateCommit `
            -Ref 'refs/tags/v0.1.0-alpha.2' `
            -Digest $candidateDigest
        $missingField = Get-Content -LiteralPath $upgradePath -Raw |
            ConvertFrom-Json -Depth 20
        $missingField.continuity.PSObject.Properties.Remove($field)
        Assert-TransitionRejected -Evidence $missingField `
            -OutputName "missing-$field.json" `
            -ExpectedMessage "*continuity inventory '$field' property is missing or duplicated*"
    }

    foreach ($field in @(
            'passkeyCredentials',
            'tasks',
            'taskAudit',
            'proposalReceipts')) {
        New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
            -Commit $candidateCommit `
            -Ref 'refs/tags/v0.1.0-alpha.2' `
            -Digest $candidateDigest
        $invalidCount = Get-Content -LiteralPath $upgradePath -Raw |
            ConvertFrom-Json -Depth 20
        $invalidCount.continuity.$field = '1'
        Assert-TransitionRejected -Evidence $invalidCount `
            -OutputName "invalid-$field-type.json" `
            -ExpectedMessage "*continuity inventory '$field' must be an integer*"
    }

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    $zeroCount = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $zeroCount.continuity.tasks = 0
    Assert-TransitionRejected -Evidence $zeroCount `
        -OutputName 'zero-count-receipt.json' `
        -ExpectedMessage "*continuity inventory 'tasks' must be a positive integer*"

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    $invalidKeyHashes = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $invalidKeyHashes.continuity.dataProtectionKeySha256 = 'c' * 64
    Assert-TransitionRejected -Evidence $invalidKeyHashes `
        -OutputName 'invalid-key-hashes-receipt.json' `
        -ExpectedMessage '*continuity inventory must include complete Data Protection key hashes*'

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    $emptyKeyHashes = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $emptyKeyHashes.continuity.dataProtectionKeySha256 = @()
    Assert-TransitionRejected -Evidence $emptyKeyHashes `
        -OutputName 'empty-key-hashes-receipt.json' `
        -ExpectedMessage '*continuity inventory must include complete Data Protection key hashes*'

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    $malformedKeyHash = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $malformedKeyHash.continuity.dataProtectionKeySha256 = @(
        ('c' * 64)
        'invalid'
    )
    Assert-TransitionRejected -Evidence $malformedKeyHash `
        -OutputName 'malformed-key-hash-receipt.json' `
        -ExpectedMessage '*continuity inventory must include complete Data Protection key hashes*'

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    $uppercaseKeyHash = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $uppercaseKeyHash.continuity.dataProtectionKeySha256 = @('C' * 64)
    Assert-TransitionRejected -Evidence $uppercaseKeyHash `
        -OutputName 'uppercase-key-hash-receipt.json' `
        -ExpectedMessage '*continuity inventory must include complete Data Protection key hashes*'

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    $duplicateKeyHash = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $duplicateKeyHash.continuity.dataProtectionKeySha256 = @(
        ('c' * 64)
        ('c' * 64)
    )
    Assert-TransitionRejected -Evidence $duplicateKeyHash `
        -OutputName 'duplicate-key-hash-receipt.json' `
        -ExpectedMessage '*continuity inventory has duplicate Data Protection key hashes*'

    New-TransitionEvidence -Path $upgradePath -Operation 'upgrade' `
        -Commit $candidateCommit -Ref 'refs/tags/v0.1.0-alpha.2' -Digest $candidateDigest
    $changedContinuity = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $changedContinuity.continuity.tasks = 2
    Assert-TransitionRejected -Evidence $changedContinuity `
        -OutputName 'changed-continuity-receipt.json' `
        -ExpectedMessage '*continuity inventory differs from the baseline*'

    $reorderedUpgrade = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $reorderedUpgrade.continuity = [pscustomobject][ordered]@{
        dataProtectionKeySha256 = @('c' * 64)
        proposalReceipts = 1
        taskAudit = 3
        tasks = 1
        passkeyCredentials = 1
    }
    $reorderedUpgrade | ConvertTo-Json -Depth 20 |
        Set-Content -LiteralPath $upgradePath -Encoding utf8NoBOM
    $reorderedRollback = Get-Content -LiteralPath $rollbackPath -Raw |
        ConvertFrom-Json -Depth 20
    $reorderedRollback.continuity = [pscustomobject][ordered]@{
        proposalReceipts = 1
        passkeyCredentials = 1
        dataProtectionKeySha256 = @('c' * 64)
        tasks = 1
        taskAudit = 3
    }
    $reorderedRollback | ConvertTo-Json -Depth 20 |
        Set-Content -LiteralPath $rollbackPath -Encoding utf8NoBOM
    $reorderedOutputPath = Join-Path $workspace 'reordered-receipt.json'
    & $scriptPath `
        -PairPlanPath $planPath `
        -BaselineEvidencePath $baselinePath `
        -UpgradeEvidencePath $upgradePath `
        -RollbackEvidencePath $rollbackPath `
        -OutputPath $reorderedOutputPath |
        Out-Null
    if (-not (Test-Path -LiteralPath $reorderedOutputPath -PathType Leaf)) {
        throw 'Semantically equivalent reordered continuity inventories were rejected.'
    }

    $firstKeyHash = 'c' * 64
    $secondKeyHash = 'd' * 64
    $multiKeyBaseline = Get-Content -LiteralPath $baselinePath -Raw |
        ConvertFrom-Json -Depth 20
    $multiKeyBaseline.continuity.dataProtectionKeySha256 = @(
        $firstKeyHash
        $secondKeyHash
    )
    $multiKeyBaseline | ConvertTo-Json -Depth 20 |
        Set-Content -LiteralPath $baselinePath -Encoding utf8NoBOM
    $multiKeyUpgrade = Get-Content -LiteralPath $upgradePath -Raw |
        ConvertFrom-Json -Depth 20
    $multiKeyUpgrade.continuity.dataProtectionKeySha256 = @(
        $secondKeyHash
        $firstKeyHash
    )
    $multiKeyUpgrade | ConvertTo-Json -Depth 20 |
        Set-Content -LiteralPath $upgradePath -Encoding utf8NoBOM
    $multiKeyRollback = Get-Content -LiteralPath $rollbackPath -Raw |
        ConvertFrom-Json -Depth 20
    $multiKeyRollback.continuity.dataProtectionKeySha256 = @(
        $firstKeyHash
        $secondKeyHash
    )
    $multiKeyRollback | ConvertTo-Json -Depth 20 |
        Set-Content -LiteralPath $rollbackPath -Encoding utf8NoBOM
    $multiKeyOutputPath = Join-Path $workspace 'multi-key-reordered-receipt.json'
    & $scriptPath `
        -PairPlanPath $planPath `
        -BaselineEvidencePath $baselinePath `
        -UpgradeEvidencePath $upgradePath `
        -RollbackEvidencePath $rollbackPath `
        -OutputPath $multiKeyOutputPath |
        Out-Null
    if (-not (Test-Path -LiteralPath $multiKeyOutputPath -PathType Leaf)) {
        throw 'Semantically equivalent reordered Data Protection key hashes were rejected.'
    }

    Write-Host 'Signed Compose transition identity and continuity receipt tests passed.'
}
finally {
    Remove-Item -LiteralPath $workspace -Recurse -Force -ErrorAction SilentlyContinue
}

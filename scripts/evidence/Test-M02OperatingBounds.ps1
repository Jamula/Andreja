[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$path = Join-Path $PSScriptRoot `
    '..\..\docs\phase-1a\m02-operating-bounds.proposed.json'
$bounds = Get-Content -LiteralPath $path -Raw |
    ConvertFrom-Json -Depth 20

if ($bounds.schema -ne 'andreja-m02-operating-bounds-v1' -or
    $bounds.status -ne 'proposed-pending-human-approval' -or
    $bounds.approval.approved -ne $false -or
    $bounds.approval.releaseAuthorization -ne $false) {
    throw 'M02 operating bounds must remain proposed and non-authorizing.'
}

$expected = [ordered]@{
    windowDays = 7
    confirmedTaskCapturePercent = 99
    confirmToPersistP95Milliseconds = 2000
    passkeySignInPercent = 99
    assistantTypedToolSuccessPercent = 95
    contentPolicyViolations = 0
}
foreach ($entry in $expected.GetEnumerator()) {
    if ($bounds.slo.$($entry.Key) -ne $entry.Value) {
        throw "Unexpected M02 SLO bound '$($entry.Key)'."
    }
}

if ($bounds.recovery.rpoHours -ne 24 -or
    $bounds.recovery.rtoHours -ne 4 -or
    $bounds.retention.taskContentAfterLastWriteDays -ne 90 -or
    $bounds.retention.taskAndSecurityAuditDays -ne 180 -or
    $bounds.retention.operationalTelemetryDays -ne 30 -or
    $bounds.retention.providerUsageLedgerDays -ne 90 -or
    $bounds.retention.encryptedRecoveryBundleDays -ne 35 -or
    $bounds.retention.encryptedRecoveryCopiesMaximum -ne 2 -or
    $bounds.retention.userDeletePurgeHours -ne 24) {
    throw 'The proposed M02 recovery or retention bounds changed without updating evidence tests.'
}
if ($bounds.spend.approvedExternalTotalUnits -ne 0 -or
    $bounds.spend.externalModelMaximum -ne 0 -or
    $bounds.spend.cloudInfrastructureMaximum -ne 0 -or
    $bounds.spend.hardStopBeforeExternalIo -ne $true -or
    $bounds.evidenceBoundary.externalProviderCall -ne $false -or
    $bounds.evidenceBoundary.cloudProvisioning -ne $false) {
    throw 'M02 evidence is no longer bounded to zero external model units and spend.'
}

Write-Host 'M02 proposed SLO, RPO/RTO, retention, and spend bounds are exact and unapproved.'

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$tokens = $null
$errors = $null
[System.Management.Automation.Language.Parser]::ParseFile(
    (Join-Path $PSScriptRoot 'New-SignedRevisionPairPlan.ps1'),
    [ref] $tokens,
    [ref] $errors) | Out-Null
if ($errors.Count -ne 0) {
    throw ($errors | ForEach-Object Message) -join [Environment]::NewLine
}

$text = Get-Content -LiteralPath (
    Join-Path $PSScriptRoot 'New-SignedRevisionPairPlan.ps1') -Raw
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

Write-Host 'Signed revision-pair preflight syntax and non-mutating boundary passed.'

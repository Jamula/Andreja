# Weekly retrospective admission

Issue [#297](https://github.com/Jamula/Andreja/issues/297) records a missed
cycle, but not a verified single event that caused it. The repository evidence
establishes the missing supported enforcement path:

- PR [#126](https://github.com/Jamula/Andreja/pull/126) added a Squad
  state-backed fail-closed admission script and deterministic tests.
- PR [#250](https://github.com/Jamula/Andreja/pull/250) removed that script,
  tests, runtime state integration, and repository automation.
- PR [#252](https://github.com/Jamula/Andreja/pull/252) restored Squad
  scaffolding but did not restore the retrospective admission contract.
- PR [#317](https://github.com/Jamula/Andreja/pull/317) subsequently removed
  all Squad repository state and workflows. A worktree-local `.squad/log` or
  `squad triage --retro` check cannot be the canonical cross-session source of
  truth.

Those verified changes explain an enforcement capability gap. They do not prove
why a particular cycle was missed or what happened outside the reviewed
repository evidence.

## Canonical path

GitHub Issues are the shared source of truth. The
[Weekly Retrospective workflow](../../.github/workflows/weekly-retrospective.yml)
runs at 06:30 UTC each Monday and on manual dispatch:

1. It inventories all open and closed issues and fails if inventory is
   incomplete. Only a paginated GitHub API inventory explicitly marked complete
   and not truncated is accepted by the local CLI.
2. It creates or reuses exactly one issue titled
   `[Weekly retrospective]: YYYY-Www`, protected by the
   `weekly-retrospective:v2` body marker. Reuse and admission accept only an
   issue created by `github-actions[bot]`, authored by an `OWNER`, `MEMBER`, or
   `COLLABORATOR`, or explicitly carrying the maintainer-only
   `retrospective:accepted` label; public external issue text alone is never
   provenance. Schedule and manual runs share a serialized writer group,
   while PR/push test runs use separate per-run groups.
3. It audits closed canonical records. A record must be closed, complete, have
   a valid ISO year/week, valid UTC evidence/completion timestamps and counts,
   every required Evidence checklist item checked, and action references that
   resolve to issues labeled `retro-action`. A future cycle identifier fails
   independently of its completion timestamp.
4. Queue admission is allowed only when the newest completed record is no more
   than seven elapsed days old. Stale, missing, malformed, future-dated, or
   duplicate records fail closed.

The workflow may create the pending canonical issue, but it does not fabricate
evidence or complete/close the cycle. The facilitator updates and closes the
record after reviewing the issue/PR evidence. Use the
[Retrospective action template](../../.github/ISSUE_TEMPLATE/retrospective-action.yml)
for genuinely new actions; search open and closed issues first and reuse an
existing owner rather than relabeling unrelated work.

The local deterministic audit commands are:

```powershell
node --test .github\scripts\weekly-retrospective.test.js
$pages = gh api --paginate --slurp 'repos/Jamula/Andreja/issues?state=all&per_page=100'
$issues = @($pages | ConvertFrom-Json | ForEach-Object { $_ })
@{
  schema = 'github-issue-inventory:v1'
  source = 'github-api-paginated'
  repository = 'Jamula/Andreja'
  fetchedAt = [DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
  paginationComplete = $true
  truncated = $false
  issues = $issues
} | ConvertTo-Json -Depth 20 > issues.json
node .github\scripts\weekly-retrospective.js audit --input issues.json --now 2026-12-07T07:00:00Z
```

The timestamp is explicit so local admission evidence is reproducible. Do not
commit the temporary inventory file. Do not substitute `gh issue list`, whose
`--limit` can produce a truncated list, for the paginated API envelope.

## Acceptance and boundaries

The implementation tests unavailable or truncated inventory, untrusted and
accepted provenance, strict ISO week validation, stale/current/future cycles,
the seven-day boundary, open pending records, completed checklists, malformed
records, duplicates, action-label enforcement, idempotent cycle creation, and
event-specific concurrency. The required two consecutive on-time weekly
observations remain time-gated: repository code and synthetic tests do not
prove two future hosted cycles.

No unattended action issue creation, human approval, legal clearance, release,
deployment, privacy-boundary change, or spending authorization is performed.

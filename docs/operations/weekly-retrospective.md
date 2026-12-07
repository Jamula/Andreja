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
   incomplete.
2. It creates or reuses exactly one issue titled
   `[Weekly retrospective]: YYYY-Www`, protected by the
   `weekly-retrospective:v2` body marker. Workflow concurrency prevents
   overlapping repository runs from creating competing records.
3. It audits closed canonical records. A record must be closed, complete, have
   valid UTC evidence/completion timestamps and counts, and reference action
   issues that exist with the `retro-action` label.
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
gh issue list --repo Jamula/Andreja --state all --limit 1000 --json number,title,state,body,labels > issues.json
node .github\scripts\weekly-retrospective.js audit --input issues.json --now 2026-12-07T07:00:00Z
```

The timestamp is explicit so local admission evidence is reproducible. Do not
commit the temporary inventory file.

## Acceptance and boundaries

The implementation tests unavailable inventory, stale and current records,
the seven-day boundary, open pending records, malformed and future records,
duplicates, action-label enforcement, and idempotent cycle creation. The
required two consecutive on-time weekly observations remain time-gated:
repository code and one synthetic test do not prove two future hosted cycles.

No unattended action issue creation, human approval, legal clearance, release,
deployment, privacy-boundary change, or spending authorization is performed.

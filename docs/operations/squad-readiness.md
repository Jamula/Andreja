# Squad readiness and heartbeat

Issue [#298](https://github.com/Jamula/Andreja/issues/298) identified a
heartbeat failure caused by the missing Lead or Architect fallback in the
repository roster. The supported configuration is the functional roster in
[`.squad/team.md`](../../.squad/team.md). It is the previously approved
configuration shape, published without a casting registry or personal owner
assignments.

## Readiness contract

`node .github/scripts/squad-readiness.js` fails closed unless
`.squad/team.md` contains an `active` member whose role includes the exact
`Lead` or `Architect` token. The parser is self-contained so a fresh checkout
does not depend on excluded casting state or an installed Squad CLI. A roster
entry is configuration evidence, not proof that a human owns or accepted the
work, and it does not start an agent session.

Run the local check and deterministic tests from the repository root:

```powershell
node .github\scripts\squad-readiness.js
node --test .github\scripts\squad-readiness.test.js
```

The [Squad Heartbeat workflow](../../.github/workflows/squad-heartbeat.yml)
runs both commands on roster/readiness changes, weekly on Monday at 06:15 UTC,
and through manual dispatch. It has read-only repository permissions and does
not label issues, assign humans, trigger agents, or publish results.

## Stop boundaries

Do not replace the functional roster with inferred personal owners. Do not
restore casting registries, issue-routing labels, external assignments, or
write-capable heartbeat automation without a separately approved path. Full
external Squad health remains distinct from this repository-native heartbeat;
the local commands prove only the checked-in readiness contract.

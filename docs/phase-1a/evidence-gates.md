# Phase 1A evidence-gate index

- **Status:** Accepted as the bounded Phase 1A architecture baseline under #66;
  Phase 1A exit is not claimed
- **Date accepted:** 2026-09-07
- **Approver:** Cyrus Jamula
- **Issues:** Original packet [#9](https://github.com/Jamula/Andreja/issues/9);
  provisional amendment [#62](https://github.com/Jamula/Andreja/issues/62);
  final architecture decision [#66](https://github.com/Jamula/Andreja/issues/66)

This is a phase-scoped acceptance index, not a replacement threat model, privacy
inventory, testing matrix, or financial ledger. These are internal dogfood gates,
not public SLAs or production claims.

The current cumulative rerun and the earlier merged implementation run are
recorded in [`evidence-44.md`](evidence-44.md). Each result is bound to its exact
commit/tree or artifact digest. Passing rows reconcile this index only within
their recorded boundary; partial, unavailable, and blocked rows remain blocking.
Acceptance under #66 makes this the governing architecture target and is recorded
in [`packet-decision-66.md`](packet-decision-66.md). It does not approve launch or
readiness, authorize external spend, accept remaining exit risks, or claim Phase
1A exit.

## Canonical artifact links

| Domain | Canonical source and ownership | Phase 1A use |
|---|---|---|
| Threat | The canonical [`docs/threat-model.md`](../threat-model.md) reconciles current, contract-only, evidence-blocked, and future/gated threats and controls. Security lead owns challenge; the ratified plan governs. The [charter](../charter.md#ethics-and-sustainability-impact-assessment) is a proposed input until explicitly ratified. | The threat rows below index Phase 1A controls and proof into that canonical model. |
| Privacy | The canonical [`docs/privacy.md`](../privacy.md) owns the inventory and handling baseline. Privacy lead owns challenge; the ratified plan governs. The [charter](../charter.md#ethics-and-sustainability-impact-assessment) is a proposed input until explicitly ratified. | The privacy gate below is a Phase 1A field/test overlay, not a second data inventory. |
| Testing | The canonical [`docs/testing-matrix.md`](../testing-matrix.md) records current local evidence and exclusions. Quality lead owns challenge; the plan defines the governing [validation strategy](../plan.md#validation-and-regression-strategy). | The table below supplies Phase 1A rows/test IDs to that canonical matrix. |
| Cost | The canonical [`docs/cost-model.md`](../cost-model.md) is FinOps lead's accepted financial-control framework and ledger source (Cyrus's exact-version decision is recorded on [#73](https://github.com/Jamula/Andreja/issues/73#issuecomment-6115160981)). It authorizes no numeric envelope or spend; the plan's [Cost and FinOps rules](../plan.md#cost-and-finops) remain governing. | This file only links the Phase 1A usage query and stop checks. It neither duplicates price/SKU figures nor changes the cost model's authority. |

These links are self-correcting pointers: the same change that makes a canonical
path, status, owner, or evidence mapping stale must correct this index. Conflicts
resolve in favor of the ratified plan and canonical owner. The proposed charter
does not co-govern until explicitly ratified; this index must then be corrected.

## Current merged evidence and remaining blockers

The merged record reports passing synthetic local evidence for architecture and
PostgreSQL tests, explicit migrations, production passkey and task browser flows,
local provider-failure conformance, contract-only skill/channel/grant/consent/peer
and semantic seams, application export/import, offline start/restart/no-egress,
OTel suppression, basic responsive/keyboard checks, and reproducible OCI audit
artifacts. Use [`evidence-44.md`](evidence-44.md) for commands, versions, results,
and exclusions rather than duplicating them here.

Phase 1A remains blocked on all of the following:

1. a reviewed hosted version-tag run producing accepted ADR 0010's keyless
   Sigstore bundle and retained root copy, followed by exact-claim,
   network-blocked verification against an independently held root; the workflow
   and fail-closed policy are implemented, but no qualifying tag artifact exists,
   and the retained operator-key path is local-only and cannot substitute;
2. encrypted PostgreSQL and recoverable Data Protection keys restored together
   into a clean instance, followed by restored passkey sign-in;
3. a genuine second, separately approved and signed revision completing both
   update and rollback against preserved state;
4. Cyrus-approved numeric internal SLO and RPO/RTO limits, numeric retention
   limits, and a numeric Phase 1A model-spend envelope with a hard stop. Exact
   candidates are now recorded in
   [`m02-operating-bounds.proposed.json`](m02-operating-bounds.proposed.json):
   99% task and sign-in success, p95 2-second confirmation, 95% typed-tool
   success, zero content-policy violations, 24-hour RPO, 4-hour RTO, exact
   30/35/90/180-day retention buckets, two encrypted recovery copies, and
   zero external-model units/dollars plus a pre-I/O hard stop. The file is
   explicitly unapproved and cannot close this human gate;
5. Cyrus's final exit residual-risk acceptance after the blocking evidence above
   and the approved numeric operating limits are complete.

The Docker ARM64, PostgreSQL, and browser evidence host used under #62 is accepted
for local evidence only. It is not a production support matrix. The
[packet decision record](packet-decision-66.md) carries the remaining blockers
into the residual-risk register under
[#66](https://github.com/Jamula/Andreja/issues/66).

## Threat gate

| Threat | Required control and evidence |
|---|---|
| Cross-tenant ID substitution or worker confusion | Composite database constraints, scoped context, policy checks, and two-tenant read/write/enumeration negative tests |
| Bootstrap or recovery takeover | Single-use bootstrap, HTTPS/RP validation, rate limits, session invalidation, collision tests, recovery audit, and clean restore drill |
| BYOK theft or provider confusion | External key custody, encrypted credentials, endpoint allowlist, separate grants, redaction tests, revoke/rotate test |
| Prompt/tool injection | Untrusted content separation, exact typed-tool allowlist, schema validation, purpose/capability checks, proposal confirmation, adversarial tests |
| Skill/channel confused deputy | No ambient services/secrets, scoped `ISkillHost`/`IChannelHost`, distinct tenant/app-user/principal identity, complete manifest metadata, permission-negative and manifest digest/version tampering tests |
| Grant, consent, or disclosure escalation | One evaluator shared by skill/channel hosts; user policy, bilateral consent, active purpose-bound grant, capability, operation, data class and ordered disclosure intersection; expiry/revocation; content-minimized allow/deny audit; negative tests for wrong tenant/app user/principal/purpose/grant/capability/operation/data class and every attempted ladder escalation |
| Peer-envelope spoof, replay, or confused audience | Canonical signed-envelope vectors; tamper, signature/key/algorithm, sender/recipient, time, nonce replay, idempotency conflict, grant/purpose, payload type, and version rejection tests using local fixtures only |
| Malicious/failed update or restore | Reproducible OCI build from a clean commit; source/base/image/tool digests; SPDX and CycloneDX checksums; pinned dependency/image/container/IaC scans with High/Critical deny policy; accepted ADR 0010 keyless provenance with exact issuer/repository/workflow/revision/tag claims, retained bundle/root copy, independently held trusted root, and network-blocked verification; local-only operator-key evidence cannot downgrade the hosted policy; explicit migration notes; backup-before-update; clean restore; rollback exercise |
| Telemetry leakage | Attribute allowlist, content suppression, canary-secret redaction test, bounded cardinality and local query review |
| Backup/export disclosure | Encryption, least-privilege destination, explicit exclusions, checksum validation, restore/import access tests |

Any unresolved critical/high threat, isolation failure, reusable-secret leak, or
unexplained outbound call blocks exit. Security lead challenges the threat artifact and
Cyrus accepts residual risk.

## Privacy gate

The initial classes are identity/authentication, task content, audit/provenance,
assistant content, provider credential, usage/operational, and recovery material.
For each persisted field the implementation records purpose, sensitivity, source,
allowed model exposure, retention trigger, export status, deletion behavior, and
audit requirement.

Defaults are:

- task and assistant content remain tenant data and never enter operational
  telemetry;
- model exposure is deny-by-default per data class and is previewed before consent;
- credentials, passkeys, recovery material, and Data Protection keys are never
  application-exportable;
- usage events contain provider/model, units when reported, duration, result class,
  retry/tool counts, and phase attribution, but no prompt, response, task text, raw
  user ID, or token;
- deletion removes eligible primary and derived data and emits a content-free audit
  receipt; export reports every exclusion;
- semantic assertions distinguish user-stated or verified facts from unreviewed
  hypotheses, keep source references content-minimized, and default model exposure,
  sharing, and sensitive-inference export to denied;
- grant/consent/share-audit fixtures contain no shared payload; future persisted
  records require the canonical privacy inventory and active-slice approval;
- no cloud processor or Andreja service receives self-host content by default.

Privacy lead challenges the data-flow/retention/export/delete matrix and Cyrus
approves residual risk before dogfood data is entered.

## Test strategy

| Layer | Blocking proof |
|---|---|
| Unit/domain | Task lifecycle, proposal expiry/idempotency, policy combinations, recovery rules |
| Architecture | Dependency direction, no framework/SDK types inward, no cross-module internals, no UI-to-handler/EF path |
| PostgreSQL integration | Migrations from empty/prior schema, composite FK/uniqueness, atomic proposal/task/audit/receipt confirmation, restart and crash recovery, concurrency, delete |
| Contract/conformance | API DTO serialization; assistant fake/failure/cancel; complete skill/channel manifest serialization, semantic/schema versions, explicit non-applicable metadata, permission negatives, digest mutation, concurrency and no-ambient-service checks; exact `Grant`, `ConsentRecord`, `ShareAuditEntry`, disclosure-ladder, and `IPeerChannel` signed-envelope vectors including consent transitions, least disclosure, tamper, audience, expiry, replay, and idempotent retry; semantic assertion and pinned JSON-LD fixtures covering typed ownership, append-only provenance, raw-lineage rejection, atomic single-winner correction/retraction, dependency invalidation, safe predicate IRIs, coexistence, least exposure, isolation/purpose denial, default-sensitive exclusion, delete/tombstone, serialized content-minimization canaries, unknown versions/classes, tamper, and concurrent updates |
| Security/privacy | Cross-tenant enumeration, bootstrap/recovery abuse, CSRF/headers, canary secrets, telemetry/export exclusions |
| End to end | Passkey bootstrap, BYOK/fake assistant proposal, confirmation, create/list/complete/export/delete |
| Operations | Offline startup after image acquisition from a preloaded/locally built image or local registry, restart, update, provider outage, dump/restore plus keys, app import, readiness |
| UX | Keyboard/accessibility basics and phone/tablet/desktop Playwright viewports, reconnect and error recovery |

Live model tests are capped, isolated smoke evidence and never the only blocking
assertion. Deterministic fakes gate normal CI.

### Production-impossible test authentication

`Andreja.TestAuth` exists only as a test project and is never referenced by
`Andreja.AppHost` or any publishable project. There is no environment variable,
header, runtime flag, or production handler that enables a fake principal.
Architecture and publish tests must prove:

1. the production dependency graph and image contain no test-auth assembly;
2. the registered production schemes are the approved passkey/OIDC adapters only;
3. common fake-auth headers and test schemes receive `401`/`403`;
4. configuration fails closed for an unknown authentication scheme.

Phase 1B may use a real dedicated test OIDC tenant only under its separate decision;
it does not weaken this rule.

## Candidate internal SLOs and evidence queries

Metric names are contracts exported over OTLP. A local Prometheus-compatible
evidence profile may evaluate these queries. The values below remain unapproved
candidate targets for evaluation after a local baseline; they are not governing
numeric limits, public SLAs, readiness claims, or external commitments.

| Internal objective | Provisional target | Evidence query |
|---|---:|---|
| Confirmed task capture succeeds | >= 99% over 7 days | `sum(increase(andreja_task_capture_total{outcome="success"}[7d])) / sum(increase(andreja_task_capture_total[7d]))` |
| Confirm-to-persist latency | p95 <= 2 s over 7 days | `histogram_quantile(0.95, sum by (le) (rate(andreja_task_capture_duration_seconds_bucket[7d])))` |
| Passkey sign-in succeeds | >= 99% over 7 days | `sum(increase(andreja_signin_total{method="passkey",outcome="success"}[7d])) / sum(increase(andreja_signin_total{method="passkey"}[7d]))` |
| Assistant typed-tool call succeeds | >= 95% over 7 days | `sum(increase(andreja_tool_call_total{outcome="success"}[7d])) / sum(increase(andreja_tool_call_total[7d]))` |
| Content-policy telemetry violations | exactly 0 after >0 checks | First require `sum(increase(andreja_telemetry_policy_checks_total[7d])) > 0`; only then assert `sum(increase(andreja_telemetry_policy_violation_total[7d])) == 0` |
| Restore drill freshness | successful within approved RPO/RTO | `max(andreja_restore_drill_timestamp_seconds)` plus signed drill record |

Zero denominators or zero policy checks produce "insufficient evidence," never
success. Every evidence record includes build digest, schema version, window, sample
count, query version, owner, and known exclusions. Numeric SLO/RPO/RTO and
retention limits remain human decisions. See the exact, non-authorizing candidate
model linked above; adoption requires Cyrus's explicit approval.

A content-free PostgreSQL usage-ledger query supports cost review:

```sql
SELECT provider, model, count(*) AS sessions,
       sum(input_units) AS input_units,
       sum(output_units) AS output_units,
       sum(duration_ms) AS duration_ms,
       sum(retry_count) AS retries
FROM assistant_usage
WHERE occurred_at >= :window_start
GROUP BY provider, model;
```

Column names are the required evidence shape, not a frozen physical schema.

## Cost index and stop gates

- Phase 0 cloud-infrastructure spend remains `$0`; this packet performs only
  local/paper analysis and selects no cloud resource.
- A real BYOK call is blocked until FinOps lead records published-price assumptions,
  per-session/task estimates, warning/hard-stop thresholds, and Cyrus approves the
  Phase 1A model-spend envelope in the canonical cost source identified above.
- Unknown provider units remain unknown. They are not converted into invented cost.
- Unmetered spend, missing redaction evidence, envelope breach, or unreconciled
  provider usage triggers no-go and pause.
- Managed hosting cost, cloud observability, CIAM, managed database, and cloud
  provisioning belong to a separately approved Phase 1B spike.

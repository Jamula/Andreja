# Feedback synthetic-evidence authorization template

**Version:** feedback-evidence-authorization-v1  
**Current record:** MISSING. NO EXERCISE IS AUTHORIZED.  
**Permitted use now:** template review and service-free preparation only.

This is the canonical blank for the separate bounded synthetic-only staging
authorization required by [#158](https://github.com/Jamula/Andreja/issues/158).
Completing a field is not approval. Issue labels, closure, PR merge, specialist
verdicts, this template and a prior authorization cannot approve a run.

## Required disposition

| Field | Authorized value | Current template value |
| --- | --- | --- |
| Decision owner | Cyrus Jamula | UNSET |
| Decision | exactly one: APPROVE / AMEND / REJECT | NOT RECORDED |
| Decision date and exact #158 comment/decision URL | immutable recorded reference | UNSET |
| Conditions/amendments | exact binding conditions, or `none` | UNSET |
| Revocation proof | tested path and evidence reference | UNSET |

If the decision is not an explicit unambiguous `APPROVE` by Cyrus, every run,
account, resource, DNS record, sender, send, collection and spend remains denied.
An `AMEND` value requires a new complete packet and new decision.

## Exact artifact and configuration identity

| Field | Required value | Current template value |
| --- | --- | --- |
| Release commit (full SHA) | exact proposed release | UNSET |
| Immutable built-artifact digest | independently verified digest | UNSET |
| Fixture manifest and digest | synthetic-only canonical manifest | UNSET |
| Approved source/config/document digests | complete exact scope | UNSET |
| Build/provenance/SBOM evidence | reviewed references and hashes | UNSET |
| Drift check and stop proof | implemented comparison before/after | UNSET |

Artifact, configuration, fixture, recipient, provider, region, resource,
inventory, timing or authorization drift stops the exercise and requires a new
authorization.

## Private allowlist and exclusions

| Field | Required value | Current template value |
| --- | --- | --- |
| Non-production provider/account/region | exact inventory with owner | UNSET |
| Queues/stores/quarantine/dead-letter/incident/callback stores and backups | exact inventory | UNSET |
| Keys, credentials, grants, custody and revocation owners | exact inventory and roles | UNSET |
| Staging DNS and sender identities | exact records; no production domain | UNSET |
| Verifier-controlled recipients | exact allowlist; no general recipient | UNSET |
| Operators, custodian, reviewers and approvers | named eligible people/roles | UNSET |
| Synthetic fixture namespaces/classes | exact data scope and oracle | UNSET |

The authorization prohibits real user, tenant, contact, support, security,
incident or DSR data; production credentials or tenants; public intake/search
indexing; a generally reachable endpoint; attachments unless separately listed;
general email; analytics; provider defaults beyond the allowlist; and any
collection not explicitly enumerated.

## Validity and hard limits

| Field | Required value | Current template value |
| --- | --- | --- |
| Issued/start/end timestamps with zone | explicit values | UNSET |
| Expiry | no later than 14 days after issuance | UNSET |
| Automatic denial after expiry | observation plan and test reference | UNSET |
| Exact #157-bounded USD cap | quoted and approved numeric amount | UNSET |
| Resource/message/record/byte/concurrency caps | numeric per-scope hard limits | UNSET |
| Cost reservation and alert/stop threshold | numeric values and accountable roles | UNSET |
| Authorized outbound send cap and recipients | exact numeric cap and allowlist | UNSET |

Zero, missing or unknown is deny. An extension, replacement, recipient expansion
or cap increase is a **NEW explicit authorization**.

## Observability, custody and stop authority

| Field | Required value | Current template value |
| --- | --- | --- |
| Content-free observations | allowed fields, sinks, access and retention | UNSET |
| Credential/evidence custody | primary/backup custodian and purge trigger | UNSET |
| Security stop/containment authority | named Security lead scope and procedure | UNSET |
| Privacy stop/containment authority | named Privacy lead scope and procedure | UNSET |
| Scope/cost stop authority | named Operations lead/FinOps lead scope and procedure | UNSET |
| Cyrus revocation authority | immediate path with working proof | UNSET |

The named Security, Privacy and Operations leads may stop immediately for
security, privacy, authorization, scope or cost failure. Cyrus may revoke at any
time. Stop/containment does not authorize deletion of legally protected evidence.

## Execution scenarios and verdict

Run only after all upstream #155/#156/#157 decisions and every field above are
complete. Bind the exact artifact to all 14 scenarios and all 11 runbooks. Record
run ID, actor/reviewer, start/end, expected/observed result, status, content-free
evidence digest, restricted reference and disposition.

| Final execution field | Required value | Current template value |
| --- | --- | --- |
| Scenario coverage | S01-S14, including every negative path | NOT RUN |
| Runbook drills | R01-R11, cadence and recovery evidence | NOT RUN |
| Capacity/help/metrics evidence | exact records and reviewers | NOT RUN |
| Stop/revocation/expiry evidence | observed denial and receipts | NOT RUN |
| Teardown/cost evidence | reconciled exit matrix | NOT RUN |
| Support and Quality recommendations | reviewer names, verdicts and rationale | MISSING |
| Required reviewer verdicts | Product, Security, Privacy, Legal research, Operations, FinOps, UX and delivery owners | MISSING |
| Separate Cyrus launch decision | proceed / extend-learning / de-scope / stop | MISSING |

An Evidence Authorization cannot substitute for the final readiness or launch
decision. `proceed` still requires separate deployment and change controls.

## Teardown and completion exit contract

Before completion, prove and reconcile:

1. ingress, publication, sends, jobs and optional processing denied;
2. sessions, grants, keys, receipt verifiers and callbacks revoked;
3. staging DNS and sender records removed;
4. queues, stores, quarantine, dead-letter, incident, callback, metric, backup
   and cache scope purged or lawfully held;
5. provider and account resources disabled or cancelled;
6. every allowlist object matches disablement/deletion/cancellation receipts;
7. reserved and metered cost matches the statement/receipt; and
8. residual objects, held evidence, charges or uncertainty are recorded as
   blocking with owner and stop/recovery condition.

Missing teardown evidence or unresolved drift makes the exercise incomplete.

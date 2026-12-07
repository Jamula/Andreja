# Feedback and support framework

## Status and authority

- **Status:** Phase 0 framework decision complete; operational gates remain open
- **Framework issue:** [#10](https://github.com/Jamula/Andreja/issues/10)
- **Source PR:** [#16](https://github.com/Jamula/Andreja/pull/16)
- **Framework owner:** Support lead
- **Decision owner:** Cyrus Jamula
- **Privacy decision package:** [Proposed feedback privacy, retention, and
  data-subject rights decision](../legal/feedback-privacy-retention-dsr.md)
- **Decision date:** 2026-08-30

The privacy package is now `feedback-privacy-v1.1` / `feedback-notice-v1.1`.
Cyrus's 2026-10-10 **AMEND and proceed** direction authorizes revision of transfer
and hold-record policy only; it is not approval or activation. Issue #155 was closed
through PR #172 and is now reopened; the policy gate remains unapproved. The
proposed nonrenewable seven-calendar-day interval starts at the original hold
expiry or metadata purge trigger. An executable scope-specific human/counsel
post-deadline disposition is a preactivation gate, not an indefinite retention
fallback; documented binding duties remain protected. Prior specialist
verdicts are historical; exact-revision review and a human approval are pending.

Cyrus directed that issue #10 close as the completed Phase 0 framework decision
and delegated schemas, UX, triage, retention proposals, abuse controls, tests,
metrics, and other implementation details to Support lead and the relevant
specialists. Only the consolidated gate packages listed in the
[gate matrix](#successor-gate-matrix) return to Cyrus for approval.

This framework defines how Andreja receives, protects, triages, routes, tracks,
publishes, resolves, verifies, and learns from feedback. It implements the
feedback direction in the ratified `docs/plan.md`. Acceptance of the framework
settles the lifecycle and execution boundaries below; it is not deployment or
launch approval and does not amend the plan.

Support lead owns the feedback lifecycle and the user-visible loop. Feature and
domain owners remain accountable for investigation and remediation. Security
vulnerabilities and suspected personal-data incidents leave the ordinary
feedback workflow immediately and use a private response path.

Phase 0 is local and paper research only. This document creates no cloud
account, subscription, free tier, trial, support commitment, legal basis, or
provider selection.

### Outcome

An implementation team can prepare the feedback and support capability without
reopening the lifecycle, minimization, consent, routing, tracking, publication,
closure, or evidence model, while every unresolved policy, provider, control,
capacity, and launch decision remains blocked behind a named successor issue.

An outsider verifies the outcome by tracing every requirement in this document
to either a validated framework decision or one of issues
[#155](https://github.com/Jamula/Andreja/issues/155),
[#156](https://github.com/Jamula/Andreja/issues/156),
[#157](https://github.com/Jamula/Andreja/issues/157), and
[#158](https://github.com/Jamula/Andreja/issues/158), with no unowned decision
left to an implementer.

### How to use this framework

| Reader | Start here | Required next step |
| --- | --- | --- |
| Product, UX, and implementation | Outcome, scope, validated decisions, `FeedbackEnvelope`, lifecycle, and acceptance evidence | Implement only within approved gate outputs; do not invent policy defaults |
| Privacy, legal, security, platform, and cost reviewers | Successor gate matrix and the sections mapped to their package | Produce one consolidated approve/amend/reject package in the linked issue |
| Quality and operations | Acceptance criteria, failure conditions, Phase 1B acceptance evidence, help, and runbooks | Record exact-revision evidence and every unavailable dependency |
| Cyrus | Gate matrix and issue decision records | Approve, amend, reject, de-scope, or stop each consolidated package |

Annotations in this document use **Validated** for a settled framework choice,
**Gate** for a choice that only the linked issue may approve, and **Blocked**
for behavior that must not activate until its dependencies and decision
authority are satisfied.

### Scope boundary

| In scope | Explicitly out of scope |
| --- | --- |
| Channel boundaries and normalization into one private lifecycle | General customer-service case management, live chat, and inbound support email |
| Versioned `FeedbackEnvelope`, minimization, diagnostics preview, and consent receipts | Collecting task, file, prompt, connector, identity, health, finance, or raw-log content by default |
| Tenant-less intake boundary, privacy screen, dedupe, severity, lifecycle, opaque tracking, publication preview/consent, verification, reopen, and aggregate support metrics | Provisioning a queue/store, selecting a provider, creating an account/free tier/trial, changing DNS/domain configuration, or spending money before the separately approved bounded evidence authorization or final launch decision |
| Outbound-only Phase 1B transactional-email requirements | Marketing, reminders, engagement analytics, targeted messaging, or using email as the only status/DSR route |
| Artifact, test, help, runbook, and decision gates | Collection, publication, production/public deployment, public claims, launch, support-time commitments, or external email outside the separately approved synthetic evidence exercise before the successor gates pass |

An adjacent capability is not implicitly included because it would make an
approved framework item easier to implement. Attachments, analytics, inbound
email, live chat, user profiling, public dashboards, and provider-specific
optimizations remain excluded unless a linked gate or a later approved issue
adds them explicitly.

### Validated framework decisions

| Decision | Settled direction |
| --- | --- |
| Private-first lifecycle | **Validated:** ordinary intake remains private through screening, sanitization, dedupe, preview, and dedicated publication consent |
| Data minimization | **Validated:** diagnostics and attachments default empty; prohibited personal, tenant, content, credential, and raw-log classes are not collected speculatively |
| Channel model | **Validated:** public, authenticated, repository, help-escalation, and private-incident routes keep distinct trust boundaries but normalize into the same controlled lifecycle |
| User status | **Validated:** the submitter receives opaque tracking and a safe non-repository status path; a GitHub link is supplementary |
| Publication | **Validated:** GitHub publication is optional, sanitized, exactly previewed, separately consented, and revalidated after material edits |
| Triage and closure | **Validated:** privacy screening precedes dedupe; security/privacy incidents leave ordinary triage; delivery is not verification; silence never becomes `Verified` |
| Transactional email | **Validated:** Phase 1B email is outbound-only, minimized, accessible, revocable, and never the sole tracking or DSR path |
| Metrics | **Validated:** only controlled aggregate support-quality measures are allowed; content, identifiers, profiling, cross-domain joins, ranking, targeting, pricing, moderation, and personalization are prohibited |
| Approval model | **Validated:** specialists own proposals and evidence; Cyrus approves only the consolidated gate packages and final residual-risk/launch disposition |

### Framework handoff acceptance criteria

| ID | Type | Binary criterion |
| --- | --- | --- |
| FH-1 | Behavioral | Every implementation issue identifies which framework section it implements and which successor gate outputs constrain it. |
| FH-2 | Behavioral | Every unresolved policy, provider, control, capacity, or launch choice is decided in exactly one gate issue in the matrix, not in implementation code or an unreviewed pull request. |
| FH-3 | Negative | Closing issue #10 or merging a documentation PR does not activate collection, publication, a provider, spend, deployment, launch, external email, or support-time commitments. |
| FH-4 | Negative | No executor substitutes a convenient provider default, retention period, legal basis, abuse threshold, tracking-secret policy, or service-level target for an approved gate decision. |
| FH-5 | Edge | If a gate output conflicts with this framework, execution stops and the conflict is escalated to Support lead and the gate owner; the narrower or more convenient interpretation does not win silently. |
| FH-6 | Edge | If a dependency is unavailable, failed, stale, or cannot be exercised in Phase 0, the evidence records `Blocked` or `Unavailable`; it never records success, skip, or an equivalent success-shaped fallback. |
| FH-7 | Dependency | Operational readiness issue #158 cannot receive a final proceed recommendation until #155, #156, and #157 contain explicit approved outputs, Cyrus has separately approved the bounded staging/evidence authorization, and the exact-release evidence satisfies all 14 Phase 1B scenarios. |
| FH-8 | Dependency | Only Cyrus's explicit recorded decision in the applicable gate issue can approve policy, provider/spend, residual risk, deployment stage, or launch; issue closure, label changes, pull-request merge, or specialist approval cannot substitute for it. |

The handoff is complete when FH-1 through FH-8 are true. Implementation and
launch remain separate outcomes governed by the successor issues.

### Goals

- Give every submitter a safe route and a non-enumerable tracking reference.
- Minimize collection and keep personal context out of GitHub, logs, metrics,
  notifications, and support tooling.
- Let a submitter understand status without requiring repository access.
- Prevent duplicate GitHub work while preserving every submitter's follow-up
  path.
- Require explicit preview and consent before sanitized content is published
  to GitHub.
- Close the loop with delivery evidence, user verification, and a reliable
  reopen path.

### Non-goals

- General customer-service case management, live chat, or inbound email.
- Marketing email, engagement analytics, lead scoring, or unrestricted
  business analytics.
- Public disclosure or investigation of vulnerabilities or data incidents.
- Numeric response-time, update-time, or resolution commitments before
  capacity and escalation coverage are approved.
- A permanent queue, email, anti-abuse, hosting, or analytics provider choice.

## Operating principles

1. **Private by default.** Intake is private until privacy screening,
   sanitization, a publication preview, and explicit publication consent are
   complete.
2. **Collect the minimum.** Task, file, prompt, connector, identity, family,
   health, finance, location, credential, token, and raw-log content is
   excluded by default.
3. **Consent is granular.** Optional diagnostics are independently selected,
   explained, and previewed. A single "send diagnostics" checkbox is not
   sufficient.
4. **Status is not a repository link.** An external submitter receives an
   opaque tracking experience and safe return-channel updates even while the
   repository is private.
5. **Priority is evidence-based.** Impact, affected users, severity,
   security/privacy risk, strategic fit, workaround, evidence, and cost matter;
   loudness and social reach do not.
6. **Delivery is not closure.** A delivered change is verified with the
   submitter or objective acceptance evidence. Lack of reply never becomes a
   false `Verified` state.
7. **Metrics remain support controls.** Aggregate feedback measures may improve
   the intake and support process; they may not silently become user profiling,
   advertising, or broad product/business analytics.

## Channels and boundaries

All ordinary channels normalize into the same private triage workflow. They do
not have the same authentication or data boundary.

| Channel | Entry and audience | Boundary and required behavior |
| --- | --- | --- |
| Public-site feedback | Product, website/docs, accessibility, sponsorship/sales, and general feedback from people without a GitHub or Andreja account | Posts only to the separately deployed tenant-less intake boundary. Shows its privacy notice and prohibited-content warning before collection. Never writes to an Andreja tenant or directly to GitHub. |
| Authenticated app feedback | Product feedback and support from a signed-in user | Uses the current tenant only to authorize the action and create a tenant-scoped pseudonymous reference. Shows the exact envelope and each selected diagnostic before submission. It does not include tenant content by default. |
| Repository contributor | Maintainers and eligible contributors with GitHub access | Uses repository issue forms only for sanitized, contribution-safe content. The repository is not a private support route. Personal content and private diagnostics are prohibited. |
| Help and support | Searchable help, known issues, status, guided diagnostics, and escalation | Resolves common questions without collecting a case. Escalation creates a normal private intake record; help search terms do not become feedback or analytics unless separately approved and minimized. |
| Private security/privacy | Vulnerabilities, suspected unauthorized access/disclosure, or personal-data incidents | Clearly separated from ordinary intake and never requires a public issue. Route metadata is minimal; investigation content remains in the approved restricted incident system. |

### Repository forms: current state and required evolution

The repository currently provides sanitized `bug`, `feedback`, `feature`, and
`decision` forms. Each warns against personal or connector content, and
`.github/ISSUE_TEMPLATE/config.yml` points vulnerability and data-incident
reports to the private security policy.

Before accepting broader contributor traffic, add or approve the plan-required
forms for documentation, security/privacy review requests that are safe to
discuss, connectors/skills, cost review, and retrospective actions. A
security/privacy *review request* may be public only when it contains no
vulnerability, incident, personal data, secrets, private diagnostics, or
exploitable detail. The private reporting route remains visually distinct on
every relevant form and help page.

## `FeedbackEnvelope`

`FeedbackEnvelope` is a versioned contract. Optional means "omit when not
needed," not "collect speculatively." Raw contact destinations remain outside
the envelope behind restricted references. A raw tracking secret is disclosed
only to the requester at issuance and is never persisted; the service stores
only its one-way verifier, the non-secret `trackingRef`, and necessary lifecycle
metadata.

| Field | Required | Purpose and constraints |
| --- | --- | --- |
| `schemaVersion` | Yes | Version of the envelope contract. |
| `feedbackId` | Yes | Internal random identifier. Never shown as the public tracking credential. |
| `sourceChannel` | Yes | `PublicSite`, `AuthenticatedApp`, `Repository`, `HelpEscalation`, or `PrivateIncidentRoute`. |
| `feedbackType` | Yes | Controlled category such as bug, product, docs/help, accessibility, feature, support, sponsorship/sales, or general. |
| `submittedAt` | Yes | Server-recorded receipt time. Do not infer location or time zone. |
| `contactPreference` | Yes | `NoFollowUp` or an approved safe return channel. Does not contain the address or account identifier. |
| `returnChannelRef` | Conditional | Restricted reference to separately encrypted contact data. Required only when follow-up is requested. |
| `subjectRef` | No | Source-scoped pseudonymous user reference. It must not be reusable across unrelated systems or exported to GitHub. |
| `tenantRef` | Authenticated only | Tenant-scoped pseudonymous reference used for authorization and routing. Public tenant-less intake must not create or accept this field. |
| `affectedSurface` | Yes | Controlled product, website, help, skill, connector, or contributor surface. |
| `affectedVersion` | No | User-visible release, build, or commit; no device or account fingerprint. |
| `summary` | Yes | Short user-authored description after prohibited-content warning. |
| `expectedOutcome` | No | Expected user-visible outcome. |
| `actualOutcome` | No | Actual user-visible outcome. |
| `reproduction` | No | Minimal sanitized steps; never task, prompt, file, message, or connector content. |
| `reportedImpact` | Yes | Submitter-described effect and whether a workaround exists. It does not set final severity. |
| `severity` | Yes after triage | Support lead-assigned severity using the rubric below. |
| `diagnostics` | No | Array of independently consented diagnostic fields. Empty by default. |
| `privacyClassification` | Yes after screen | Screening result and handling restrictions, not a copy of detected sensitive content. |
| `attachments` | No | Empty by default. Enabled only after the attachment controls and retention decision are approved. |
| `dedupeKey` | Yes after screen | Fingerprint derived only from normalized sanitized fields. Never uses contact, tenant, IP address, or raw content. |
| `relatedFeedbackIds` | No | Internal links for duplicates or split records. |
| `repositoryIssueRef` | No | Restricted mapping to a sanitized issue. External status does not depend on access to this reference. |
| `trackingRef` | Yes | Random, non-sequential display reference that reveals no tenant, user, category, severity, or repository number. |
| `correlationId` | Yes | Operational correlation identifier safe for content-free logs. It is not a tracking secret. |
| `status` | Yes | Lifecycle state defined below. |
| `statusReasonCode` | No | Controlled reason such as duplicate, declined, waiting for information, delivered, or unverified close. |
| `ownerRef` | Yes after triage | Team/role reference, not an individual's contact details. |
| `consentReceipts` | Conditional | Versioned receipts for diagnostics and GitHub publication, each with scope, notice version, time, and withdrawal state. |
| `retentionClass` | Yes | Approved schedule identifier. No schedule is selected until Phase 0 privacy/legal approval. |

### Field-level diagnostic consent

Each optional diagnostic is represented separately:

| Property | Requirement |
| --- | --- |
| `fieldName` | Stable allow-listed diagnostic name. Free-form diagnostic keys are rejected. |
| `purpose` | Plain-language reason the field helps investigate this feedback. |
| `valuePreview` | Exact value or a faithful redacted preview shown before consent. |
| `classification` | Sensitivity and handling label that enforces storage, access, publication, and retention behavior. |
| `selected` | `false` by default; the user must select the field independently. |
| `consentedAt` | Recorded only after the final preview is confirmed. |
| `noticeVersion` | Version of the explanation presented to the user. |

Initial allow-listed candidates are product version, client surface, local time
of occurrence, request correlation ID, and a bounded error code. Account
identifiers, IP addresses, device fingerprints, tenant names, URLs containing
identifiers, stack traces, request/response bodies, model inputs/outputs, and
raw logs are not initial diagnostics.

Changing the allow list, preview transformation, classification, purpose,
storage, or retention requires a privacy artifact and tests.

### Default exclusions

Client and server validation warns, blocks, or quarantines likely:

- Credentials, secrets, tokens, cookies, authorization headers, and recovery
  material.
- Names, direct identifiers, account addresses, precise locations, and tenant
  names not required for the return channel.
- Task, file, prompt, assistant, email, message, calendar, connector, and skill
  payload content.
- Family, relationship, health, finance, employment, benefits, insurance, and
  other sensitive personal context.
- Raw logs, traces, screenshots, archives, database exports, and arbitrary
  attachments.

Detection is a backstop, not permission to collect. A detected high-risk
submission is restricted and routed for private review; it is never copied into
an error log or a GitHub issue.

## Tenant-less public intake

Public intake is a separately deployed service and queue with no trust path to
an Andreja user data plane.

### Data flow

1. The independently deployed public/help site serves the form without Andreja
   app cookies, user tokens, or access to tenant data.
2. Before collection, the form presents the current privacy notice, prohibited
   content, optional return-channel purpose, publication behavior, retention
   statement, and access/delete route.
3. Client validation minimizes the payload and leaves diagnostics and
   attachments empty.
4. The tenant-less endpoint enforces size, schema, origin, rate, and abuse
   controls; performs secret and high-risk-content screening; and returns the
   same non-revealing response for accepted or quarantined submissions.
5. The service stores the envelope, contact record, consent receipts, non-secret
   `trackingRef`, one-way receipt-secret verifier, and only metadata necessary
   for expiry, throttling, recovery, rotation, and revocation as separately
   protected records. The raw receipt secret is disclosed only to the requester
   at issuance and is never persisted. It enqueues only an internal `feedbackId`
   and content-free correlation metadata.
6. Support lead accesses the private triage view through least-privilege
   authorization. No direct database or queue browsing is the normal support
   workflow.
7. Any GitHub issue is produced only from a separately saved sanitized draft
   after dedupe, preview, and publication consent.

### Privacy and security controls

- No tenant identifier is accepted, generated, inferred, or used as a
  partition key.
- Encryption in transit and at rest, key ownership/rotation, data residency,
  subprocessors, and administrative access require reviewed Phase 0 decisions.
- Contact destinations are separately encrypted and access-logged. Triage
  views display only the chosen channel and a masked destination until a
  message must be sent.
- Least-privilege roles separate triage, restricted privacy/security review,
  system administration, and aggregate metric access.
- Content is absent from application logs, traces, metrics, alert payloads,
  queue metadata, and email-provider metadata.
- Backups, replicas, exports, quarantines, and dead-letter handling inherit the
  record's classification and deletion requirements.
- Failure messages do not confirm whether a person, address, tracking
  reference, duplicate, incident, or internal issue exists.
- Accessibility is not traded for anti-bot friction; an accessible alternative
  and recovery path are required.

### Notice, retention, and data-subject requests

The tenant-less notice must name the controller/owner, purposes, fields,
optional fields, recipients, publication possibility, approved legal
basis/consent result, retention schedule, security contact, and access,
correction, deletion, objection, and consent-withdrawal routes. Those routes
must cover both submitters and non-user subjects: people identified, described,
or otherwise represented in a submission or publication who did not submit it
and may have no Andreja account, GitHub account, return channel, or tracking
receipt. Legal research lead and Privacy lead must review the legal-basis/consent and notice
decisions; this framework does not select them.

Every storage class has an approved retention trigger and purge behavior for
active records, closed records, contact data, consent receipts, quarantines,
backups, email delivery events, abuse evidence, and aggregate metrics. No
indefinite default is allowed. The schedule and any legal/security hold
exceptions are Phase 0 decisions.

A submitter can request access, correction, or deletion using the tracking
receipt plus an approved proof mechanism, or the verified return channel when
one was supplied. A non-user subject can invoke the same rights through a
private route without an account or tracking receipt. Each route uses
proportionate identity and relationship proof for the requested action, avoids
collecting new sensitive evidence when a less intrusive method suffices, and
does not reveal the submitter, unrelated people, or whether a record exists
beyond the approved response.

When submitter and non-user-subject instructions conflict, or a request
intersects another person's rights, a legal/security hold, incident evidence,
or an unsafe disclosure risk, processing and publication of the disputed
content remain restricted while Privacy lead and Legal research lead apply the approved
conflict rule. The decision records the controlling reason, partial
access/correction/deletion or redaction result, denial basis, appeal route,
backup/derived-store propagation, completion evidence, and a safe response.
Implementation does not choose a winner or default to the submitter.

The runbook records identity/proof decisions, request status, approved
exception, propagation to backups/derived systems, completion evidence, and a
safe response. Never place the request or its evidence in a GitHub issue.

Deletion removes or irreversibly disassociates contact and source records and
propagates to permitted derived stores. It also removes or redacts a non-user
subject's personal data from controlled private and public artifacts unless an
approved exception requires a narrower result. A previously consented public
GitHub issue is a separate public artifact; the publication preview must
explain the limits of later retraction, copies, notifications, and forks.

If personal data is published to GitHub accidentally or outside the approved
preview and consent, the publisher stops, the affected route is suspended, and
authorized responders promptly remove or redact controlled issue, comment, and
attachment content without reproducing it in a public incident record. They
preserve only minimized incident evidence, notify the private incident owner,
assess required subject/regulatory notice, seek cache or search-index removal
where available, and record residual copies, notifications, forks, or other
limits that Andreja cannot retract.

## Abuse and unsafe-content handling

Controls are layered and purpose-limited:

- Per-endpoint and coarse network rate limits, bounded payloads, timeouts, and
  concurrency limits.
- Accessible bot challenge or equivalent risk control only when evidence
  justifies it; no advertising tracker or cross-site behavioral profile.
- Schema allow lists, text/attachment type allow lists, archive rejection,
  malware scanning where attachments are later enabled, and secret/high-risk
  content detection.
- Duplicate and burst detection using sanitized fields and short-lived,
  protected abuse signals rather than durable user fingerprinting.
- Queue backpressure, quarantine, dead-letter limits, cost caps, and a
  documented degraded mode that does not silently lose accepted records.
- Restricted review for threats, harassment, illegal content, vulnerability
  details, and suspected personal-data incidents.
- Block, appeal, evidence retention, and law-enforcement/counsel escalation
  rules approved before launch.

Abuse controls never downgrade a suspected vulnerability or data incident into
ordinary spam, and rejected submissions never echo sensitive input.

## Privacy screening and deduplication

### Privacy screen

Support lead or an authorized restricted reviewer:

1. Checks the category and private-route triggers.
2. Removes or restricts prohibited content without copying it elsewhere.
3. Confirms every diagnostic has a valid field-level consent receipt.
4. Produces a minimal sanitized working summary.
5. Assigns the enforced privacy classification and handling route.
6. Records only controlled reason codes for redaction or restriction.

Security/privacy incident content is not investigated in this workflow.
Support lead sends the safe acknowledgment and hands the restricted reference to the
approved incident owner.

### Dedupe before GitHub

Deduplication occurs after privacy screening and before issue drafting:

1. Compute a candidate key from controlled category, affected surface,
   compatible version range, normalized sanitized outcome, and bounded error
   code where consented.
2. Search active and recently resolved private feedback plus sanitized
   repository issues. Do not compare contact data, tenant identifiers, IP
   addresses, or excluded content.
3. Have Support lead confirm the match; similarity alone does not merge records.
4. Link the new `feedbackId` to the canonical work item while preserving its
   own tracking reference, contact preference, consent receipts, and
   verification opportunity.
5. Explain the duplicate decision through the safe return channel. Never send
   an inaccessible private GitHub link as the status experience.

If one report contains independently actionable outcomes, split private child
records before publication. If records were incorrectly merged, unlink and
retriage them without losing status history.

## Severity and escalation

Severity describes user impact and routing urgency, not a promised response or
resolution time.

| Severity | Definition | Route |
| --- | --- | --- |
| `S0 Restricted` | Suspected vulnerability, unauthorized cross-tenant access, secret exposure, or personal-data incident | Stop ordinary triage; acknowledge without detail and hand to the approved private security/privacy incident route. |
| `S1 Critical` | Widespread unavailability, unrecoverable data loss/corruption, critical accessibility barrier, or severe safety/user-agency failure without a viable workaround | Escalate to Support lead, the accountable domain owner, operations, Quality lead, and the applicable security/privacy lead. Cyrus decides extraordinary prioritization. |
| `S2 High` | Major supported outcome blocked for one or more users, repeated data-integrity risk, or serious accessibility failure; workaround absent or unsafe | Route promptly to the domain owner with acceptance and failure-path evidence. |
| `S3 Normal` | Material defect, documentation/support gap, or degraded outcome with a reasonable workaround | Normal triage and prioritization. |
| `S4 Improvement` | Feature request, usability improvement, question, or low-impact documentation suggestion | Route to the appropriate portfolio or help backlog after dedupe. |

Support lead may raise or lower severity when evidence changes and communicates the
reason. Security/privacy classification overrides ordinary severity handling.
Numeric escalation and aging thresholds are Phase 0 capacity decisions.

## Lifecycle and communication

### State model

The canonical lifecycle is:

`Received` -> `PrivacyScreened` -> `Acknowledged` ->
`NeedsInformation` or `Triaged` -> `Planned` / `InProgress` / `Declined` /
`Duplicate` -> `Delivered` -> `Verified` -> `Closed`

Rules:

- `Received` means durable acceptance into the correct private boundary, not
  merely an HTTP success.
- `PrivacyScreened` is required before ordinary staff access, dedupe, or
  publication drafting.
- `Acknowledged` records the opaque tracking reference and safe return route.
- `NeedsInformation` asks only for the minimum missing evidence and repeats
  prohibited-content guidance.
- `Triaged` records severity, route, owner, dedupe result, and next-decision
  reason.
- `Planned` and `InProgress` communicate intent, not a delivery date.
- `Declined` provides a reason and conditions that could justify
  reconsideration.
- `Duplicate` retains an independent status subscription and verification path.
- `Delivered` includes release, help, or remediation evidence and known
  limitations.
- `Verified` requires explicit submitter confirmation or documented objective
  acceptance evidence. Silence is never verification.
- `Closed` records a reason such as verified, unverified after an approved
  follow-up window, declined, duplicate-following-canonical, withdrawn,
  deleted, or unable-to-contact.

`NeedsInformation`, `Declined`, `Duplicate`, `Delivered`, and `Closed` can
return to `Triaged`. A submitter can request reopen through the tracking
experience or safe return channel. Support lead records the new evidence, confirms or
rejects reopen with a reason, and never requires a new public disclosure.

### Opaque tracking

- `trackingRef` is random, non-sequential, non-semantic, and contains no
  repository, tenant, user, severity, or category information.
- A status lookup requires a separate receipt secret containing at least 128
  bits of cryptographically secure random entropy, or a verified return
  channel. The display reference alone is not an authenticator.
- The raw secret is disclosed only once to the requester at issuance and is
  never persisted or recoverable from any system. Only a one-way verifier, the
  non-secret `trackingRef`, and metadata strictly necessary for expiry,
  failed-attempt throttling, recovery, rotation, and revocation may be stored.
- The raw secret never appears in a URL path, query, fragment, browser history,
  referrer, log, trace, metric, alert, queue field, provider metadata, backup,
  replica, export, analytics dataset, or support tool.
- Rotation and recovery require the approved proof mechanism or verified return
  channel, issue a new secret, and atomically revoke the old verifier. Recovery
  never reveals whether a record exists before proof succeeds, and a failed
  rotation leaves exactly one previously valid credential valid.
- Verify, reopen, recovery, rotation, and other state-changing requests require
  CSRF protection for browser sessions, single-use or nonce-bound replay
  protection, origin validation, and idempotency rules that cannot duplicate a
  state transition.
- The external view exposes only safe coarse status, last safe update,
  information requested, public release/help links, and reopen/verify actions.
- Internal owners, private issue numbers, security classifications, other
  reporters, dedupe counts, and restricted evidence are not exposed.
- Negative tests prove that a secret or authenticated session for one record,
  tenant, or tenant-less boundary cannot read or mutate another record, tenant,
  or boundary; tests include guessed references, replay, CSRF, stale verifiers,
  concurrent rotation, recovery, and identifier collisions.
- Rotation, recovery proof, failed-attempt throttling, expiry, revocation, and
  verifier retention are Phase 0 decisions and must have test evidence.

### Safe return channels

The user chooses no follow-up or an approved channel. Messages:

- Include the tracking reference, current safe status, required action, and
  public help/release/status links.
- Never include the original submission, diagnostics, private GitHub URL,
  tenant name, sensitive classification, or another submitter's information.
- Use content-free delivery logs keyed by correlation ID.
- Respect channel revocation, bounce/complaint suppression, and approved
  essential-notification rules.
- Provide a non-email way to view status and request access/delete.

## GitHub publication

Publication is optional and never required to receive support.

The configurable publication target defaults to `Jamula/Andreja`. Implementations
must accept the repository owner and name through deployment configuration rather
than compile a personal account into the publisher. An override must identify an
approved repository with equivalent privacy, security, and retention controls;
tests must cover both the canonical default and an override.

1. Complete privacy screening, private incident routing, and dedupe.
2. Create a sanitized draft containing only the proposed title, body, labels,
   acceptance evidence, and safe source reference.
3. Show the submitter the exact GitHub preview plus a plain-language warning
   that the content may become visible to repository collaborators now and to
   the public if repository visibility changes. Explain the limits of later
   withdrawal.
4. Obtain a dedicated, versioned publication consent receipt. Diagnostic
   consent, contact consent, terms acceptance, or a general privacy checkbox
   cannot substitute for publication consent.
5. Revalidate the unchanged draft immediately before creation. Any material
   edit requires a new preview and confirmation.
6. Create or update the GitHub issue through an app-owned, least-privilege
   grant. Never expose a user credential or let an intake caller invoke GitHub
   directly.
7. Store the restricted mapping privately. The GitHub issue contains no
   `feedbackId`, tracking secret, contact reference, tenant reference, raw
   diagnostic, or personal content.
8. Return status through the opaque experience. A GitHub link is supplementary
   only when the submitter can safely access it.

Consent may be withdrawn before publication. Post-publication handling follows
the approved correction/redaction/removal procedure and cannot promise removal
from notifications, caches, clones, or forks.

## Routing and ownership

### Routing

| Feedback class | Accountable destination |
| --- | --- |
| Product/domain behavior | Relevant feature or domain owner |
| Public site, help, accessibility | UX lead, with Quality lead for accessibility evidence |
| Platform/channel operations | Operations lead |
| Assistant, skills, semantic graph, federation | Assistant and skills lead or the named capability owner |
| Non-conflict-class security vulnerability or technical incident | Security lead through the private incident process |
| Non-conflict-class privacy/consent or suspected data incident | Privacy lead, with Security lead and Legal research lead as required, through the private process |
| Conflict-class report, including a security or privacy incident | Directly to appointed qualified external counsel or an appointed independent reviewer; no Cyrus-mediated intake or triage; specialist participation only as the appointed recipient determines. Unavailable until the recipient is appointed and a direct contact method is verified. |
| Non-privileged legal, IP, or regulatory research | Legal research lead for research and counsel-ready questions only; not legal advice, privilege, or a privileged channel |
| Legal advice, privilege-sensitive handling, or a legal/IP report involving a conflict class | Appointed qualified external counsel; if the matter names Cyrus or presents an actual, potential, or perceived conflict, no Cyrus-mediated intake or access |
| Cost, sponsorship, or sustainability | FinOps lead; Marketing lead joins for approved public/community communication |
| Quality, regression, or release evidence | Quality lead |
| Portfolio priority or cross-owner conflict | Product lead; Cyrus retains final human accountability |

### RACI

| Activity | Responsible | Accountable | Consulted | Informed |
| --- | --- | --- | --- | --- |
| Ordinary intake operation, acknowledgment, privacy screen, dedupe, tracking, and closure for non-conflict-class reports | Support lead | Support lead | Privacy lead, Security lead, UX lead, Operations lead as applicable | Submitter |
| Feature investigation and remediation | Assigned delivery team | Feature/domain owner | Support lead, Quality lead, applicable specialists | Submitter |
| Confirmed non-conflict-class security vulnerability/incident handling | Approved incident responders | Security lead | Privacy lead, Legal research lead, Operations lead, Quality lead | Support lead and Cyrus on a need-to-know basis; never use this row for a conflict-class report |
| Confirmed non-conflict-class privacy/consent/data-incident handling | Approved privacy/incident responders | Privacy lead | Security lead, Legal research lead, Operations lead, Quality lead | Support lead and Cyrus on a need-to-know basis; never use this row for a conflict-class report |
| Conflict-class report handling (unavailable until recipient appointment and direct-contact verification) | Appointed qualified external counsel or appointed independent reviewer | The appointed recipient | Qualified specialists only as the appointed recipient determines | Reporter and other parties only as the appointed recipient or law authorizes; Cyrus is excluded |
| Acceptance and regression evidence | Delivery team and Quality lead | Quality lead | Domain owner, Support lead, submitter where safe | Cyrus |
| Help, known-issue, and release-content update | Domain owner and UX lead | Domain owner | Support lead, Quality lead, Marketing lead when public claims apply | Submitters following the item |
| Feedback metric definitions and quality | Support lead and Quality lead | Support lead | Privacy lead, Security lead, FinOps lead, Product lead | Cyrus |
| Numeric targets, retention, legal basis, provider, and launch approval | Named artifact owners | Cyrus | Support lead, Privacy lead, Security lead, Legal research lead, Quality lead, Operations lead, FinOps lead | Relevant delivery owners |

RACI does not grant broad access to feedback content. Each participant receives
only the minimum sanitized information needed for the assigned action.
A report that names Cyrus or creates an actual, potential, or perceived conflict
for him routes directly to appointed qualified external counsel or an appointed
independent reviewer, without Cyrus-mediated intake or triage. Cyrus has no
access to its contents, investigation, findings, remediation, or retaliation
decisions. Until that recipient is appointed and a direct contact method is
verified, the conflict-class reporting capability remains unavailable: do not
represent it as available or accept or process conflict-class reports through
ordinary intake. Legal research lead may prepare non-privileged research and counsel-ready
questions but is not counsel, does not create privilege, and does not operate a
privileged channel.

## Phase 1B minimal transactional email

Phase 1B email is outbound only for acknowledgments, safe status updates,
information requests, delivery evidence, and verify/reopen prompts. General
inbound support email, reminders, marketing, and product messaging remain
outside this scope.

Minimum requirements:

- An approved sender identity and domain with SPF, DKIM, DMARC, and alignment
  evidence before external sending.
- Plain-text and accessible HTML forms with equivalent meaning, honest sender
  identity, stable subject conventions, locale handling, and no tracking
  pixels.
- No feedback body, diagnostic, tenant name, private issue link, or sensitive
  classification in subject, body, headers, templates, provider tags, or
  delivery metadata.
- Idempotent sends, bounded retries, provider timeout/failure handling, and a
  content-free message correlation ID.
- Bounce, block, complaint, and suppression processing; approved handling for a
  previously chosen channel that becomes unsafe or unavailable.
- Address verification and change/revocation controls that do not reveal
  whether a feedback record exists.
- Delivery-event minimization, access controls, retention/purge, export/delete
  propagation, audit, cost caps, and reconciliation evidence.
- Abuse controls for address bombing, repeated notifications, template
  injection, header injection, tracking-reference guessing, and queue replay.
- A visible non-email tracking and DSR path.

Phase 0 must decide the provider, sender/domain, legal and consent posture,
essential-notification policy, data residency/subprocessors, retention, volume
caps, cost envelope, support ownership, and bounce/complaint escalation. No
provider is implied by this framework.

## Help and runbook requirements

### Canonical help content

Before Phase 1B acceptance, publish reviewed, versioned, searchable, accessible
content for:

- What each feedback route is for and what must never be submitted.
- How public tenant-less and authenticated intake differ.
- What diagnostics are available, why each is useful, and how preview/consent
  works.
- How opaque tracking, safe status, verify, reopen, access, correction,
  deletion, and consent withdrawal work.
- When content may become a GitHub issue and what public consent means.
- How to report a vulnerability or suspected personal-data incident privately,
  including `security.txt`.
- Known issues, release notes, availability status, guided troubleshooting, and
  escalation.
- Supported return channels and the limited role of transactional email.

Each page has an owner, product/version applicability, last review date,
revalidation trigger, privacy/security/public-claim reviewer where applicable,
and tested links. Product behavior is incomplete until matching help and
scenario evidence are updated.

### Required runbooks

- Intake health, queue backlog, backpressure, quarantine, dead-letter, and
  recovery without content exposure.
- Privacy screening, restricted-content handling, and safe redaction.
- Private vulnerability and personal-data-incident handoff.
- Dedupe, split, incorrect-merge recovery, and canonical issue changes.
- GitHub preview/consent, grant failure, publication correction, and unsafe
  publication removal.
- Opaque tracking verifier custody, atomic rotation/revocation, recovery proof,
  replay/CSRF defense, cross-tenant isolation, and suspected enumeration.
- Return-channel verification/revocation and transactional-email
  bounce/complaint/suppression.
- Access, correction, deletion, objection, consent withdrawal, hold exception,
  and backup/derived-data propagation.
- Abuse escalation, appeal, cost protection, and accessible challenge recovery.
- Status aging, ownership transfer, decline, delivery, verification, unverified
  closure, and reopen.
- Metric generation, privacy threshold failure, access review, purge, and
  unauthorized-use response.

Every runbook names an owner, approver, trigger, prerequisites, least-privilege
access, safe evidence, escalation path, rollback/stop condition, drill cadence,
and last successful exercise. Numeric cadence and response targets remain
Phase 0 decisions.

## Metrics and use restrictions

Allowed support-quality measures are:

- Counts by controlled source, type, safe surface, severity, lifecycle state,
  and aggregate theme.
- Time to privacy screen, acknowledgment, triage, owner assignment, delivery,
  verification, and closure.
- Aging, reopen rate, duplicate rate, incorrect-merge rate, information-request
  rate, delivery-to-verification rate, and unverified closure rate.
- Help success/deflection, known-issue usefulness, accessibility outcomes, and
  submitter-provided outcome quality or satisfaction.
- Privacy-screen restriction rate, diagnostic-selection rate by allow-listed
  field, publication-consent rate, DSR completion, abuse-control errors, and
  safe delivery/bounce/complaint rates.

Controls:

- Maintain a metric catalog with purpose, decision/use case, owner, definition,
  numerator/denominator, source fields, classification, aggregation threshold,
  freshness, quality checks, access, retention, and deletion behavior.
- Generate metrics from controlled classifications and events, not feedback
  text, attachments, contact data, tenant identifiers, tracking secrets, raw
  diagnostics, IP addresses, or user-level timelines.
- Apply approved minimum-group and time-bucket thresholds. Suppress small
  groups rather than exposing them as zero or a precise count.
- Prohibit joins to personal task/profile data, assistant prompts, connector
  data, advertising identifiers, company accounting, or unrestricted product
  telemetry.
- Keep support metrics separate from FinOps lead's financial ledger and any future
  business/product analytics platform.
- Do not rank, target, price, moderate, or personalize users from feedback
  behavior.
- Start public-site analytics off. A future analytics purpose, field list,
  retention, consent/legal basis, and opt-out require separate approval.
- New uses and exports require purpose review; convenient availability is not
  authorization.

Dashboards beyond restricted operational support views remain deferred until
the plan's business/product analytics gates are met.

## Bounded pre-launch staging and evidence authorization

Exact-release controlled-live and transactional-email evidence may be collected
before the final launch review only under a separately recorded **Evidence
Authorization** in issue
[#158](https://github.com/Jamula/Andreja/issues/158). Cyrus Jamula is the sole
approval authority. Issue state or closure, labels, pull-request merge,
specialist verdicts, or approval of #155-#157 do not create this authorization.

The authorization is binary and independently revocable. It must record:

- Explicit approved outputs from #155, #156, and #157 as prerequisites; the
  exact release commit and immutable artifact digest under test; Operations lead as
  staging operator; Quality lead as evidence custodian; Security lead and Privacy lead as
  security/privacy stop authorities; and the named reviewers and approvers.
- An allowlisted inventory of non-production accounts, providers, regions,
  resources, queues, stores, keys, sender identities, and dedicated staging DNS
  records. No production tenant, production credential, public intake route,
  public search indexing, or generally reachable launch endpoint is permitted.
- Synthetic records only, with no real user, tenant, contact, support, security,
  incident, or DSR data. Transactional email may go only to named,
  verifier-controlled test recipients, from the authorized non-production
  sender, within an explicit message cap; no user or public mailing is allowed.
- A start time, an expiry no later than 14 days after issuance, the exact spend
  cap already bounded by #157, hard resource/message/cost stops, credential
  custody, content-free observability, and automatic denial after expiry.
- Immediate revocation and containment on scope drift, real-data contact,
  isolation failure, unauthorized recipient/domain, cost-cap breach, credential
  compromise, or failed security/privacy control. Cyrus may revoke at any time;
  Security lead, Privacy lead, and Operations lead may stop the exercise within their named
  containment authority without converting that stop into a launch decision.
- Teardown, key revocation and receipt-secret verifier revocation, DNS/sender
  removal, queue/store purge, provider cancellation or disablement, cost
  reconciliation, and content-free completion evidence before the final
  readiness packet is presented.

This authorization permits only the enumerated temporary staging exercise. It
does not authorize collection from users, production/public deployment,
publication, external support commitments, general email, or launch. Any
extension, resource substitution, recipient expansion, artifact change, or
expiry requires a new explicit Evidence Authorization from Cyrus.

## Phase 1B acceptance evidence

Phase 1B may claim this framework is implemented only when automated tests,
reviewed artifacts, and a controlled-live exercise performed under the bounded
Evidence Authorization demonstrate:

1. A public submitter without Andreja or GitHub credentials receives an opaque
   tracking receipt; the record exists only in the tenant-less boundary and no
   user data-plane record, cookie, token, or GitHub issue is created.
2. Authenticated intake defaults every diagnostic off, previews each selected
   field and purpose, records independent consent, and proves tenant isolation.
3. Default-exclusion tests block or restrict representative secrets, prompts,
   task/file/connector content, raw logs, and sensitive personal context
   without echoing them into logs, traces, metrics, alerts, or errors.
4. Submitter and non-user-subject access, correction, deletion, objection, and
   consent-withdrawal exercises work without an Andreja or GitHub account.
   Tests cover a non-user subject with no tracking receipt or return channel,
   proportionate identity/relationship proof, conflicting instructions,
   non-disclosure of submitters and unrelated people, restriction while a
   conflict is decided, denial/partial-response appeal, and propagation to
   approved derived stores, delivery records, public-artifact
   deletion/redaction, and backup handling.
5. Abuse, burst, replay, enumeration, oversized-payload, injection, unsafe
   attachment, queue-failure, and accessible-alternative scenarios fail safely
   within approved cost and availability bounds.
6. Two sanitized reports dedupe before GitHub; each tracking reference retains
   independent status, follow-up, reopen, and verification.
7. GitHub publication shows the exact final preview, requires dedicated
   consent, invalidates consent after a material edit, and publishes no private
   identifiers, diagnostics, contacts, or tracking secrets. An accidental or
   unauthorized publication exercise suspends the publisher and affected route;
   removes or redacts controlled issue, comment, and attachment content; creates
   no public incident or DSR evidence; preserves only minimized private evidence;
   routes notification and legal assessment; seeks available cache/index
   removal; and records copies or forks that cannot be retracted.
8. A vulnerability and a suspected personal-data incident use the private
   route, expose no public issue, and produce only a safe ordinary-workflow
   acknowledgment.
9. An external submitter follows status, receives help/release evidence, and
   verifies or reopens the outcome without repository access. A private GitHub
   link is never the only status.
10. Every lifecycle transition, ownership transfer, decline, duplicate,
    delivered, verified, unverified close, and reopen path has authorization,
    audit, notification, and failure-path evidence.
11. Minimal outbound email to the authorization's verifier-controlled recipient
    allowlist passes identity/alignment, accessibility, idempotency,
    bounce/complaint/suppression, abuse, privacy, retention, cost, and
    provider-failure tests without message or metadata content leakage.
12. Aggregate metrics reconcile to controlled test records, suppress
    disallowed small groups, contain no content or direct/pseudonymous
    identifiers, and cannot be joined through the supported interface to
    product or financial data.
13. Canonical help, known-issue, status, private-reporting, tracking, DSR,
    publication-consent, and verify/reopen content passes accessibility, link,
    ownership, version, and stale-page checks.
14. The required runbooks are reviewed and exercised with content-free
    evidence, and each unresolved failure has a blocking issue and owner.

Support lead, Privacy lead, Security lead, Quality lead, and Cyrus review the evidence appropriate to
their roles. Cyrus approves the Phase 1B launch decision and residual risks.

## Successor gate matrix

A gate is complete only when its linked issue's binary criteria and required
reviews are complete and Cyrus records the named decision. Closing a gate issue
is administrative state only and never substitutes for that decision. `Open`
means the package is not approved and every behavior it controls remains
blocked.

| Gate package | Tracking issue | Accountable owner | Dependencies | Status and authority |
| --- | --- | --- | --- | --- |
| Privacy, legal, retention, and DSR | [#155](https://github.com/Jamula/Andreja/issues/155) | Privacy lead, with qualified counsel; Product lead independently revises the rejected retention gate | Framework #10; descriptive baselines #116/PR #117 | **AMEND / Blocked.** Issue #155 is reopened after merge #172 without approval. Cyrus authorized the v1.1 amendment, not policy acceptance. The single seven-calendar-day interval cannot operate until human/qualified-counsel post-deadline disposition is authorized; silence cannot renew retention and binding duties remain protected. Exact-revision approval and counsel confirmation remain pending for roles, basis/consent, notice, retention, rights/conflicts/propagation, transfers, holds, and public-artifact remediation. No activation is authorized. |
| Security, abuse, tracking, and incident routing | [#156](https://github.com/Jamula/Andreja/issues/156) | Security lead, with Operations lead | Framework #10; intake-specific privacy outputs from #155 | **Open / Blocked.** Cyrus accepts or rejects the consolidated control set and residual security risk. |
| Platform, vendor, residency, transactional email, and cost | [#157](https://github.com/Jamula/Andreja/issues/157) | Operations lead, with FinOps lead | Approved requirements from #155 and #156; Phase 0 $0/no-cloud rule | **Open / Blocked.** Cyrus approves architecture/provider/cost choices and any separately bounded budget; the issue itself authorizes no account or spend. |
| Operational readiness, commitments, evidence, and launch | [#158](https://github.com/Jamula/Andreja/issues/158) | Support lead, with Quality lead | Approved outputs from #155-#157; a separate Cyrus-approved bounded Evidence Authorization; canonical help may be delivered through [#93](https://github.com/Jamula/Andreja/issues/93); exact-release evidence for all 14 scenarios | **Open / Blocked.** Cyrus separately authorizes the temporary staging exercise, then alone records proceed, extend-learning, de-scope, or stop and any residual-risk/launch approval. Neither decision implies the other. |

### Decision coverage and handoffs

| Decision or artifact | Owning gate | Required handoff |
| --- | --- | --- |
| Controller/processor roles, lawful basis/consent, notice, retention, submitter and non-user-subject DSR proof/conflicts, holds, backups/derived stores, and public-artifact handling/remediation | #155 | Explicitly approved requirements and tests to #156, #157, and #158 |
| Intake data-flow, threat/abuse model, anti-abuse thresholds, evidence/appeal/degraded mode, verifier-only tracking-secret lifecycle, replay/CSRF and cross-tenant isolation controls, incident route, and attachment prohibition/control set | #156 | Approved controls and negative-test requirements to #157 and #158 |
| Tenant-less topology, encryption/key integration, residency, subprocessors, backups, restricted access, provider/sender/domain, delivery events, cost caps, and exit path | #157 | Approved architecture, provider terms, and bounded cost controls to #158 |
| Bounded staging authorization; numeric support/DSR targets; staffing and restricted coverage; metrics thresholds; testing matrix; canonical help; exercised runbooks; residual risks; and launch recommendation | #158 | One independently approved, expiring Evidence Authorization; one exact-revision evidence packet; and a separate explicit launch recommendation to Cyrus |

Provider-specific work and any managed deployment wait for the separate Phase
1B budget, legal, isolation, SLO, and human approvals required by the ratified
plan. Work may proceed in parallel only when it does not guess or pre-empt a
dependency's decision.

## Failure and escalation conditions

| Signal | Required response | Owner |
| --- | --- | --- |
| An implementation needs an unapproved legal basis, retention period, provider term, control threshold, support target, or launch exception | **Stop.** Record the open choice in its existing gate issue; do not create a local default or duplicate decision issue. | Support lead and the gate owner |
| Feedback content, contact data, diagnostics, tracking secrets, incident details, or DSR evidence reaches GitHub, logs, metrics, alerts, queue metadata, or provider metadata outside the approved contract | **Contain and escalate privately.** Suspend the affected route and follow the approved incident process; do not investigate publicly. | Security lead or Privacy lead |
| Accepted records can be silently lost, duplicated without independent status, enumerated, or disclosed through response differences | **Block activation.** Treat the behavior as a failed security and operational-readiness criterion. | Security lead, Support lead, and Quality lead |
| A provider, region, subprocessor, sender, cost unit, quota, or cancellation path cannot be evidenced | **Stop provider selection.** Keep Phase 0 paper/local and return the gap to #157. | Operations lead and FinOps lead |
| A controlled-live exercise lacks an unexpired Evidence Authorization, exceeds its resource/recipient/time/spend scope, touches real data, or cannot prove teardown | **Stop and contain.** Revoke access, preserve only content-free evidence, and return to #158 for a new explicit Cyrus decision; never treat partial evidence as launch approval. | Operations lead, Quality lead, Security lead, and Privacy lead |
| Capacity cannot support a proposed public commitment or a required runbook has no owner/exercise evidence | **Do not publish the commitment or recommend launch.** De-scope or extend learning in #158. | Support lead and Quality lead |
| A specialist verdict conflicts with another gate or the framework | Record the conflict and alternatives in both affected issues; Cyrus resolves the consolidated tension. | Gate owners; Cyrus decides |

## Assumptions and revision triggers

| Assumption | Confidence | Invalidation signal |
| --- | :---: | --- |
| The five channel classes can normalize into one lifecycle without erasing their trust-boundary differences. | High | A channel requires lifecycle states or disclosure behavior incompatible with the common contract. |
| Opaque tracking plus an approved proof mechanism can support account-free status and DSR without making the display reference an authenticator. | Medium | Threat testing cannot meet both recovery/accessibility and enumeration-resistance criteria. |
| Outbound-only transactional email can remain content-minimized and optional. | Medium | A viable provider or operational model requires sensitive content, tracking, inbound case handling, or email-only access. |
| Aggregate support metrics can be useful without content, identifiers, or cross-domain joins. | Medium | The approved operational questions cannot be answered within the prohibited-use and minimum-group rules. |

Revise this framework, rather than silently widening an implementation, when:

1. a gate proves that a validated lifecycle decision is infeasible or internally
   conflicting;
2. a new channel, recipient, diagnostic, attachment class, public destination,
   metric use, or return channel is proposed;
3. privacy, legal, security, provider, residency, accessibility, or cost
   evidence invalidates an assumption above;
4. the plan changes the Phase 0 $0/no-cloud boundary, Phase 1B scope, or final
   decision authority; or
5. an exercised failure path shows that accepted records, incident routing,
   tracking, DSR, publication consent, or closure cannot meet the stated
   criteria.

Revision never retroactively authorizes collection or processing. The affected
route remains blocked until the revised framework and gate outputs are
approved.

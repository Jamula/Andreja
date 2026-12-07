# ADR 0000: Ratify the Andreja platform plan

- **Status:** Accepted
- **Date:** 2026-08-23
- **Approver:** Cyrus Jamula
- **Plan:** [`docs/plan.md`](../plan.md)
- **Accepted Plan SHA-256:** `e2044133f47deba7dcbbd4d931f2ec0e9a866432726d982182617716f7abfad2`
- **Current proposed Plan SHA-256:** `df02ca0fc18740469bc0a612c0ce0a1baa5f11ea5c146402b16df7faa5099fb2`
- **Accepted plan content:** [PR #202](https://github.com/Jamula/Andreja/pull/202)
  at merge commit
  [`861bff7c6d74be5a497e7a0f706a3a92bdae9ddc`](https://github.com/Jamula/Andreja/commit/861bff7c6d74be5a497e7a0f706a3a92bdae9ddc)
  ([explicit Cyrus decision](https://github.com/Jamula/Andreja/issues/73#issuecomment-6115249785))
- **Historical accepted Plan SHA-256:** `2adf7fc7b6fb2da57b13c3b3fd02f14041bff04f468dd0edfa302ca5b9f3bb3f`
- **Historical accepted plan content:** [PR #117](https://github.com/Jamula/Andreja/pull/117)
  at merge commit
  [`2e35d4da59b6b1c660b596dee527ec9eba2a4dda`](https://github.com/Jamula/Andreja/commit/2e35d4da59b6b1c660b596dee527ec9eba2a4dda)

## Decision

Ratify the architecture direction and bounded Phase 0 described in the plan.

Phase 0 permits local and paper research only. It has a $0 cloud-infrastructure
cap and prohibits cloud accounts, subscriptions, free tiers, and trials.
AI-credit and professional-services envelopes are governed separately.

Production choices remain gated by their ADRs, evidence, and explicit human
approval.

## Consequences

- `docs/plan.md` is the durable architecture and roadmap source of truth.
- Repository Issues and milestones become the execution source of truth.
- External contributions and repository visibility changes remain blocked by
  the licensing, IP, trademark, and governance decisions in Phase 0.
- Phase 1A protects the independent self-hosted MVP critical path.
- Phase 1B requires separate budget, legal, isolation, and SLO approval.

## Amendment policy

The metadata uses a two-hash model while a proposal is pending:

- **Accepted Plan SHA-256** identifies the last accepted `docs/plan.md` content
  and must match the latest accepted hashed amendment. Its durable content pointer
  is the protected merged PR/commit recorded above.
- **Current proposed Plan SHA-256** identifies the current working proposal and
  must match the latest pending Proposed hashed amendment. It is not accepted
  content and does not replace the accepted pointer.
- With no pending proposal, one **Current Plan SHA-256** (or the historical
  **Plan SHA-256** legacy spelling) identifies the latest accepted hashed
  amendment.

Every amendment records the tracking issue and pull request, the new
`docs/plan.md` SHA-256 hash, approver and decision date, classification, and
whether the change is a logged amendment or re-ratification. Hashed amendment
records use this required grammar:

- Accepted: `- **Approver:** <name>` without `pending`, plus
  `- **Classification:** <accepted classification>` that does not begin
  `Proposed`.
- Pending proposal: `- **Approver:** <name>; **pending**`, plus
  `- **Classification:** Proposed <classification>`.

Documentation CI selects the latest record of each class rather than assuming
the final amendment section is the pending proposal.

Changes to vision, data ownership, trust boundaries, the Phase 0 envelope,
public claims, legal posture, or non-negotiable architecture require explicit
re-ratification. Documentation CI must fail when this ADR's current hash does
not match the merged `docs/plan.md`.

## Amendments

### 2026-08-23 — organization repository migration

- **Tracking issue:** [#30](https://github.com/Jamula/Andreja/issues/30)
- **Pull request:** [#34](https://github.com/Jamula/Andreja/pull/34)
- **Plan SHA-256:** `9dfe3e8f81d140082270de0517ecc3f15d2a2090c5b6c530f83fe461ff8798c0`
- **Approver:** Cyrus Jamula
- **Classification:** Logged repository-migration amendment; no re-ratification.
- **Decision:** Logged amendment; no architecture or ratification change.
- **Scope:** Update the canonical repository and organization Project references
  after transfer to `Jamula/Andreja`.

### 2026-08-24 — public website execution tracking

- **Tracking issues:** [#94](https://github.com/Jamula/Andreja/issues/94) and
  [#93](https://github.com/Jamula/Andreja/issues/93)
- **Pull request:** [#95](https://github.com/Jamula/Andreja/pull/95)
- **Plan SHA-256:** `69133d886866d97474073814572a95c16031995c0eb3bf297b793591ae924a3b`
- **Approver:** Cyrus Jamula
- **Classification:** Logged execution-tracking amendment; no re-ratification.
- **Decision:** Logged amendment; no architecture, phase, budget, publication, or
  ratification change.
- **Scope:** Add explicit issue tracking for the private Phase 0 website
  design/hosting matrix and the separately gated Phase 1B public/help site.

### 2026-08-25 — Phase 0 artifact and execution status reconciliation

- **Tracking issue:** [#73](https://github.com/Jamula/Andreja/issues/73);
  containment evidence [#114](https://github.com/Jamula/Andreja/issues/114)
- **Pull request:** [#113](https://github.com/Jamula/Andreja/pull/113)
- **Plan SHA-256:** `bfc0c26c1ecb34e00fb91971fe2b11fa0eb484268a9aff276657a41bcba34f83`
- **Approver:** Cyrus Jamula
- **Approver status:** Explicit Cyrus direction recorded for this amendment on
  2026-08-25; merge is execution evidence and does not substitute for approval.
- **Classification:** Logged execution/status amendment; no re-ratification.
- **Scope:** Reconcile implemented evidence with still-Proposed ADRs; record the
  conservative provisional Phase 1A BYOK/fake versus Phase 1B Copilot mapping
  pending open decision #74; record Phase 1A evidence
  gaps, MSTest direction/deferred migration, required privacy/threat artifacts,
  historical website nonconformance and completed containment, deferred work,
  and safe execution order.
- **Authority unchanged:** No Proposed ADR is accepted, no Phase 1A exit is
  claimed, and no spend, publication, public launch, real Copilot, managed cloud,
  federation, or connector activation is authorized.

### 2026-08-25 — issue lifecycle status-artifact hash refresh

- **Tracking issue:** [#70](https://github.com/Jamula/Andreja/issues/70)
- **Pull request:** [#106](https://github.com/Jamula/Andreja/pull/106)
- **Plan SHA-256:** `d0d2400b0f617b8a752bf155b7698cd645fc1263b99cce9813dc5d42977d5afc`
- **Approver:** Cyrus Jamula
- **Approver status:** Cyrus directed this plan review/update on 2026-08-25 and
  kept merge through the protected pull request as final acceptance. This entry
  does not claim a separate decision before that merge.
- **Classification:** Logged mechanical/editorial amendment; no
  re-ratification.
- **Scope:** Record the operating-model issue-lifecycle reconciliation wording
  and its matching current status-artifact hash. No architecture, provider,
  publication, or exit-gate change.

### 2026-08-25 — canonical privacy and threat-model status

- **Tracking issue:** [#116](https://github.com/Jamula/Andreja/issues/116)
- **Pull request:** [#117](https://github.com/Jamula/Andreja/pull/117)
- **Plan SHA-256:** `2adf7fc7b6fb2da57b13c3b3fd02f14041bff04f468dd0edfa302ca5b9f3bb3f`
- **Approver:** Cyrus Jamula
- **Approver status:** Cyrus directed creation and review of the canonical
  artifacts on 2026-08-25 and kept merge through the protected pull request as
  final acceptance of this status amendment, not ratification of the artifacts.
  This entry does not claim a separate pre-merge decision.
- **Classification:** Logged documentation/status amendment; no re-ratification.
- **Accepted content pointer:** [PR #117](https://github.com/Jamula/Andreja/pull/117)
  merged as
  [`2e35d4da59b6b1c660b596dee527ec9eba2a4dda`](https://github.com/Jamula/Andreja/commit/2e35d4da59b6b1c660b596dee527ec9eba2a4dda).
- **Scope:** Record that `docs/privacy.md` and `docs/threat-model.md` now provide
  canonical descriptive baselines but are not ratified. Security lead/Privacy lead/AI safety reviewer
  challenge, Cyrus residual-risk acceptance, classification/impact assessment,
  numeric retention, residency, production export/purge, model-provider choices,
  and evidence exits remain open. Also record #106 as completed at `7a1fc20`, the
  #104 auto-merge race as contained only by disabled repository auto-merge, not as
  full completion. Issue #104 remains open; merged PR #115 (`c93c6be`) contributed
  human-blocked design evidence only, and no external GitHub App/worker or
  always-present review-completion gate exists or is authorized. Record #102 as
  the next safe engineering lane only with stable, always-present fail-closed
  aggregate checks that neither depend on nor weaken #115. No Proposed ADR is
  accepted and no production, provider, connector, federation, managed-hosting,
  public-site, or support-intake activation is authorized.

### 2026-08-26 — proposed assistant-provider phase scope

- **Tracking issue:** [#74](https://github.com/Jamula/Andreja/issues/74)
- **Pull request:** [#119](https://github.com/Jamula/Andreja/pull/119)
- **Plan SHA-256:** `678124a48ea02fea7e3a58e8df36b48b363e102280bc2b4969cdfd9776acd7e6`
- **Approver:** Cyrus Jamula; **pending**
- **Approver status:** No Cyrus acceptance is claimed. Merge, issue closure, SDK
  availability, a compile spike, or prior Copilot access does not substitute for
  his explicit decision after the required reviews.
- **Requested outcome evidence:** Cyrus's
  [issue #74 direction comment](https://github.com/Jamula/Andreja/issues/74#issuecomment-5427814163)
  requests SDK toolchain integration; it explicitly does not approve phase
  placement or activation.
- **Classification:** Proposed editorial/status amendment; no re-ratification,
  provider activation, account, entitlement, spend, content disclosure, or
  Phase 1A/1B exit is authorized.
- **Scope:** Link Proposed ADR 0009 and make its recommendation consistent in the
  plan: deterministic fake plus optional Andreja-native OpenAI-compatible BYOK
  remain the only Phase 1A runtime providers; Phase 1A Copilot SDK work is
  limited to a credential-free, non-shipping compile/conformance toolchain
  spike; a limited real provider begins no earlier than Phase 1B after explicit
  acceptance and all provider gates. Unanswered or failed gates defer Copilot
  without weakening provider-neutral, self-hosted, offline, BYOK, portability,
  or user-owned-data boundaries.

### 2026-08-29 — proposed keyless signing status-artifact hash refresh

- **Tracking issue:** [#127](https://github.com/Jamula/Andreja/issues/127)
- **Pull request:** [#200](https://github.com/Jamula/Andreja/pull/200) (draft)
- **Plan SHA-256:** `1827878653b67b3560334ae1c6dce8b58f52575971b8efdce14d1af33580eb1a`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed mechanical/status amendment; no re-ratification,
  release publication, production deployment, external spend, or Phase 1A exit
  is authorized.
- **Scope:** Refresh the canonical threat-model hash and issue pointer after
  accepted ADR 0010 added the approved GitHub Actions OIDC and Sigstore trust
  boundary. ADR 0010's acceptance is independent; this pending status-artifact
  refresh does not accept other Proposed plan or ADR content.

### 2026-08-30 — charter status-artifact hash refresh

- **Tracking issue:** [#3](https://github.com/Jamula/Andreja/issues/3)
- **Pull request:** [#50](https://github.com/Jamula/Andreja/pull/50)
- **Plan SHA-256:** `6f2f9769f684ac3211a383d0393ae00f6ac16b58cfb2f6ad3f7d7fe5f5fff355`
- **Approver:** Cyrus Jamula; **pending**
- **Approver status:** No Cyrus acceptance is claimed. This entry only records
  that `docs/plan.md`'s status-artifact hash for `docs/charter.md` now matches
  the current, still-Proposed charter content referenced by Proposed ADR 0006.
- **Classification:** Proposed editorial/status amendment; no re-ratification,
  charter acceptance, or authority change.
- **Scope:** Refresh the `docs/charter.md` status-artifact hash row to
  `d030d985c5de8260035eb83b17bc3be74876700487575408cf9679a05b4fa843` and
  reference the Proposed ADR 0006 ratification instrument alongside the
  existing issue/PR sources. The charter remains Proposed and not
  authoritative; no acceptance is claimed.

### 2026-08-29 — proposed legal-gate register status-artifact hash refresh

- **Tracking issue:** [#8](https://github.com/Jamula/Andreja/issues/8)
- **Pull request:** pending
- **Plan SHA-256:** `93348c96c52262a71c545df72088b7a26dc8b463fd97454831ca304008745d84`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed mechanical/status amendment; no re-ratification,
  release publication, production deployment, external spend, or Phase 1A exit
  is authorized.
- **Scope:** Refresh the `docs/legal/regulatory-applicability.md` status-artifact
  hash after that document added its regulated-feature legal-gate register and
  approval-status section, and correct the stale `docs/operating-model.md`
  status-artifact hash left behind by the issue-drain change (#136). Neither the
  regulatory framework nor the operating model gains approval from this
  mechanical refresh.

### 2026-08-30 — proposed charter and legal-gate reconciliation

- **Tracking issues:** [#3](https://github.com/Jamula/Andreja/issues/3) and
  [#8](https://github.com/Jamula/Andreja/issues/8)
- **Pull request:** [#50](https://github.com/Jamula/Andreja/pull/50)
- **Plan SHA-256:** `3ae445de2e701cce3a048dfc250b3bbb2ae51c3b4c4e93a37e4802bb6c1c1405`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed mechanical/status amendment; no re-ratification,
  charter acceptance, legal approval, release publication, production deployment,
  external spend, or Phase 1A exit is authorized.
- **Scope:** Reconcile the independently proposed charter and legal-gate
  status-artifact updates after merging their plan changes. Both underlying
  artifacts remain non-authoritative pending their respective required approvals.

### 2026-08-30 — proposed feedback-framework handoff status

- **Tracking issues:** Framework [#10](https://github.com/Jamula/Andreja/issues/10)
  and successor gates [#155](https://github.com/Jamula/Andreja/issues/155)
  through [#158](https://github.com/Jamula/Andreja/issues/158)
- **Pull request:** [#159](https://github.com/Jamula/Andreja/pull/159)
- **Plan SHA-256:** `3c825b3a9f5d1e5327b1141a04a0516d7e2cd90facf4f6a5d0fcd0290b01c4ec`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed mechanical/status amendment; no plan
  re-ratification, gate approval, collection, publication, provider selection,
  spend, deployment, launch, external email, or support-time commitment is
  authorized.
- **Scope:** Record Cyrus's separate decision that the Phase 0 feedback framework
  is complete, close #10 independently of the documentation PR, and move all
  unresolved policy, security, platform/vendor/cost, operational-readiness, and
  launch decisions to the four consolidated successor issues. Issue #158 owns a
  separate, expiring Cyrus authorization for synthetic-only non-production
  staging evidence after #155-#157 are approved; that evidence authorization is
  not a production/public launch decision. Pending status applies only to this
  plan amendment; it does not reopen the separately recorded framework handoff
  decision. Successor issue closure, labels, specialist verdicts, or
  documentation merge do not approve a gate package; each package requires
  Cyrus's explicit recorded decision.

### 2026-09-07 — proposed Markdown formatting normalization

- **Tracking issue:** None; documentation-only maintenance.
- **Pull request:** [#161](https://github.com/Jamula/Andreja/pull/161)
- **Plan SHA-256:** `45570b6b53ae13b4d7c4963921fabae13ae8a7f675332dd1e4088da2f831466a`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed mechanical/editorial amendment; no
  re-ratification, authority change, release publication, production deployment,
  external spend, or phase exit is authorized.
- **Scope:** Normalize Markdown table delimiter spacing and nested help-list
  indentation without changing the plan's meaning, status, scope, or gates.

### 2026-09-07 — Phase 1A architecture acceptance status

- **Tracking issue:** [#66](https://github.com/Jamula/Andreja/issues/66)
- **Pull request:** [#174](https://github.com/Jamula/Andreja/pull/174)
- **Plan SHA-256:** `67c5d06cbf755f14d36094ab5a876b07e1b1c0187d93bdd0ac333ef6e7eaeea9`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed Phase 1A status roll-up; no re-ratification.
- **Decision:** Record ADRs 0001–0005 as accepted after amendment while retaining
  every independent Phase 1A exit, release, production, external-use, counsel,
  publication, provisioning, and spend gate.
- **Scope:** Update only the plan's current-state table to distinguish accepted
  architecture from implementation evidence and milestone exit. The accepted
  ADR decision is independent and final; this full-plan hash remains proposed
  because the plan also contains unrelated pending amendments. The accepted
  platform direction and all non-Phase-1A boundaries remain unchanged.

### 2026-09-26 — proposed Phase 1A evidence-boundary reconciliation

- **Tracking issue:** [#44](https://github.com/Jamula/Andreja/issues/44)
- **Pull request:** [#173](https://github.com/Jamula/Andreja/pull/173)
- **Plan SHA-256:** `9db7b132a7c55387e9d2f1162e1f729dd1063a14d77496f8f6275678a82d7cf7`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed mechanical/editorial amendment; no
  re-ratification, release publication, production deployment, external spend,
  or phase exit is authorized.
- **Scope:** Reconcile the Phase 1A evidence ledger with the accepted ADR 0010
  keyless hosted-signing path and distinguish unsigned hosted audit evidence
  from the remaining protected tag, recovery, update/rollback, SLO, and human
  approval gates.

### 2026-09-07 — proposed charter prerequisite reconciliation

- **Tracking issue:** [#3](https://github.com/Jamula/Andreja/issues/3)
- **Pull request:** [#168](https://github.com/Jamula/Andreja/pull/168)
- **Plan SHA-256:** `98028c7f2829cbe2d73f5db8eec48c14371d2bc67eb4bf66c9e4c5f7bcd3a80b`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed charter-seed reconciliation amendment; explicit
  plan re-ratification required.
- **Candidate charter:** Proposed ADR 0006 SHA-256
  `d030d985c5de8260035eb83b17bc3be74876700487575408cf9679a05b4fa843`.
- **Scope:** Align the ratified plan's charter seed with the proposed charter's
  human-agency language and measurable-indicator regime. Reconcile the draft
  feedback framework's legal-routing and incident RACI text with the proposed
  charter's conflict-class bypass, Cyrus recusal, and no-agent-privilege rules.
  This proposal does not ratify the plan amendment, charter, or feedback
  framework; authorize a reporting or privileged channel; provide legal advice;
  or approve public culture publication.

### 2026-09-07 — proposed feedback privacy decision references

- **Tracking issue:** [#155](https://github.com/Jamula/Andreja/issues/155)
- **Pull request:** [#172](https://github.com/Jamula/Andreja/pull/172)
- **Plan SHA-256:** `b3479ab5a5960bc862e5ff411fdd2b6cffacdbfd89dfd392a57c5b53ae6327aa`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed policy/status amendment; no re-ratification,
  privacy or legal approval, collection, GitHub publication, provider, spend,
  deployment, launch, support commitment, or phase exit is authorized.
- **Scope:** Refresh the enforced hashes and source references for the feedback
  framework and privacy baseline after linking the proposed feedback privacy,
  retention, and data-subject rights package. The package remains gated until
  Cyrus records an explicit decision.

### 2026-09-13 — proposed feedback privacy inventory reconciliation

- **Tracking issue:** [#155](https://github.com/Jamula/Andreja/issues/155)
- **Pull request:** [#172](https://github.com/Jamula/Andreja/pull/172)
- **Plan SHA-256:** `eb7f3505ba5ef8d83ce82027a568f02be8f81a2367b7352bc39c1fd791b5120e`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed policy/status amendment; no re-ratification,
  privacy or legal approval, collection, GitHub publication, provider, spend,
  deployment, launch, support commitment, or phase exit is authorized.
- **Scope:** Register the proposed feedback privacy decision package as an
  enforced status artifact and reconcile its derived-record inventory, notice
  disclosure, and bounded renewed-need retention rule. The package remains
  gated until Cyrus records an explicit decision.

### 2026-09-13 — proposed feedback privacy status-artifact hash refresh

- **Tracking issue:** [#155](https://github.com/Jamula/Andreja/issues/155)
- **Pull request:** [#172](https://github.com/Jamula/Andreja/pull/172)
- **Plan SHA-256:** `81d6f096544d60a490f2999f4e665a9624cca36b66687b8a68b34f92df697c12`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed mechanical/status amendment; no re-ratification,
  privacy or legal approval, collection, GitHub publication, provider, spend,
  deployment, launch, support commitment, or phase exit is authorized.
- **Scope:** Refresh the `docs/legal/feedback-privacy-retention-dsr.md`
  status-artifact hash left stale by that document's revised private-case
  retention policy. The package remains gated until Cyrus records an explicit
  decision.


### 2026-09-13 — proposed feedback privacy review-thread amendments

- **Tracking issue:** [#155](https://github.com/Jamula/Andreja/issues/155)
- **Pull request:** [#172](https://github.com/Jamula/Andreja/pull/172)
- **Plan SHA-256:** `97be6a51e1db7ad7aff04640ceaa4aeed65cceb64acf058950c3c572de84d73d`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed policy/status amendment; no re-ratification,
  privacy or legal approval, collection, GitHub publication, provider, spend,
  deployment, launch, support commitment, or phase exit is authorized.
- **Scope:** Incorporate the remaining review-thread corrections for help
  escalation roles, bounded project-history retention, automatic metadata notice,
  anonymous proof-session records, saved publication drafts, and conditional
  recipient disclosure. The package remains gated until Cyrus records an explicit
  decision.

### 2026-09-26 — proposed feedback privacy email-payload inventory amendment

- **Tracking issue:** [#155](https://github.com/Jamula/Andreja/issues/155)
- **Pull request:** [#172](https://github.com/Jamula/Andreja/pull/172)
- **Plan SHA-256:** `dbda349ba5e4bed27784cf055eea7b6f1b09a39db417683d12a31c9271f5ebae`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed policy/status amendment; no re-ratification,
  privacy or legal approval, collection, GitHub publication, provider, spend,
  deployment, launch, support commitment, or phase exit is authorized.
- **Scope:** Add a bounded retention and access entry for transactional email
  payloads to the proposed feedback privacy inventory. The package remains
  gated until Cyrus records an explicit decision.

### 2026-09-26 — proposed feedback privacy main-branch reconciliation

- **Tracking issue:** [#155](https://github.com/Jamula/Andreja/issues/155)
- **Pull request:** [#172](https://github.com/Jamula/Andreja/pull/172)
- **Plan SHA-256:** `47258860521457a03f86d3511da95cea54ec706c6664cd2d9daea7017a8dce1e`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed mechanical/status amendment; no re-ratification,
  privacy or legal approval, collection, GitHub publication, provider, spend,
  deployment, launch, support commitment, or phase exit is authorized.
- **Scope:** Reconcile the feedback privacy status-artifact rows with the
  concurrently merged charter-prerequisite and packet-decision amendments,
  refresh resulting artifact hashes, and bind all displayed draft components
  into the publication-consent digest. The package remains gated until Cyrus
  records an explicit decision.

### 2026-09-26 — proposed Copilot provider phase-scope reconciliation

- **Tracking issue:** [#74](https://github.com/Jamula/Andreja/issues/74)
- **Pull request:** [#171](https://github.com/Jamula/Andreja/pull/171)
- **Plan SHA-256:** `aef8b1d010ba53257c7cb29a35566eca9597182902dd45039da272a5f12d5170`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed mechanical/editorial amendment; explicit
  plan re-ratification required.
- **Scope:** Reconcile the proposed Copilot provider phase-scope ADR and its
  acceptance-gate wording without accepting ADR 0009, changing the roadmap's
  authority, or authorizing provider activation, spend, or a phase exit.

### 2026-09-26 — proposed main-branch merge reconciliation

- **Tracking issues:** [#74](https://github.com/Jamula/Andreja/issues/74),
  [#10](https://github.com/Jamula/Andreja/issues/10), and successor gates
  [#155](https://github.com/Jamula/Andreja/issues/155) through
  [#158](https://github.com/Jamula/Andreja/issues/158)
- **Pull requests:** [#159](https://github.com/Jamula/Andreja/pull/159),
  [#171](https://github.com/Jamula/Andreja/pull/171), and
  [#172](https://github.com/Jamula/Andreja/pull/172)
- **Plan SHA-256:** `d9badae89cb92b549c3f0a10f22dafb9375c4963a9f2c1fe0400aa1e53053fa6`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed plan reconciliation; explicit plan re-ratification
  remains required. The original #168 and #171 proposal hashes remain attached to
  their respective records. No decision on ADR 0009, feedback privacy approval,
  provider activation, collection, publication, spend, deployment, or launch is
  implied.
- **Scope:** Preserve the proposed provider phase-scope recommendation and
  feedback privacy decision references while recording the completed Phase 0
  feedback-framework decision and reconciling status-artifact rows with the
  current main branch. Both decisions and all successor gate packages remain
  pending. After #155-#157 are explicitly approved, #158 may request a separate,
  expiring Cyrus authorization for a private synthetic-only non-production
  staging-evidence exercise. That authorization does not approve public GitHub
  publication, production/public collection, deployment, launch, general email,
  or support commitments.

### 2026-10-04 — proposed receipt-secret verifier teardown correction

- **Tracking issue:** [#10](https://github.com/Jamula/Andreja/issues/10)
- **Pull request:** [#159](https://github.com/Jamula/Andreja/pull/159)
- **Plan SHA-256:** `0766fb3a21503d372bcc185e1134e9a6058837f83b7dd9436145e49218aa744c`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed mechanical/status amendment; no re-ratification,
  privacy or legal approval, collection, GitHub publication, provider, spend,
  deployment, launch, support commitment, or phase exit is authorized.
- **Scope:** Refresh the feedback-framework status-artifact hash after
  clarifying that teardown revokes the stored receipt-secret verifier, not a
  raw secret that verifier-only custody prohibits persisting.

### 2026-10-04 — proposed feedback-security status-artifact inventory

- **Tracking issue:** [#156](https://github.com/Jamula/Andreja/issues/156)
- **Pull request:** [#177](https://github.com/Jamula/Andreja/pull/177)
- **Plan SHA-256:** `e842eb02be46fa7cf2099c33d5aa913d4efc0a4c1d825da29cc311c09cc1eb40`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed status-artifact inventory amendment; no
  re-ratification or approval is implied.
- **Scope:** Add the proposed feedback security, abuse, and incident-routing
  decision package to the governed status-artifact inventory and require its
  hash to be checked by documentation CI. No Cyrus decision or authorization is
  recorded by this proposal.

### 2026-10-04 — proposed test-framework migration status

- **Tracking issue:** [#112](https://github.com/Jamula/Andreja/issues/112)
- **Pull request:** [#180](https://github.com/Jamula/Andreja/pull/180)
- **Plan SHA-256:** `3650c766b165c460644aab1abf46d0a7d62c90c8a8be3ccd5e56430d1cbbbf4d`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed execution-status/evidence amendment; no
  re-ratification, ADR 0007 acceptance, production behavior change, or phase exit
  is authorized.
- **Scope:** Record the issue-authorized, atomic MSTest/Microsoft Testing
  Platform migration and link its measured baseline, parity, runtime,
  performance, and rollback evidence. Visual Studio and VS Code Test Explorer
  discovery remain unverified on the local host; the #112 issue remains open.

### 2026-10-05 — proposed current-main and feedback-security hash reconciliation

- **Tracking issues:** [#112](https://github.com/Jamula/Andreja/issues/112) and
  [#156](https://github.com/Jamula/Andreja/issues/156)
- **Pull requests:** [#180](https://github.com/Jamula/Andreja/pull/180) and
  [#177](https://github.com/Jamula/Andreja/pull/177)
- **Plan SHA-256:** `cd72108391336cd4cc7dcc0957b6f69cd750fa5be679b3d63c9123a2ba019746`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed plan/hash reconciliation; no re-ratification,
  approval, implementation, or activation is implied.
- **Scope:** Preserve the pending MSTest/MTP status update from current main and
  the proposed feedback-security status-artifact inventory from PR #177 in the
  plan. Preserve the accepted plan hash and both earlier pending amendment
  records. Neither issue's decision is approved, and no collection,
  publication, provider, spend, provisioning, deployment, intake activation,
  or support commitment is authorized.

### 2026-10-10 — proposed ADR 0009 acceptance-status reconciliation

- **Tracking issue:** [#74](https://github.com/Jamula/Andreja/issues/74)
- **Pull request:** Pending
- **Plan SHA-256:** `2e342eea842d6f296b2c2e105b53e7f8ca70f1fa46d1637efa616e9c99a0e37e`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed mechanical/status amendment. It does not
  re-ratify the platform plan.
- **Scope:** Reconcile plan references with Cyrus's separately recorded
  acceptance of ADR 0009 version
  `326edb516a21cd1e7e2f62213b0b28a2d452dec0` for phase placement only:
  Phase 1A remains Andreja-native OpenAI-compatible BYOK plus deterministic
  fake; real Copilot remains no earlier than Phase 1B after every provider gate.
  The ADR 0009 acceptance does not authorize an account, runtime,
  authentication, network/model call, content exposure, spend, canary,
  deployment, publication, merge, or launch. The plan remains pending
  re-ratification under this ADR's two-hash policy.

### 2026-10-10 — human AMEND of proposed feedback transfer and hold-record policy

- **Tracking issue:** [#155](https://github.com/Jamula/Andreja/issues/155), formerly closed
  through merged source PR [#172](https://github.com/Jamula/Andreja/pull/172)
  without human policy approval; reopened for the exact policy decision
- **Pull request:** [#193](https://github.com/Jamula/Andreja/pull/193); #172 is
  historical source evidence, not review of the revised package.
- **Human direction:** Cyrus Jamula, 2026-10-10, “AMEND and proceed” after
  “AMEND feedback-privacy-v1: resolve transfer and hold-record policy before
  approval”; amendment authorization only, not approval or counsel signoff.
- **Decision / notice versions:** `feedback-privacy-v1.1` /
  `feedback-notice-v1.1`
- **Revised package LF-normalized SHA-256:**
  `d50dbd302c7ed139ee2acbf6e7923e72198c3f217dc46abc00c81818c49bb34e`
- **Superseded v1 package LF-normalized SHA-256:**
  `60b331d01c7412ddec29914299d8dab8437729565bb581999b844f7a02bf452d`
- **Plan SHA-256:** `6c0ca695251307e1a3918c14e7556063c892f1bb3ce560aab4f4c21a5e870a33`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed policy/status amendment authorized for revision
  only; no plan re-ratification, privacy approval, counsel signoff, collection,
  publication, provider, spend, deployment, activation, launch, support
  commitment, or phase exit is authorized.
- **Scope:** Define exact-flow recipient/transfer evidence and fail-closed
  handling for hosting, remote access, backups, subprocessors, and independent
  GitHub transfers; keep the undefined private self-host-to-Jamula transfer
  channel disabled. Separately inventory minimized hold metadata and held
  content, conditional purpose/basis, access, review, expiry/affirmative
  renewal, retention triggers, partial deletion, safe rights responses, and
  authorized counsel exceptions that do not auto-destroy required evidence.
  Synchronize the notice, risks, negative-evidence requirements, framework,
  privacy baseline, and plan hashes. Original specialist verdicts remain
  historical; review and approval of this exact revision remain pending.
  Preserve the accepted plan hash, all unrelated pending amendment decisions,
  and #104 merge gates unchanged.
- **Independent third-author retention amendment:** Product lead replaces the
  rejected indefinite fallback with one nonrenewable seven-calendar-day
  interval from original hold expiry or metadata purge trigger, immediate and
  deadline escalation, and documented scope-specific counsel authority and
  duration for continuation. Binding duties remain protected. The lawful
  post-deadline disposition is an unresolved human/qualified-counsel
  preactivation gate in #155, not delegated to agents or presumed from merge.
  Fresh exact-head Quality lead review is required; Privacy lead and Legal research lead remain locked out
  of this revision. This amendment remains Proposed.

### 2026-10-11 — proposed conflict-class feedback-routing correction

- **Tracking issue:** [#3](https://github.com/Jamula/Andreja/issues/3)
- **Pull request:** [#198](https://github.com/Jamula/Andreja/pull/198) (draft)
- **Plan SHA-256:** `c3086adee0337bd3d6d92ea777bea873ae50aba1c3de8305768a49aebc32ddc3`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed prerequisite-only routing correction and
  status-artifact hash refresh; no charter ratification, plan re-ratification,
  framework approval, recipient appointment, reporting activation, or
  publication is implied.
- **Scope:** Scope the existing security and privacy incident routes and
  ordinary intake RACI to non-conflict-class reports; state the direct,
  Cyrus-independent route for conflict-class reports and keep it unavailable
  until recipient appointment and direct-contact verification. Refresh the
  feedback-support status-artifact hash. The accepted plan hash and unrelated
  pending decisions remain unchanged.

### 2026-10-11 — proposed agent sign-off policy reconciliation

- **Tracking issue:** None; user-directed documentation reconciliation.
- **Pull request:** [#200](https://github.com/Jamula/Andreja/pull/200) (draft)
- **Plan SHA-256:** `9ef275df708b154489627e71b2677497aee0b26d47791af9e58535d67c5efae8`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed ordinary code-review process amendment; no
  re-ratification or change to repository settings is authorized by this
  proposal.
- **Scope:** Replace the ordinary code-change human-approval assumption with
  either explicit favorable Copilot review or independently dispatched
  team-lead sign-off, both bound to the exact current head; preserve required
  checks, finding/thread resolution, independent-review origin, and rejection
  lockout. Correct the former #104 `allow_auto_merge=false` containment status
  after its `NOT_PLANNED` closure and record the observed `true` setting without
  changing repository configuration. Do not change separate material-risk,
  legal, policy, counsel, ratification, spend, activation, or launch gates.

### 2026-10-11 — proposed canonical threat, privacy, and impact reconciliation

- **Tracking issue:** [#2](https://github.com/Jamula/Andreja/issues/2)
- **Pull request:** [#202](https://github.com/Jamula/Andreja/pull/202) (draft)
- **Plan SHA-256:** `ff82d1fc29a12fa1d5d69b5d87e2ff1504be8a270d03593e4564c6fd10b10fc6`
- **Approver:** Cyrus Jamula; **pending**
- **Approval status:** No Cyrus authorization or approval is claimed. Product lead
  corrected the proxy-picker attribution on issue #2; no human decision is
  inferred from it.
- **Classification:** Proposed documentation/status amendment; no
  re-ratification or gate closure.
- **Scope:** Refresh the current status-artifact hashes for the proposed
  threat/privacy corrections, add the proposed integrated impact/classification
  assessment to the tracked inventory, and clarify that BYOK operator
  configuration does not evidence affected-user authorization. Specialist
  challenge of this revision and Cyrus's separate decision remain pending. This
  proposal does not approve policy, legal classification, residual risk,
  runtime/data collection, external activation, spend, launch, or Phase 1A exit.

### 2026-10-11 — proposed independent Phase 0 packet revision

- **Tracking issue:** [#2](https://github.com/Jamula/Andreja/issues/2)
- **Pull request:** [#202](https://github.com/Jamula/Andreja/pull/202) (draft)
- **Plan SHA-256:** `f82c91114bb5d72c7610dbe46d1ba625e9b2187e0d91467beb6f690da4d0449a`
- **Approver:** Cyrus Jamula; **pending**
- **Revision owner:** Operations lead, independently of locked-out Architecture lead following
  Security lead's challenge at `dc569e201c1cd1af5b8dc408d9315b25337660b2`.
- **Classification:** Proposed documentation/status-artifact hash refresh;
  no re-ratification, risk acceptance, or gate closure.
- **Scope:** Separate current task/device/operator coercive-control risk from
  future sharing/connector amplification; revise telemetry's unsupported Rare
  rating to source-grounded Possible and recompute both High tiers and stop
  links. Map the integrated assessment's open findings to accountable leads,
  indicators, minimum evidence, and existing pause/remediation conditions.
  Preserve the BYOK privacy proposal, accepted plan hash, and earlier amendment
  history. Exact-revision specialist challenge and Cyrus's separate assessment,
  authorization-boundary, and residual-risk decisions remain pending. The
  corrected proxy-picker provenance still grants no human authorization,
  runtime/data collection, activation, spend, launch, or Phase 1A exit.

### 2026-10-11 — proposed independent support/reviewer evidence correction

- **Tracking issue:** [#2](https://github.com/Jamula/Andreja/issues/2)
- **Pull request:** [#202](https://github.com/Jamula/Andreja/pull/202) (draft)
- **Plan SHA-256:** `e2044133f47deba7dcbbd4d931f2ec0e9a866432726d982182617716f7abfad2`
- **Approver:** Cyrus Jamula; **pending**
- **Revision owner:** Quality lead, Quality Engineering Lead, independently of
  locked-out Architecture lead and Operations lead after Security lead rejected published head
  `b816653e849135a4ab36af1b23e0ab8449309fff`.
- **Authorship provenance:** Coordinator-dispatched Quality lead session
  `2631cfb2-9d67-4500-92e7-103777b3e3bc`, runtime session
  `6aee8eef-96aa-487d-95e9-c8a7c4b9e5b7`, created 2026-10-11T18:28:52.685Z;
  this is a new independent revision owner, not shared-account attribution.
  Neither locked-out author was consulted or contributed to this revision.
- **Classification:** Proposed documentation/status-artifact hash refresh;
  no re-ratification, risk acceptance, or gate closure.
- **Scope:** Correct support/reviewer exposure from unsupported Rare/Low (4)
  to Possible (3) x Major (4), High (12), for one mistaken attachment/paste
  to an existing issue/PR. Written prohibitions and gated future intake do
  not establish independent tested preventive barriers for that path.
  Link the coupled impact, absent evidence, owners, and existing stops;
  no leak or new runtime test is claimed. Preserve prior coercion High (15),
  telemetry High (12), the unchanged BYOK privacy proposal, all ten impact
  mappings, accepted plan hash, and earlier amendment records.
- **Review status:** Prior privacy approval and AI safety reviewer's YELLOW advisory
  disposition of the ten mappings remain historical verdicts, not approval
  of this exact revision. Fresh Security lead challenge and any necessary privacy/AI
  safety re-review remain pending. Cyrus's assessment, authorization-boundary,
  and residual-risk decisions remain separate and pending. The October 16
  deadline does not waive evidence or gates; the proxy-picker response
  is not human authorization. No implementation, runtime/data collection,
  spend, resources, activation, publication, launch, merge, or Phase 1A exit
  is authorized.

### 2026-10-11 — accepted exact current plan-of-record version

- **Tracking issue:** [#73](https://github.com/Jamula/Andreja/issues/73)
- **Pull request:** [#202](https://github.com/Jamula/Andreja/pull/202), source
  for the exact plan version
- **Plan SHA-256:** `e2044133f47deba7dcbbd4d931f2ec0e9a866432726d982182617716f7abfad2`
- **Approver:** Cyrus Jamula
- **Classification:** Accepted exact current plan-of-record version; separate
  artifacts and gates remain separately governed.
- **Decision:** Cyrus directly accepted this exact plan hash on
  [#73](https://github.com/Jamula/Andreja/issues/73#issuecomment-6115249785)
  and confirmed that the cost, operating, and plan baselines are all approved
  on [#73](https://github.com/Jamula/Andreja/issues/73#issuecomment-6115264261).
- **Scope:** This exact `docs/plan.md` version is the plan of record.
  Historical accepted hash `2adf7fc7b6fb2da57b13c3b3fd02f14041bff04f468dd0edfa302ca5b9f3bb3f`
  remains provenance. The earlier pending status for this exact version is
  superseded only as to the plan hash and its plan-of-record status.
  Referenced Proposed artifacts and independent prerequisites remain gated;
  this decision does not approve the entire impact assessment, accept High
  residual risks, supply counsel or independent-review evidence, authorize
  spending, collection, provider activation or launch, or declare Phase 0 exit.

### 2026-10-11 — proposed source-status inventory reconciliation

- **Tracking issue:** [#73](https://github.com/Jamula/Andreja/issues/73)
- **Pull request:** [#203](https://github.com/Jamula/Andreja/pull/203) (draft)
- **Plan SHA-256:** `a530ff3a7ee2b55fc5e1bc3ccf59b309ba554590baa19404c886cce5b1387886`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed source-status and current-hash inventory
  reconciliation; no substantive plan amendment or re-ratification.
- **Scope:** Reconcile the current source-status inventory with Cyrus's exact
  accepted cost-model and operating-model source hashes, retain the accepted
  plan hash above, and update only current file hashes and directly coupled
  status/authority wording. The recorded decisions on the three exact
  baselines remain accepted and are not pending this bookkeeping. Facts/policies
  separation and a historical plan-delta packet are separate follow-on
  artifacts, not acceptance prerequisites. This new plan hash is not accepted
  by the earlier exact-hash decision; it represents this review-only status
  proposal. No unrelated gate, approval, or authority is changed.

### 2026-10-11 — proposed owner-device content-encryption amendment

- **Tracking issue:** [#2](https://github.com/Jamula/Andreja/issues/2)
- **Pull request:** [#206](https://github.com/Jamula/Andreja/pull/206) (draft)
- **Plan SHA-256:** `795e66fe0428618a44cb722ba4b93fc378006b93378a92225e11874b3a8e8bc2`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed trust-boundary and data-ownership amendment
  requiring explicit plan re-ratification; not accepted.
- **Decision:** This is a design proposal only. It does not accept the new
  content custody boundary, authorize implementation or real-data use, accept
  residual risk, close an evidence gate, authorize provider calls or sharing,
  or declare Phase 0/Phase 1A exit.
- **Scope:** Propose an independently verifiable owner-device client for
  content encryption/decryption, content processing/search, assistant
  preparation/review, and plaintext export/import; opaque server persistence;
  owner-held recovery with permanent loss after total key/recovery loss; no
  plaintext external AI calls, live other-human sharing, or operator-assisted
  content recovery. Only conflicting content-custody portions of accepted
  ADRs 0002–0005 would be superseded if this exact plan amendment is later
  re-ratified. The accepted plan hash `e2044133f47deba7dcbbd4d931f2ec0e9a866432726d982182617716f7abfad2`,
  historical plan hash, exact accepted ADRs, and original privacy/threat/
  impact evidence-baseline hashes remain preserved as historical provenance.
  The separate pending source-status proposal remains unresolved. Independent
  exact-head review, synthetic-only evidence, and Cyrus's explicit decision
  remain required; no current records, exports, backups, logs, or prior
  provider copies are retroactively encrypted.

### 2026-11-01 — proposed operating and documentation cleanup

- **Tracking issue:** N/A; user-directed repository cleanup
- **Pull request:** [#250](https://github.com/Jamula/Andreja/pull/250)
- **Plan SHA-256:** `f52b5666838a5d0dc9eae7714471f30603fc5c2a2e2e4fb5cde2f067fea42072`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed operating and documentation amendment; no
  re-ratification, risk acceptance, or gate closure.
- **Scope:** Remove repository-level agent routing and automation, replace
  persona ownership with functional roles, and record manual issue-status
  maintenance. Preserve the accepted plan hash, historical source hashes,
  the independently pending owner-device proposal, and all outstanding
  security, privacy, legal, spending, and launch decisions. This record does
  not treat the requested repository cleanup as approval of those decisions.

### 2026-11-08 — proposed issue #6 source-status reconciliation

- **Tracking issue:** [#6](https://github.com/Jamula/Andreja/issues/6)
- **Pull request:** [#289](https://github.com/Jamula/Andreja/pull/289)
- **Plan SHA-256:** `46aa969a0e227b803e82b59a7b2394f7d3d785f3aa6c235a671136367fee052b`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed factual/source-status correction and
  artifact-hash refresh; acceptance and any required re-ratification remain
  pending.
- **Decision:** Proposed only; no new Cyrus or qualified-counsel substantive
  approval is recorded here. No legal, contribution, visibility, release, or
  launch gate is closed or authorization granted.
- **Scope:** Record the dated public-repository observation, identify the
  earlier private-state recommendation and investigation as historical, add
  dated source-status pointers to the legal evaluation and regulatory scan,
  and refresh their plan-table hashes. Preserve the accepted plan hash,
  previous amendment history, and all independently pending proposals.
  The private-reference verification remains procedural; its outcome was
  not inspected and does not publicly establish approval of any category or
  gate.

### 2026-11-24 — proposed documentation tooling .NET migration reference update

- **Tracking issue:** N/A; user-directed .NET 10 repository tooling migration (`2026-11-24T23:13:45.733-08:00`)
- **Pull request:** Pending branch commit (`u/cyrusjamula/backend-porting-python-tools-to-dotnet`)
- **Plan SHA-256:** `3e0c6b52c66c87bd276ab382e57a6ca25e4031d9a0690d9c6312e641e353bfab`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed editorial documentation-tooling reference update;
  no re-ratification, risk acceptance, or gate closure.
- **Decision:** Proposed only; no substantive plan, architecture, trust-boundary,
  spend, legal, privacy, or release decision is changed or implied.
- **Scope:** Update the Phase 0 status-artifact enforcement reference in
  `docs/plan.md` from `.github/scripts/check_docs_consistency.py` to `src/Andreja.Docs`
  (`dotnet run --project src/Andreja.Docs/Andreja.Docs.csproj -- check-consistency`)
  following migration of the repository's documentation scripts and test suites
  from Python to `.NET 10` C# and MSTest. Preserve the accepted plan hash, all 12
  status-artifact hashes, previous amendment history, and all independently
  pending proposals.

### 2026-12-06 — proposed feedback-routing prerequisite hash refresh

- **Tracking issue:** [#314](https://github.com/Jamula/Andreja/issues/314)
- **Pull request:** Pending M01 governance decision-packet branch
- **Plan SHA-256:** `df02ca0fc18740469bc0a612c0ce0a1baa5f11ea5c146402b16df7faa5099fb2`
- **Approver:** Cyrus Jamula; **pending**
- **Classification:** Proposed mechanical/status amendment; no plan
  re-ratification, charter acceptance, legal approval, or trust-boundary,
  provider, privacy, release, spend, or phase-exit authorization.
- **Decision:** Proposed only. The packet prepares ADR 0006's prerequisite
  reconciliation and does not ratify the charter or any related ADR.
- **Scope:** Refresh the enforced current hash for
  `docs/frameworks/feedback-support.md` after separating non-privileged legal
  research from counsel/privilege handling and making the non-conflict security
  and privacy RACI rows explicit. Preserve the accepted plan hash and every
  unrelated pending proposal. The feedback amendment must merge before a
  separate exact-revision ADR 0006 acceptance pull request.

# Decision readiness packet (#314): D1-D3 and pending ADRs

- **Tracking issue:** [#314](https://github.com/Jamula/Andreja/issues/314)
- **Decision owner:** Cyrus Jamula
- **Status:** Review-ready proposal; no ADR is ratified and no trust boundary,
  data flow, provider call, implementation, release, or spend is authorized.
- **Evidence baseline:** `origin/main`
  `2e9b82da4be328f69287afdf3d91e9026215218a` (also the preparation branch
  tip); live repository and ruleset state checked 2026-12-12.
- **Issue-artifact check:** no GitHub issue artifacts were attached to #314.
  The issue has no comments or referenced images; repository documents are the
  evidence sources for this packet.
- **Exact decision payload:** the current text prepares a decision but must be
  reviewed at the immutable commit identified in the exact-revision locator
  below. A later source edit requires a new review; this packet is not
  ratification evidence for any later revision.

## Exact-revision locator

The exact payload revision is recorded in a follow-up locator commit after the
substantive packet and its supporting documentation are frozen. The immutable
payload commit, rather than a floating branch, is the unit for D1, D2, D3, and
each separate ADR disposition. The locator update is administrative only.

- **Input source revision:** `2e9b82da4be328f69287afdf3d91e9026215218a`
- **Substantive payload revision:** pending locator commit
- **Accepted plan hash retained:** `e2044133f47deba7dcbbd4d931f2ec0e9a866432726d982182617716f7abfad2`
- **Current proposed plan hash:** `df02ca0fc18740469bc0a612c0ce0a1baa5f11ea5c146402b16df7faa5099fb2`
- **Current proposed charter hash:** `c5bae1b99c420823a3bf4a1586cd295e20a0b28c8540620d9b61d92d12881008`

## Recommendation

Recommend **Option A as an architecture direction only**, with three separate
boundaries:

1. **D2 - personal vault:** owner-device authenticated-encryption, no server
   plaintext or recovery-key custody, WebAuthn `prf`-derived key-encryption
   material where supported, and an offline Emergency Recovery Kit.
2. **D3 - assistant inference:** local, zero-egress
   `Microsoft.Extensions.AI` `IChatClient` as the `$0` default through
   Foundry Local/Ollama; external BYOK or Copilot requires a separate
   per-account, provider-specific, content/disclosure, retention, unit-cap, and
   spend decision.
3. **D1 - shared workspaces:** explicitly consented, purpose-scoped projections
   in isolated RFC 9420 MLS groups. Group keys are distinct from the personal
   vault and members see only ordered `DisclosureLevel` projections, not the
   owner's source vault.

Selecting this packet is not implementation authority. The exact `ADR 0012`
revision, plan amendment, cryptographic profile, client/recovery UX, migration,
MLS implementation, and every external-provider exception remain separate
exact-head reviews and decisions.

## D1-D3 architecture

### D2: owner-device content custody

The proposed key hierarchy is:

1. Generate a high-entropy owner content root key on the verified client.
2. Use per-record data-encryption keys for a standard, independently reviewed
   AEAD construction. The exact algorithm, nonce/serialization discipline,
   library, rotation, and downgrade behavior are review gates, not settled by
   this packet.
3. Where the supported browser/authenticator/device combination exposes
   WebAuthn `prf`, domain-separate its output through an approved KDF and use
   the result only as key-encryption material to wrap the owner content key.
   Do not use an identity passkey, identity recovery code, host Data Protection
   key, or server-held secret as content recovery material.
4. Keep an offline Emergency Recovery Kit outside Andreja/operator custody. The
   kit must be versioned, authenticate the wrapped-key material, document the
   exact client/build needed to recover, and require a high-entropy owner-held
   recovery factor. `prf` absence must produce an explicit supported path or a
   closed admission result, never a silent weaker fallback.
5. Verify the client release against an independent trust root before key
   unwrap or decryption. A compromised device, browser, extension, signing
   chain, coerced unlocked session, or hostile verified client remains outside
   the protection claim.
6. Preserve the current ADR 0012 distinction: identity recovery and operator
   restore cannot recover content; total loss of usable keys plus the complete
   recovery kit makes content unrecoverable.

Current plaintext PostgreSQL/operator export behavior is not made conforming by
this proposal. A future migration must prove retention/disposition of old
copies, no plaintext fallback, synthetic restore, and rollback.

### D3: zero-egress local inference

The default assistant path must construct an `IChatClient` that calls a
loopback/local model runtime such as Foundry Local or Ollama. Before this path
can process protected content it must prove:

- no DNS, proxy, cloud credential, or non-loopback request;
- content-free logs, traces, crash reports, and support artifacts;
- cancellation, token/output, queue, storage, and model-cache bounds;
- deterministic synthetic conformance and failure/rollback behavior;
- explicit user visibility for model/version, local storage, and offline
  limitations.

External BYOK or Copilot is not a fallback. It remains disabled unless a later
decision names the exact account/provider/model, disclosure fields, recipient,
retention, deletion, scopes, billing unit, hard cap, stop condition, and
rollback. A local-provider failure must not silently route to a paid or remote
provider.

### D1: consented multi-person projections

Personal-vault keys never enter a shared workspace. A Trip or Household
workspace instead has:

- an independently generated RFC 9420 MLS group key state and epoch history;
- bilateral, purpose-bound consent and a fixed `DisclosureLevel`;
- derived/filtered projections created on the owner's client;
- member add/remove/revocation that rotates group secrets for future epochs;
- workspace-only metadata and retention controls;
- no claim that revocation recalls a plaintext copy, screenshot, export, or
  compromised offline member device.

The server stores encrypted shared-workspace objects and minimal routing
metadata. Group Travel (`M03.03`) and Federation (`M09`) remain blocked from
real people/content until this design, affected-person consent, revocation
limits, metadata, abuse/reporting, accessibility, and recovery evidence are
independently reviewed and Cyrus records the exact D1 scope.

### Option tradeoffs

| Option | D1 sharing | D2 custody/recovery | D3 inference | Tradeoff |
|---|---|---|---|---|
| A - recommended direction | Isolated MLS projections with explicit consent | Owner-device, `prf`-derived KEK, offline Emergency Recovery Kit | Zero-egress local default; separately approved external opt-in | Resolves the product tension but has the largest client, crypto, recovery, revocation, and evidence surface |
| B - conservative | Defer Group Travel and Federation | Owner-device custody using an explicitly reviewed alternate recovery path; or defer | Local only, no external providers | Lowest external-disclosure risk; delays collaboration and external model-dependent features |
| C - current self-host baseline | Existing multi-principal policy shapes only, no new live sharing | Continue operator-custodied PostgreSQL/export for Customer Zero self-hosting | Deterministic local plus operator-enabled BYOK | Faster dogfood, but does not meet ADR 0012's owner-device/content boundary |

## Required exact-head review gates

Any implementation/ratification proposal must bind architecture, security/
cryptography, privacy, responsible-AI, operations, accessibility, and quality
review to the exact candidate SHA. Required evidence includes:

- supported WebAuthn `prf` browser/authenticator/OS matrix and explicit failure
  behavior;
- independent cryptographic review of KDF domain separation, AEAD/nonce design,
  wrapping, key rotation, serialization, downgrade, and recovery;
- offline recovery, total-key-loss, device enrollment/revocation, client
  compromise, tamper, coercion, and immutable-client verification scenarios;
- MLS epoch, add/remove, revocation, stale client, copied projection, metadata,
  abuse, and cross-workspace isolation scenarios;
- local-model egress-negative tests and synthetic quality, latency, memory,
  cancellation, and accessibility evidence;
- plaintext-to-ciphertext migration, backup/restore, log/telemetry, and no-fallback
  negative tests;
- exact plan hash amendment under ADR 0000 plus separate acceptance records for
  the applicable ADRs.

## Pending ADR readiness

All four ADRs remain **Proposed**. Merging this packet is not ratification.

| ADR | Verified current evidence | Remaining disposition |
|---|---|---|
| 0006 Charter | Charter-seed reconciliation merged in PR #168 (`ccd4d8a`). The legal-advice/conflict-report routing prerequisite merged in PR #323 (`d9ffd0c`). ADR 0006 now identifies the current proposed charter digest `c5bae1b9…81008`; both prerequisites are complete as prerequisites, not as charter acceptance. | Cyrus separately accepts/rejects/holds an exact later charter/ADR/README/form/template revision; never infer acceptance from the prerequisite merges |
| 0007 Test framework | #96 recorded the direction and #112 closed through PR #226. Current `global.json` and all five test projects use `MSTest.Sdk 4.5.3` + Microsoft Testing Platform. The checked-in 2026-12-08 inventory records 67/67 DocsTests in each configuration and 513 Debug / 502 Release executions overall, all passing with zero skips. Graphical IDE execution remains explicitly unverified. | Cyrus records `Accepted` for an exact revision or keeps Proposed with the IDE caveat |
| 0011 Default-branch gates | On 2026-12-12 live ruleset `21199927` remained active with no bypass actors, linear squash PRs, resolved threads, Copilot review, strict current-head checks, and exactly four required contexts: Release build/test, formatting, NuGet audit, and C# SAST (DevSkim). Debug remains non-required evidence. | Cyrus records exact-revision acceptance. Re-evaluate any entitlement-dependent secret/push-protection consequence if #6 resolves the visibility question differently |
| 0012 Owner-device encryption | This packet clarifies the proposed `prf`/offline-recovery direction and isolates D1/D3 as separate explicit changes; current server/operator plaintext behavior remains nonconforming. | Exact `ADR 0012` v2, plan amendment, independent reviews, and Cyrus ratification required before any cutover |

The branch/routing/text reconciliation PR and the later ADR-acceptance PR must
remain separate. A reviewed packet can prepare several dispositions for one
focused Cyrus review, but each field below still requires its own recorded
answer and exact revision.

## Human decision record for #314

Record these fields at
[#314](https://github.com/Jamula/Andreja/issues/314); no checkbox, merge, agent
review, or issue closure substitutes for the record.

| Field | Values to record |
|---|---|
| D1 | `Option A - isolated MLS projections` / `Option B - owner-only defer` / `Option C - baseline` |
| D2 | `Option A - prf + Emergency Recovery Kit` / `Option B - reviewed alternate recovery` / `Option C - defer` |
| D3 | `Option A - local default + separately gated opt-in` / `Option B - local only` / `Option C - existing baseline` |
| ADR 0006 | `accept in a later atomic PR` / `amend` / `hold` |
| ADR 0007 | `accept exact revision` / `amend` / `hold` |
| ADR 0011 | `accept exact revision` / `amend` / `hold for #6` |
| ADR 0012 | `advance exact v2 for review` / `amend` / `defer` |
| Decision scope/revision | Substantive payload commit SHA, exact individual D1/D2/D3 and ADR scope, limits, prerequisites, residual risks, review links, expiry/review date |
| Authority URL | Permanent GitHub issue/comment or approved decision-artifact link |

Final M01 phase exit remains the separate human decision in
[#260](https://github.com/Jamula/Andreja/issues/260).

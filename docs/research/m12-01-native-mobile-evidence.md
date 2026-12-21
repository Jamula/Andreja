# M12.01 native mobile architecture and key-custody evidence

- **Issue:** [#358](https://github.com/Jamula/Andreja/issues/358)
- **Human gate:** [#281](https://github.com/Jamula/Andreja/issues/281)
- **Source baseline:** `origin/main`
  `03fdc260387e3ce74aabbaa5b4282043c6118b82`
- **ADR status:** ADR 0012 remains **Proposed**, not ratified.
- **Evidence status:** local, synthetic, contract-only. It is not a client
  implementation, device result, store result, cryptographic review, release,
  or architecture authorization.

## Authority and non-goals

This work package reuses the bounded issue contracts from #6, #38, #93, #158,
and #211. Current repository evidence supports paper comparison and synthetic
contract testing, but does not authorize provider/device access, accounts,
spend, cloud resources, real-data or participant work, push services, signing,
distribution, store submission, publication, or release.

There is no MAUI, iOS, or Android project or mobile workload in the reviewed
source/toolchain. The `.NET 11` and Node environment is sufficient only for
deterministic evidence tooling. A local mock is not evidence that a keystore is
hardware-backed, that WebAuthn `prf` is supported, that a signed client is
trusted, or that a native OS flow is correct.

No custom cryptography is implemented. The prototype uses opaque labels for
root, wrapping, client, and device state so the lifecycle can be tested without
creating, retaining, or transmitting key material.

## Architecture comparison

The comparison is deliberately recommendation-neutral. The two candidates
remain incomparable for a final decision until both complete the same exact
device and release matrix.

| Dimension | .NET MAUI Blazor Hybrid | Native iOS + Android | Required comparison evidence |
| --- | --- | --- | --- |
| UI and workflow reuse | One MAUI shell and shared Blazor UI/typed client contract | Native UI per platform over a shared typed core | Feature-parity inventory; interaction and error-state drift |
| Platform boundary | Bridge to iOS/Android lifecycle, accessibility, key, and trust APIs | Direct platform lifecycle, accessibility, key, and trust APIs | Exact OS/API matrix; bridge and binding failure injection |
| Maintainability | Fewer UI implementations; WebView/native bridge is a distinct failure surface | More UI/support code; fewer hybrid layers | Change-impact, defect, build-time, dependency, and support measurements |
| Accessibility | Shared web semantics do not prove native semantics | Native controls do not prove cross-platform consistency | VoiceOver/TalkBack, dynamic type, contrast, focus, reduced motion, error and recovery evidence |
| Performance | Shared code can reduce duplication; WebView/process/lifecycle overhead is unknown | Direct native UI can reduce hybrid overhead; two tuned paths are unmeasured | Paired cold start, interactive ready, memory, battery, low-memory, termination and recovery observations |
| Key custody | Requires reviewed native adapters for keystore and `prf` | Uses the same reviewed native trust boundary with platform-specific code | Supported OS/authenticator/device matrix and independently verified trust root |
| Offline behavior | WebView/browser state plus native lifecycle must be proven | Native lifecycle plus shared core must be proven | Intermittent/offline, process termination, stale client and migration scenarios |
| Primary risk | Hybrid accessibility and bridge parity can fail below the shared UI | Platform drift and duplicated support cost can compound | Equal critical/high failure-severity accounting |

The existing typed API and client boundary is reusable in either candidate. It
does not decide the mobile shell.

## Benchmark and evidence protocol

`scripts/evidence/mobile-keystore-evidence.mjs` defines a fail-closed input
contract for paired records. A record must identify the architecture, platform,
device model, OS version, exact 40-character candidate revision, release digest,
and observation samples. The required metrics are:

- cold start;
- interactive-ready latency;
- owner-device enrollment;
- Emergency Recovery Kit recovery;
- key-epoch rotation;
- device revocation;
- peak working set.

A complete comparison additionally requires:

- paired iOS and Android records for both candidates;
- one candidate revision, compatible release/digest metadata within each group,
  and matching device/OS provenance across architectures for each platform;
- the same supported-device, build, network, battery, thermal, and fixture
  conditions;
- cold and warm runs, intermittent/offline behavior, backgrounding, process
  termination, low-memory pressure, retry, and error-state measurements;
- median and p95 reporting without deleting slower or failed samples;
- exact command, environment, skip, artifact, and raw-observation references;
- performance and accessibility tests on the exact selected candidate, not an
  earlier prototype;
- independent architecture, security/cryptography, privacy, operations and
  accessibility review.

The checked-in smoke records use synthetic values only to prove aggregation and
fail-closed admission. They are deliberately ineligible for an architecture
comparison. No local timing is represented as MAUI-versus-native performance.

`evaluateArchitectureDecision` cannot select a candidate while performance,
accessibility, maintainability, hardware-keystore, `prf`, security, release-trust,
or migration evidence is incomplete. It also requires a same-revision
`disposition: proceed` record from #281 with an explicit device scope. #281,
rather than this repository artifact or a passing test, owns that authority.

## Accessibility contract

The exact client candidate must support these conditions before M12 exit:

1. VoiceOver and TalkBack announce enrollment, supported capability, untrusted
   client, lost-device, recovery, rotation, revocation, offline, retry, and
   unrecoverable-key states with comprehensible next actions.
2. Dynamic type, text spacing, 200%/400% zoom, contrast, non-color state cues,
   dark mode and forced/high-contrast modes remain usable where the OS supports
   them.
3. Focus order, switch/keyboard operation, modal/sheet behavior, external
   authenticator prompts, cancellation, timeout and return navigation remain
   predictable with no trap.
4. Recovery and irreversible loss are explicit owner decisions. An inaccessible
   authenticator or failed `prf` must not be presented as generic identity
   failure or silently weakened.
5. Automated checks supplement, but do not replace, real assistive-technology
   and human usability evidence on supported iOS/Android devices.

This work adds no mobile UI and therefore makes no WCAG, VoiceOver, TalkBack, or
native-platform conformance claim.

## Owner-device and passkey boundary

ADR 0012's proposed D2 key hierarchy is not ratified, and this prototype does not
implement it. The lifecycle model preserves these distinctions:

- an identity passkey authenticates an Andreja identity/session;
- identity recovery and hashed recovery-code state do not recover content;
- supported WebAuthn `prf` output is domain-separated through an approved KDF and
  may only serve as key-encryption material for wrapping an owner content key;
- raw `prf` output is neither persisted nor used as a record key;
- unsupported `prf` fails closed or enters a separately reviewed recovery path;
- an owner-held Emergency Recovery Kit plus a separate high-entropy recovery
  factor can recover content under a verified client;
- an operator, host Data Protection key, server credential, or identity
  recovery path cannot recover content;
- a verified client and independent trust root are required before unwrap;
- total loss of usable device access and the complete owner-held recovery
  material remains unrecoverable.

The deterministic state model accepts only `synthetic-contract` client and
`prf` evidence. It rejects untrusted, tampered, downgraded, raw-output, and
unsupported inputs.

## Threat and lifecycle evidence

| Threat | Local contract evidence | Residual evidence boundary |
| --- | --- | --- |
| Stolen/shared/unlocked device | Active-state checks and cooperative revocation model | No OS/keystore/session-lock proof; unlocked/coerced device remains a residual risk |
| Identity recovery substituted for content recovery | Explicit negative; owner kit plus factor is a different authorization | Production ceremony and recovery UX require independent review |
| `prf` downgrade or silent fallback | Unsupported capability and raw-output persistence fail closed | No authenticator/browser/device capability matrix |
| Tampered, downgraded, or unverifiable client | Trust checks execute before the opaque unwrap transition | No signing chain, attestation, or independent-root evidence |
| Recovery-kit theft, copy, coercion, or loss | Version, integrity and separate-factor checks | Human custody/usability and adversarial recovery evidence remain blocked |
| Offline or compromised revoked device | Revocation rejects future modeled server access and records the non-recall limit | Real device cannot be recalled; copied key/plaintext behavior remains unproved |
| Plaintext migration fallback | Incomplete encryption, copy disposition, rollback, restore, or no-fallback fields block admission | No real-data migration; legacy and provider copies require separate disposition |
| Rotation replay or rollback | Every active wrapper moves to a new opaque epoch; stale epoch fails | Platform keystore persistence, replay, downgrade and signed rollback remain blocked |

The state transitions covered by tests are:

1. owner-kit/factor recovery into a verified client;
2. enrollment of a second device from an active owner device;
3. rotation of every active opaque wrapper epoch;
4. cooperative lost-device revocation after verified active-owner-device or
   owner Emergency Recovery Kit authorization;
5. rejection of unknown, revoked, stale, tampered, downgraded, or untrusted
   clients;
6. rejection of unsupported `prf`, persisted raw output, and identity-only
   recovery.

## Migration contract

A later implementation proposal can become `migration-contract-ready` only
when it supplies:

- equal retained-source and owner-client encrypted record counts;
- an owner and approved disposition for every legacy plaintext/database,
  backup, log, archive and provider copy;
- a cutover that has no plaintext fallback;
- exact-revision rollback on preserved synthetic state;
- owner-key restore evidence distinct from identity/operator restore;
- a negative proving identity recovery cannot decrypt content.

That result still has `eligibleForActivation: false`. It is not permission to
migrate real data, alter retention, or ratify ADR 0012.

## Commands and local blockers

The deterministic suite is:

```powershell
node --check scripts\evidence\mobile-keystore-evidence.mjs
node --test scripts\evidence\tests\mobile-keystore-evidence.test.mjs
node scripts\evidence\mobile-keystore-evidence.mjs 0123456789abcdef0123456789abcdef01234567
```

Human/vendor blockers remaining after this package:

- supported real iOS/Android device and OS matrix, including low
  memory/battery/network, termination, recovery, tamper and rollback;
- independent hardware-keystore, WebAuthn `prf`, cryptographic-profile and
  release-trust review;
- signed immutable candidate/client artifacts and an independently
  authenticated verification root;
- manual VoiceOver/TalkBack and assistive-technology evidence;
- exact owner recovery usability, coercion, custody and irreversible-loss
  evidence;
- exact-device architecture selection, provider/store terms, accounts,
  distribution, privacy metadata and budget authorization through #281;
- ADR 0012 v2/plan re-ratification and the separate M12 proceed/extend/de-scope/
  stop decision.

The repository remains at the evidence-preparation stage. #358 and #281 remain
open; simulator-only or green synthetic tests cannot close either.

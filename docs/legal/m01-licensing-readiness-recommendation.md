# M01 licensing, IP, trademark, and contribution recommendation

**Status:** Counsel-ready recommendation packet; not legal advice or approved
policy

**Tracking:** [#6](https://github.com/Jamula/Andreja/issues/6)

**Evidence snapshot:** 2026-12-06; `main` baseline
`13e844dab3990b767dde0b9b8929216ec9134131`

**Decision boundary:** This packet prepares a decision. It does not change
repository visibility, `LICENSE`, recipient access, contribution intake,
trademarks, namespace ownership, release authority, or any external policy.

## Recommended disposition

**Preserve the current Apache-2.0 file and every already-made grant, and make no
license, visibility, access, or contribution change yet.** The repository is
already observed as public, so the historical "keep private" premise in the
2026-08-23 evaluation cannot be used to describe the current state. It remains
prohibited to infer that the public state or any prior distribution was
authorized, or to attempt to claw back rights from versions recipients may
already have received.

For counsel evaluation, the leading prospective strategy is a **controlled
artifact-specific open-core boundary**:

- publish an interoperability protocol/specification only under a separately
  reviewed permissive/copyright and patent posture;
- use Apache-2.0 as a leading candidate for SDKs, schemas, conformance tools,
  and executable examples because the patent language is explicit, subject to
  the actual rights-holder and prior-grant analysis;
- use a separately reviewed prose-document license for non-code documentation;
- retain the hosted control plane, marketplace operations, trust/review
  machinery, and differentiating service implementation under a counsel-drafted
  proprietary, commercial, or source-available boundary;
- reserve Andreja marks and require a compatibility/trademark policy;
- use a DCO only for a stable open-source-only inbound/outbound model; if the
  selected model needs commercial alternatives, dual licensing, or broad
  relicensing, use a counsel-drafted individual/corporate CLA with the exact
  copyright and patent rights needed. Do not call a CLA an assignment unless it
  actually transfers ownership.

This is a business and counsel question, not an adopted license. External
contributions remain paused until Gate B is separately approved.

## Bounded source audit

| Surface | Verified observation | Limit |
|---|---|---|
| GitHub repository | Public, Organization-owned, default branch `main`; GitHub license metadata reports Apache-2.0 | Current API metadata does not establish when visibility changed, whether it was authorized, or prior recipients and versions |
| Access and distribution | One listed collaborator, zero pending invitations, zero API-listed forks, zero releases | Does not cover clones, archives, screenshots, attachments, forwarded copies, removed access, or off-platform distribution |
| History | 187 commits and eight distinct Git identity lines in `HEAD` ancestry at the evidence check | Git identity is not copyright ownership, employment status, human authorship, or chain-of-title proof |
| Repository license | Root `LICENSE` is the Apache License 2.0 text; `NOTICE` supplies attribution and Section 6 trademark notice | A license file alone does not establish rights in every file or every prior distribution |
| Contribution controls | `CONTRIBUTING.md` states Gate B is paused; `SECURITY.md` identifies no tagged production release | Public issue access remains distinct from approved code contribution |
| Existing analysis | [`license-evaluation.md`](license-evaluation.md), [`licensing-decision-packet.md`](licensing-decision-packet.md), and [`repository-evidence-inventory.md`](repository-evidence-inventory.md) record the legal hypotheses, questions, and sanitized evidence boundaries | None is counsel sign-off or a privilege record |

The current public record still cannot establish:

1. who received each prior version or artifact;
2. who owned each material copyright, patent, trademark, domain, or namespace
   at the relevant time, including employer/consultant obligations;
3. which human-authored and AI-assisted material can be validly licensed;
4. which patent filing, defensive-publication, or freedom-to-operate decisions
   are appropriate;
5. which recipient identities, agreements, counsel communications, entity
   facts, or private decisions exist outside the reviewed repository.

Sensitive evidence belongs in a counsel-directed confidential matter file, not
in this repository or a GitHub comment.

## Options and tradeoffs

| Option | Benefit | Material cost or risk |
|---|---|---|
| Full proprietary/prospective closed source | Strongest future control over implementation and hosted economics | Cannot reverse valid Apache-2.0 rights in versions already received; narrower ecosystem and more contracting |
| Source-available commercial terms | Visible source with reviewed use restrictions and controlled self-hosting | Not necessarily open source; custom compliance and contributor/relicensing friction |
| Time-delayed open source | Temporary commercial window with eventual open terms | Version/change-date administration; prior Apache versions remain separate |
| Controlled open core (**recommended candidate**) | Interoperable protocol/SDK ecosystem while preserving service, control-plane, and marketplace boundaries | Boundary ambiguity, dependency and support costs, and continued need for a strong trademark/conformance policy |
| Full permissive open source | Lowest adoption friction and broad reuse | Weak source-code exclusivity; brand, trust, service execution, and community quality become primary control points |
| Dual license | Open community path plus negotiated commercial rights | Requires broad ownership/relicensing authority for every included contribution |

## Required artifact matrix

| Artifact | Candidate direction for counsel review |
|---|---|
| Federation/protocol specification | Public specification plus a reviewed royalty-free patent/copyright instrument; exact governance and essential-claims scope required |
| Schema/IDL, SDK, conformance tools, code examples | Leading candidate: Apache-2.0-compatible permissive licensing, with package-level notices and generated-code clarity |
| Prose and architecture documentation | Leading candidate: a separately selected prose license with embedded-code, trademark, and asset treatment defined |
| Reference implementation and differentiating runtime | Proprietary, source-available, or selected open-core modules according to a reviewed economic/security boundary |
| Hosted control plane, marketplace, first-party services | Commercial/proprietary service boundary with separate privacy, support, publisher, and portability terms |
| Names, marks, compatibility claims, package/domain/namespace identifiers | Reserved under a counsel-approved ownership, clearance, use, and enforcement policy |

## Risks, questions, and stop conditions

### Counsel questions

1. For each material version and artifact, who had authority to license it and
   what rights did identified recipients actually receive?
2. Which portions of the repository are covered by the root Apache text, and
   do notices, third-party materials, generated assets, or AI-assisted material
   require separate treatment?
3. Can the proposed prospective segmentation be implemented without purporting
   to restrict prior Apache-licensed copies or third-party rights?
4. Which entity/individual should own each asset class, and what assignments or
   employer/corporate authorizations are still required?
5. Which filing, defensive-publication, covenant, standards, or
   freedom-to-operate steps must precede release?
6. Is the Andreja mark clear and protectable for the intended software, hosted
   service, marketplace, and launch jurisdictions?
7. Which DCO, CLA, corporate CLA, assignment, marketplace, and release terms fit
   the selected artifact matrix and contributor jurisdictions?

### Cyrus decision questions

1. Rank the ecosystem goals: independent implementation, SDK adoption,
   self-hosting, outside contributions, or marketplace supply.
2. Choose which implementation/services remain exclusive and whether delayed
   conversion is acceptable.
3. Decide the owner/IP vehicle, professional-services scope, risk tolerance, and
   commercial value of dual/relicensing authority.
4. Approve only separately scoped recipient access, external contribution
   intake, or artifact publication after the corresponding Gate A, B, or C
   checklist is satisfied.

Stop if evidence of missing rights, incompatible obligations, an unsafe
disclosure, a conflicting prior grant, or an unreviewed trademark/patent action
appears. Preserve evidence and reopen the affected scope rather than changing
policy to resolve uncertainty.

## Human record required to close #6

Keep [#6](https://github.com/Jamula/Andreja/issues/6) open until Cyrus and
qualified counsel record, at minimum:

| Field | Required value |
|---|---|
| Decision URL | Public link to the scope-safe decision record |
| Exact source revision | Commit SHA or immutable artifact digest reviewed |
| Outbound matrix | Approved disposition for each artifact class |
| Inbound mechanism | DCO, individual/corporate CLA, assignment, or no external intake |
| IP/patent disposition | Ownership/assignment direction, patent strategy, FTO direction |
| Trademark/namespace disposition | Clearance, owner, policy, and publication scope |
| Governance disposition | Collaborator admission/removal and release authority |
| Separate gate outcomes | Gate A, B, and C each `approved`, `held`, or `out of scope` |
| Conditions and expiry | Scope, jurisdiction, exceptions, evidence links, and next review |
| Disclosable authority | Cyrus approval plus qualified-counsel confirmation suitable for public reference |

Do not put agreements, recipient identities, counsel advice, employment or
invention evidence, or private engagement details in that public record. This
packet supplies the sanitized recommendation and remaining decision fields; it
does not substitute for the required human and qualified-counsel decisions.

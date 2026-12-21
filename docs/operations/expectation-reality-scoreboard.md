# Expectation versus reality scoreboard

- **Status:** Proposed status record. Not a plan amendment, not an acceptance
  record, and not a phase exit.
- **Reviewed commit:** `b92232616b9da4781ed1c1f24315df47d6e1bc`
- **Reviewed at:** 2026-12-21
- **Issue:** [#372](https://github.com/Jamula/Andreja/issues/372)

[`docs/plan.md`](../plan.md) remains authoritative over this note. Accepted ADRs
remain authoritative. This file does not amend vision, trust boundaries, or the
Phase 0 envelope. That remains an ADR 0000 re-ratification, not a status note.
Proposed ADRs, including ADR 0006, ADR 0007, ADR 0011, and ADR 0012, are not
accepted here.

An earlier draft named `71470cfcdffcc489ee89a76b6b7f6ed88a47346b`, then
`175b17b74bdb4a92936ab09ba4efffef81cb0f9c`. `main` has since merged only
package bumps: the OpenTelemetry exporter bump in
[#384](https://github.com/Jamula/Andreja/pull/384) and the MimeKit bump in
[#382](https://github.com/Jamula/Andreja/pull/382). This refresh names the new
base. Exit-checklist, plan, and README bytes did not change between those
commits. Fail review if the reviewed commit above is not the pull-request
base. Refresh this scoreboard in the same pull request that changes an exit
row, a milestone owner, or a current architecture claim. A closed issue, a
merged pull request, or a green test run does not pass a gate.

The README progress chart merged in
[#388](https://github.com/Jamula/Andreja/pull/388) is a separate execution view.
Do not replace this scoreboard with that chart. Do not treat the chart as a
phase exit. Contract-only merges do not move the chart, and they do not check
an exit row.

## M01 and M02

M01's goal is coherent governance: ledger separation, a licensing and IP
posture, and reconciled privacy and trust boundaries, while the Phase 0
envelope stays at $0 with no cloud provisioning. M02's goal is the independent
self-hosted walking skeleton: .NET 11 where supported, content-suppressed
OpenTelemetry, passkey recovery, tenant isolation, proposal confirmation and
audit, portability, and signed OCI provenance.

On the reviewed commit, the Phase 1A walking skeleton is on `main`. Phase 1A
exit is not claimed. The README chart names a local-loop proof on ancestor
`8372845ea9bc411488a6358ff9e455bf5ee1af05`. This review did not re-run that
loop, so this note does not call the loop re-proved.

| Milestone | Goal | Evidence on the reviewed commit | Open owner | Blocker class |
| --- | --- | --- | --- | --- |
| M01 | Record a disclosure-approved licensing, IP, trademark, and contribution disposition. | License evaluation is counsel-ready research, not approved policy. Repository metadata is not approval. | [#6](https://github.com/Jamula/Andreja/issues/6) | external |
| M01 | Resolve owner-only decryption versus cross-person sharing before any sharing design. | The D1 conflict is unresolved. No sharing exception is recorded. | [#314](https://github.com/Jamula/Andreja/issues/314) | human |
| M01 | Choose proceed, extend, de-scope, or stop for Phase 0. | No M01.99 disposition is recorded. | [#260](https://github.com/Jamula/Andreja/issues/260) | human |
| M02 | Produce the restore, keyless-tag, and two-revision rollback proofs the exit checklist still requires. | Restore tooling and the keyless workflow exist. A qualifying hosted tag, a candidate-revision restore receipt, and two approved signed revisions do not. Closed [#211](https://github.com/Jamula/Andreja/issues/211) does not complete these proofs. | [#313](https://github.com/Jamula/Andreja/issues/313) | evidence |
| M02 | Accept numeric bounds, assistive-technology review, and residual risk, then choose proceed, extend, de-scope, or stop. | [`m02-operating-bounds.proposed.json`](../phase-1a/m02-operating-bounds.proposed.json) is proposed and unapproved. Assistive-technology review is outside the merged proof. No M02.99 disposition is recorded. | [#261](https://github.com/Jamula/Andreja/issues/261) | human |

[#38](https://github.com/Jamula/Andreja/issues/38) remains the open M02 epic.
It is a tracker, not exit evidence. Open dependency pull requests
[#328](https://github.com/Jamula/Andreja/pull/328),
[#329](https://github.com/Jamula/Andreja/pull/329),
[#330](https://github.com/Jamula/Andreja/pull/330), and
[#383](https://github.com/Jamula/Andreja/pull/383) are not product progress.
[#382](https://github.com/Jamula/Andreja/pull/382) merged on the reviewed commit
as a MimeKit package bump.
[#384](https://github.com/Jamula/Andreja/pull/384) merged earlier as an
OpenTelemetry exporter package bump. Neither bump changes an exit row, and
neither is product progress.
[#331](https://github.com/Jamula/Andreja/pull/331) and
[#332](https://github.com/Jamula/Andreja/pull/332) are closed. Reconciliation
before a release candidate stays with
[#370](https://github.com/Jamula/Andreja/issues/370) and is not an exit row.

## Unchecked Phase 1A exit rows

Re-checked [`docs/phase-1a/exit-checklist.md`](../phase-1a/exit-checklist.md) at
the reviewed commit. Six rows are unchecked. Each names an open issue. No
duplicate decision issue was opened. A new docs checker is out of scope; this
list is the manual check.

1. FinOps lead supplies and Cyrus approves numeric Phase 1A model-spend limits.
   Open owner: [#261](https://github.com/Jamula/Andreja/issues/261) (`human`).
   [#313](https://github.com/Jamula/Andreja/issues/313) may prepare numbers. It
   does not approve them.
2. A reviewed hosted version-tag run produces the keyless Sigstore bundle and
   verifies offline. Open owner:
   [#313](https://github.com/Jamula/Andreja/issues/313) (`evidence`). Human tag
   authorization stays in [#261](https://github.com/Jamula/Andreja/issues/261).
3. Encrypted PostgreSQL logical restore plus identity and key recovery, including
   restored passkey sign-in. Open owner:
   [#313](https://github.com/Jamula/Andreja/issues/313) (`evidence`). Approved
   recovery custody stays in
   [#261](https://github.com/Jamula/Andreja/issues/261).
4. Restart and approved update/rollback across two signed revisions. Open owner:
   [#313](https://github.com/Jamula/Andreja/issues/313) (`evidence`). Cyrus's
   two-tag authorization stays in
   [#261](https://github.com/Jamula/Andreja/issues/261).
5. Phone, tablet, and desktop experience, including human assistive-technology
   review. Open owner: [#261](https://github.com/Jamula/Andreja/issues/261)
   (`human`). Merged viewport and keyboard evidence does not check this row.
6. Current threat, privacy, and cost evidence, approved numeric SLO, RPO, RTO,
   retention, and spend bounds, and explicit residual-risk acceptance. Open
   owner: [#261](https://github.com/Jamula/Andreja/issues/261) (`human`).

## Issue classification

Classified against this review. Closure is not authority.

- [#6](https://github.com/Jamula/Andreja/issues/6) is open. It is a human gate
  waiting on an external counsel record. Cyrus must still record the
  disposition in that issue. Class: `external`.
- [#38](https://github.com/Jamula/Andreja/issues/38) is open. It is the M02
  roadmap epic, not an exit proof. Class: tracker, not a passed gate.
- [#44](https://github.com/Jamula/Andreja/issues/44) is closed. Closure did not
  check the six rows above and did not exit Phase 1A.
- [#93](https://github.com/Jamula/Andreja/issues/93) is closed. Closure did not
  approve publication.
- [#158](https://github.com/Jamula/Andreja/issues/158) is open. It owns feedback
  operational readiness and the publication launch gate. Class: `human`. It is
  not an M01 or M02 exit, and it is not publication approval.
- [#260](https://github.com/Jamula/Andreja/issues/260) is open. It is the M01.99
  human gate. Class: `human`.
- [#261](https://github.com/Jamula/Andreja/issues/261) is open. It owns numeric
  bounds, assistive-technology review, and residual-risk acceptance, and it is
  the M02.99 human gate. Class: `human`.
- [#313](https://github.com/Jamula/Andreja/issues/313) is open. It owns restore,
  keyless-tag, and two-revision rollback evidence. Class: `evidence`. It does
  not waive checklist rows.
- [#314](https://github.com/Jamula/Andreja/issues/314) is open. The D1 conflict
  is unresolved. Class: `human`. One decision would not accept the charter or
  ADR 0006, ADR 0007, ADR 0011, or ADR 0012.

## Later milestones are inventory

M03–M15 issues [#262](https://github.com/Jamula/Andreja/issues/262)–[#287](https://github.com/Jamula/Andreja/issues/287)
and [#333](https://github.com/Jamula/Andreja/issues/333)–[#365](https://github.com/Jamula/Andreja/issues/365)
are inventory, not permission to implement. Do not staff email, calendar,
health, marketplace, or mobile work to make progress while M01 and M02 are
blocked.

State checked on 2026-12-21, not a body-by-body reread:

- [#262](https://github.com/Jamula/Andreja/issues/262)–[#287](https://github.com/Jamula/Andreja/issues/287)
  are open.
- [#333](https://github.com/Jamula/Andreja/issues/333),
  [#334](https://github.com/Jamula/Andreja/issues/334), and
  [#337](https://github.com/Jamula/Andreja/issues/337)–[#365](https://github.com/Jamula/Andreja/issues/365)
  are open.
- [#335](https://github.com/Jamula/Andreja/issues/335) is closed and deferred to
  Jamula/Travel. It is not an Andreja work package. Trip planning, itineraries,
  reservations, travel documents, family trip collaboration, and trip loyalty
  stay in Jamula/Travel. Andreja keeps tasks and links only. A link is not
  sharing authorization.
- [#336](https://github.com/Jamula/Andreja/issues/336) is closed as completed.
  That closure is not an M04 exit and does not authorize the rest of M04–M15.

The 2026-12-21 execution cut names the daily-driver gap as the next Andreja
outcome after these open gates. This note does not authorize that work.

## D1 conflict

Owner-only decryption versus cross-person sharing stays unresolved in
[#314](https://github.com/Jamula/Andreja/issues/314). Do not invent a sharing
exception. Do not implement Group Travel in Andreja.

## What this review did not re-verify

- The local loop cited by the README chart was not re-executed. Its named
  commit is an ancestor of the reviewed commit. That is not a new proof.
- M03–M15 issue bodies were not re-read one by one. Open and closed state was
  checked. [#335](https://github.com/Jamula/Andreja/issues/335) and
  [#336](https://github.com/Jamula/Andreja/issues/336) are the state exceptions.
- Restore, keyless-tag, and rollback commands were not re-run. Those rows stay
  unchecked because the checklist and
  [#313](https://github.com/Jamula/Andreja/issues/313) still say the qualifying
  artifacts are missing.

## Non-goals

No phase exit. No ADR acceptance. No charter ratification. No publication. No
cloud provisioning. No new M03–M15 work packages.

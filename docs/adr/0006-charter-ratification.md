# ADR 0006: Ratify the Andreja company charter

- **Status:** Proposed
- **Date proposed:** 2026-08-23
- **Approver:** Cyrus Jamula
- **Decision owner:** Cyrus Jamula
- **Tracking issue:** [#3](https://github.com/Jamula/Andreja/issues/3)
- **Charter:** [`docs/charter.md`](../charter.md)
- **Proposed charter SHA-256:** `c5bae1b99c420823a3bf4a1586cd295e20a0b28c8540620d9b61d92d12881008`

## Context

`docs/charter.md` is a proposed company charter. It does not become authoritative
merely because this ADR or its implementation pull request is merged. Cyrus
retains the ratification decision.

The accepted platform plan governs architecture and roadmap. If this charter is
ratified, it governs mission, ethics, stakeholder rights, and human authority.
Conflicts become tracked `type:decision` issues and are reconciled by amendment
to the governing artifact.

## Proposed decision

Ratify the exact content-addressed version of `docs/charter.md` recorded here,
subject to Cyrus's explicit approval.

Acceptance is a reviewed pull request in which Cyrus's decision is recorded and
this ADR says `Status: Accepted` with the SHA-256 of the exact charter content in
that same pull request. A merge while this ADR remains Proposed is not
ratification.

## Acceptance checklist

Before an acceptance pull request is opened or merged, these prerequisites must
already be satisfied:

- [x] Reviewed amendments reconciled the plan's charter seed in PR #168
  (`ccd4d8a`) and the conflicting framework text in PR #323 (`d9ffd0c`).
  A later acceptance pull request must cite both merges and their exact SHAs.
  This completion is prerequisite evidence only, not charter acceptance.
- [x] The plan amendment merged in PR #168 resolved the known seed divergences:
  `Publish measurable indicators... before GA` versus the charter's internal
  indicator regime, and `inspect reasoning` versus `understand material
  recommendations`.
- [x] The framework amendment merged in PR #323 split non-privileged legal research
  from requests for legal advice or privilege-sensitive handling. It must also
  label the security- and privacy-incident RACI rows as confirmed
  non-conflict-class while preserving a distinct direct external-recipient row
  with no Cyrus access for conflict-class reports. Agent research is neither
  counsel nor privilege and does not create a privileged channel. This
  prerequisite merge does not ratify the charter.

After those prerequisite amendments have merged, the acceptance pull request
must make these changes atomically:

- [ ] Record Cyrus's explicit approval, decision date, and the accepting pull
  request.
- [ ] Change this ADR's status to `Accepted` and replace the candidate hash with
  the current SHA-256 of the exact `docs/charter.md` content.
- [ ] Change `docs/charter.md` from proposed to ratified and change the README
  description from proposed/pending to ratified.
- [ ] Make charter-impact fields explicitly required in
  `.github/ISSUE_TEMPLATE/decision.yml` and
  `.github/pull_request_template.md`, including issue validation and the pull
  request gate.
- [ ] Run documentation consistency, YAML, Markdown/link, and diff checks and
  record their exact results.
- [ ] Do not represent agent research as legal advice, trademark clearance, or
  counsel approval.

## Consequences while Proposed

- `docs/plan.md` and ADR 0000 remain authoritative for architecture, roadmap, and
  the charter seed.
- The proposed charter informs review but does not supersede the plan or claim
  ratification.
- Documentation consistency checks do not enforce the candidate charter hash
  until this ADR becomes Accepted.

## Amendment policy after acceptance

Every material charter amendment records its issue, pull request, approver,
decision date, new charter SHA-256, and whether Cyrus approved an amendment or
re-ratification. Documentation CI must fail if an Accepted ADR hash no longer
matches `docs/charter.md`.

# Local public-site privacy review

**Artifact:** `Andreja.PublicSite` `local-v2`  
**Review date:** 2026-12-06  
**Expiry:** 2027-03-06  
**Disposition:** PRIVATE LOOPBACK ARTIFACT ONLY; PUBLICATION BLOCKED

## Data and trust boundary

The generator reads only reviewed repository content, source evidence and local
configuration. The emitted site contains ordinary static HTML, CSS, JavaScript,
search content, policy records and integrity metadata. It has no application
project reference, runtime dependency, database, identity state, tenant ID,
cookie, token, task, prompt, connector payload, feedback form, analytics,
service worker, remote font, remote script or network call.

Search is a pre-generated index evaluated in browser memory. It does not submit,
persist or export the query. The loopback preview accepts only GET, exact Host
and manifest-listed paths. `noindex`, robots directives and `X-Robots-Tag` are
defense in depth, not access control.

## Host boundary not reviewed

IP addresses, request paths, headers, timing, CDN caches, provider support access,
subprocessors, residency, retention and deletion are deployment properties. No
host is selected or approved. Therefore this review does **not** support a
claim that a future hosted site collects no tracking data.

Before any host review, the decision record must identify the origin, deployment
identity, request-log fields, retention, access, processor/subprocessor chain,
region/transfers, deletion, incidents, rollback and budget. A host change
invalidates this review and the affected publication gate.

## Evidence and controls

Automated evidence must show:

- no `<form>`, app route, cross-origin URL, cookies or Web Storage;
- CSP `connect-src 'none'`, no remote script/style/image/font, and strict local
  security headers;
- search uses DOM text nodes rather than raw HTML insertion;
- generated pages and search derive from identical versioned metadata;
- manifest, SPDX dependency inventory and unsigned in-toto provenance are exact
  and tamper-evident within the retained artifact set;
- the publication gate is complete and every item remains
  `BLOCKED-HUMAN-DECISION`;
- `security.txt` is an unpublished review fixture, not a monitored site contact.

These checks are fail-closed local controls, not a certification, legal
conclusion or substitute for host/provider review.

## Correction path

On privacy failure, stop the preview, do not serve or copy the affected artifact,
remove the local output and rebuild into a new directory after correction.
Record the affected route/version, data class, evidence, owner, exact fix and
retest. Public copies or host logs require the separately approved incident and
withdrawal process. This document expires on 2027-03-06 or earlier upon a
material source, dependency, network, storage, host, policy or gate change.

# Public website Phase 0 packet

- **Status:** Phase 0 research; artifact boundary accepted narrowly; no publication or deployment
- **Issue:** [#94](https://github.com/Jamula/Andreja/issues/94)
- **Phase:** 0 (local and paper research only)
- **Decision owner:** Cyrus
- **Last reviewed:** 2026-12-06

This packet defines an information architecture and recommends a delivery
boundary for a future Andreja public/help site. It does not authorize a domain,
hosting account, public endpoint, product claim, feedback intake, analytics,
sponsorship, or any connection to the authenticated application.

## Artifacts

- [Design, hosting, and review matrix](design-hosting-matrix.md)
- [Claims inventory](claims-inventory.md)
- [ADR 0008](../adr/0008-public-website-artifact-boundary.md) — accepted
  product-data-free static artifact boundary only
- [Local prototype](prototype/README.md)
- [Unpublished local build and authoring guide](local-build.md) — closed
  issue #93 implementation slice; not production-generator selection or
  publication authority. Publication remains gated on
  [issue #158](https://github.com/Jamula/Andreja/issues/158); closure of #93
  did not approve publication.
- [Accessibility evidence and manual-review gate](accessibility-evidence.md)
- [Product-data/privacy boundary review](privacy-review.md)

## Recommendation in one sentence

Build a reproducible, vendor-neutral, pre-generated static artifact; deploy it
independently from Andreja application and user-data systems; search a
pre-generated index entirely in the browser; and introduce SSR only after a
recorded requirement and measured proof show that static delivery is
insufficient.

The production source-repository location remains governed by
[`docs/plan.md`](../plan.md): the current plan calls for a separate project in
this repository. A future separate-repository proposal must resolve source,
license, content, and release ownership through the plan's amendment policy.
The artifact and deployment boundary in this packet remains portable either way.

## Product context retained by this packet

The intended readers are prospective users, self-host operators, developers,
support seekers, and trust reviewers evaluating Andreja without signing in or
exposing product data. This audience is inferred from the ratified plan and must
be validated before public launch.

Andreja's approved direction centers human agency, user-owned data,
independently operable self-hosting, and purpose-scoped capabilities. Broad
market demand, production readiness, managed availability, pricing, public
brand assets, testimonials, benchmarks, and public-site conformance are not
established. The working product name is not trademark or domain clearance.
Future content must state what is planned, proven, limited, and unavailable
without ambiguity.

## Phase boundary

The original Phase 0 executable artifact is a local prototype. It has no remote
dependencies, form submission, authentication, cookies, storage, telemetry, or
product-data path. Open it locally as described in the prototype README. Do not
publish it: its wording is deliberately labeled as planning content and its
routes, contacts, legal text, and claims are incomplete.

Closed issue #93 supplied an independently buildable local static field guide
in `src\Andreja.PublicSite`, with isolated artifact tests. That closure did not
approve publication; open issue #158 still owns the publication gate. Its configuration
rejects every publication mode and emits an explicitly blocked ordered
publication gate, strict noindex/security controls, a private `security.txt`
review fixture, static search, exact source/artifact hashes, an SPDX 2.3
dependency inventory and unsigned in-toto provenance. See the
[local build guide](local-build.md) for the narrower implementation boundary
and remaining acceptance gates. ADR 0008 accepts only the product-data-free
static artifact boundary; this local implementation does not select a production
generator or activate the future public site.

Phase 0 review is loopback-only or private and access-controlled. Public Pages,
public previews, CDN delivery, and DNS publication must be disabled; a future
approved private preview must enforce authorization and expiry. `noindex`,
robots directives, and `X-Robots-Tag` are not authorization.

Earlier on 2026-08-25, the repository's GitHub Pages endpoint
`https://jamula.github.io/Andreja/` publicly built from `main:/docs`.
Unauthenticated requests returned `200` for `/plan`,
`/public-website/prototype/`, `/phase-1a/evidence-44`, and
`/legal/regulatory-applicability`. The whole `docs/` tree was in the Pages
source with no `_config.yml` or `.nojekyll` exclusion. That was an unapproved
Phase 0 nonconformance.

Closed issue [#114](https://github.com/Jamula/Andreja/issues/114) records
containment. The Pages `DELETE` returned `204` at
`2026-08-25T15:55:36Z`; the Pages API then returned `404`. All four routes
reached stable `404` at `2026-08-25T16:06:55Z` after bounded CDN expiry and
were independently reconfirmed `404`. Issue #114 closed with no repository
changes. The Pages-specific merge hold on PR
[#113](https://github.com/Jamula/Andreja/pull/113) is lifted; normal draft,
review, and merge gates still apply.

Third-party/client caches, search-engine copies, previously downloaded bytes,
and provider-retained request logs may persist outside repository control.
Containment of the active Pages origin does not claim their deletion.

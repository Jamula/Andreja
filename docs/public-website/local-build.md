# Unpublished local field guide

This implementation is a private local evaluation slice, **not public-site
activation** or production-generator approval. ADR 0008 accepts only the
product-data-free static artifact boundary; the current .NET generator is not
selected for production. It creates ordinary HTML, CSS, JavaScript, metadata
and integrity records independently of AppHost, identity, PostgreSQL and every
product-data plane. No cloud resources or paid tools are used. Closed
[issue #93](https://github.com/Jamula/Andreja/issues/93) did not approve
publication. Public publication remains gated on open
[issue #158](https://github.com/Jamula/Andreja/issues/158).

## Build, verify and review

From the repository root with the pinned .NET 11 SDK:

```powershell
dotnet build src\Andreja.PublicSite\Andreja.PublicSite.csproj --configuration Release
dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- build src\Andreja.PublicSite\Content src\Andreja.PublicSite\Content\local.config.json artifacts\public-site
dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- verify artifacts\public-site
dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- check-publication-gate artifacts\public-site
node scripts\public-website\local-preview.mjs artifacts\public-site
```

Visit `http://127.0.0.1:4173/`; stop the preview with Ctrl+C. The optional final
build argument is the UTC review/build date (`yyyy-MM-dd`); omitting it uses
today's UTC date. Rebuilds with identical sources, config and date have identical
bytes. An historical build date is for reproducing local artifacts, not extending
evidence: `verify` rejects expired content at startup, and the preview rechecks the
earliest chapter expiry on every request against the current UTC date. It returns
HTTP 410 with no content once that day begins, even if the server was already
running. Expired artifacts cannot be previewed without re-reviewing the content.
An historical date also requires source content reviewed no later than that date;
use the corresponding historical checkout when reproducing an older artifact.

Use a **new or empty dedicated output directory** for each build. The generator
never deletes or overwrites existing output. Do not serve the repository root,
the whole `docs` tree or generated files on a non-loopback interface.

The supplied preview adapter validates the artifact before listening, binds only
`127.0.0.1`, requires its exact Host header, accepts GET only, exposes only
manifest-listed files, and applies `headers.json` to every response. It checks each
file's hash again before serving it. It neither proxies nor calls the app. The
adapter rejects malformed request targets with 400, missing files with 404 and
changed bytes with 409. Unexpected artifact-read failures return 500 and emit
only a fixed diagnostic, never filesystem paths, request data or exception text.
Rejected requests do not terminate the preview. The fixed local port fails if
occupied; change the reviewed config to another unprivileged port and build a new
artifact. The browser validator intentionally targets the committed
`http://127.0.0.1:4173` origin; if changing the port, update its explicit
`previewUrl` and keep that browser-navigation destination loopback-only. Microsoft
Edge is used only by the optional browser validator, not by the generator or
preview.

The generated artifact does not enforce host security by itself. A generic file
server may ignore `headers.json`; use the supplied adapter for header evidence.
The HTML meta CSP is defense in depth and cannot enforce `frame-ancestors`.
HSTS is deliberately absent on local HTTP. `noindex`, robots and no-store do
**not** provide authorization. This adapter is not an approved private network
preview, production server or publishing mechanism.

## Configuration and publication boundary

`local.config.json` accepts exactly:

- `mode`: `local-unpublished`
- `baseUrl`: canonical `http://127.0.0.1:<1024-65535>/`, with no user info,
  path prefix, query or fragment
- `headerProfile`: `local-strict-v1`

Unknown JSON fields, all public/production/private-preview modes, domains,
wildcard binds and permissive header profiles fail closed before output is
written. There is intentionally **no approval boolean or activation switch**.
Any future publication implementation needs a separate reviewed authority and
must validate the applicable launch records; changing config cannot grant it.

Analytics, remote search, feedback submission, sponsorship, account forms,
product-data access and app routes are absent. Links remain inside this guide.
Canonical app/runbook source references are displayed as repository paths, not
copied wholesale or exposed as authenticated links.

## Authoring and stale-page checks

Author `src\Andreja.PublicSite\Content\site.json` as plain text sections, never
raw HTML. The generator encodes text; the search renderer uses text nodes.
Each page needs:

- unique safe slug, title and named owner;
- `local-v<number>` doc version and `en` locale at site level;
- last-reviewed and expiry dates (future expiry, at most 90 days from review);
- resolvable repository evidence under `docs`, `src` or `scripts`, plus the
  explicitly allowlisted root policy files;
- related chapter slugs that exist in the same version;
- **empty** `claims`: this implementation cannot approve public claims.

`publication-gate.json` must contain the complete ordered inventory for
name/domain/trademark, charter/public wording, legal/privacy/security,
budget/hosting, claims, accessibility, support capacity, release/provenance,
rollback and feedback readiness. Every row retains an accountable owner,
authority, evidence, correction path, review date and expiry. Every status is
required to remain `BLOCKED-HUMAN-DECISION` and the overall disposition is
`BLOCKED`; no source or configuration value can grant publication.

The whole site is visibly local planning/repository guidance, not a public claim
source. The existing [claims inventory](claims-inventory.md) remains controlling
for future exact wording, owner, version, evidence hashes, reviewers, human
approval, expiry and withdrawal. Merely adding a claim ID or editing a date is
not review or approval. Public claims are rejected even when an ID exists.
Review material source changes immediately, not only at the scheduled expiry.

HTML and search are generated from the same metadata. Verification recomputes
page/index content, checks versions/dates, headers, file inventory, hashes, links
and fragment targets. Asset checks reject common network, persistence,
dynamic-code and raw-HTML insertion APIs; these checks are guardrails, not a
complete JavaScript sandbox or substitute for source review.

`manifest.json` records SHA-256 hashes for content, configuration, publication
gate, evidence, generator source, SDK/build inputs and output files. The artifact
also contains `sbom.spdx.json`, the exact framework-only SPDX 2.3 dependency
inventory, and `provenance.intoto.json`, unsigned local in-toto provenance bound
to source material and artifact subjects. Both are regenerated and semantically
verified. They are **not** a full installed-distribution SBOM, signed
attestation, release certification or tamper-proof trust root. A trusted
reviewer must retain the exact manifest/hash externally to detect coordinated
replacement. The manifest does not hash itself. Build output contains no
absolute workstation paths, build timestamps beyond the requested date, task
records or copied repository documents.

## Security contact, support and deferred gates

The artifact emits a clearly marked `/.well-known/security.txt` private review
fixture using the repository's existing GitHub Security Advisory route. It is
not an approved monitored site contact, production canonical URL or RFC 9116
publication declaration. The file, security chapter and `UNPUBLISHED.txt` block
interpretation as a production security-response promise. A future host must
separately approve contact, canonical domain, expiry, incident handoff and
publication.

Existing decision coverage was checked across open **and closed** issues:

- Closed [#93](https://github.com/Jamula/Andreja/issues/93) did not approve
  publication, hosting/budget, claims, accessibility, release, security contact,
  or other site acceptance. Open
  [#158](https://github.com/Jamula/Andreja/issues/158) still owns that gate.
- [#3](https://github.com/Jamula/Andreja/issues/3) and
  [#6](https://github.com/Jamula/Andreja/issues/6): charter/public wording and
  licensing, name/domain/trademark authority.
- Closed [#94](https://github.com/Jamula/Andreja/issues/94): research/matrix
  evidence, not publication or ADR ratification.
- [#155](https://github.com/Jamula/Andreja/issues/155),
  [#156](https://github.com/Jamula/Andreja/issues/156),
  [#157](https://github.com/Jamula/Andreja/issues/157) and open
  [#158](https://github.com/Jamula/Andreja/issues/158): separately governed
  feedback packages/readiness. Closed status alone is not activation authority.

No duplicate decision issue is needed for this local slice. Default:
unpublished, no intake, no managed signup, no monitored-contact or conformance
claim. Public activation remains blocked until the accountable authorities
record the relevant decisions and exact-version evidence.

## Validation

```powershell
dotnet build tests\Andreja.PublicSiteTests\Andreja.PublicSiteTests.csproj --configuration Release
dotnet test --project tests\Andreja.PublicSiteTests\Andreja.PublicSiteTests.csproj --configuration Release --no-build
dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- build src\Andreja.PublicSite\Content src\Andreja.PublicSite\Content\local.config.json artifacts\public-site
dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- verify artifacts\public-site
dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- check-publication-gate artifacts\public-site
dotnet run --project src\Andreja.Docs\Andreja.Docs.csproj -- check-consistency
node --test scripts\public-website\local-preview.test.mjs
node scripts\public-website\validate-local-site.mjs artifacts\public-site
```

The isolated MSTest/MTP project references only the generator. Its mutations use
copies of the real content/config and generated artifacts under ignored
`artifacts`, never operating on secret files. The generator test fixture uses
synthetic dates in its copied content; current source freshness is checked by
building and verifying the actual artifact. Tests cover reproducibility,
content/search/version/link/header/inventory integrity, staleness, unsafe config,
public modes, source evidence, encoding, boundary violations and rehashed
artifact, publication-gate, security, SBOM and provenance mutations. The
browser validator uses the existing local Edge/CDP
approach with no npm packages: all chapters at 320/768/1280 px, keyboard skip,
search input, result navigation/Enter, Escape, live/no-result states, empty
cookies/storage, no cross-origin requests, and actual HTTP headers. It cleans
up its own browser/profile/server. These are local automated checks, **not**
manual screen-reader review, cross-browser coverage or WCAG 2.2 AA conformance.
The Node built-in adapter tests build their own real artifact under ignored
`artifacts` and clean it up. A copied test fixture receives synthetic dates around
the current UTC date; this does not renew or approve the source content. Startup
verification still rejects an expired artifact even with an injected request clock.
Raw HTTP requests cover malformed targets and server
liveness, wrong Host, POST, traversal/unlisted paths, hash mismatch, missing
files, expiry at the earliest page date, a non-directory artifact root and an
unexpected directory-read error. The exact unpublished `/.well-known/security.txt`
path is served with the same strict headers; other unlisted nested paths fail.
The latter checks an empty 500 response and the exact safe diagnostic. Expiry
tests inject a clock and verify serving stops at the earliest page expiry boundary.
Run the adapter and browser validators sequentially: both use the reviewed port.
Hosted CI runs the adapter tests in a dedicated job after building the generator
with the pinned .NET SDK; it installs no Node packages and does not publish or
deploy the generated site.

### Local execution evidence — 2026-10-15

Windows ARM64, pinned .NET SDK, local Edge only; no AppHost/database/cloud
service was started. Commands run from the repository root:

| Exact command | Result |
|---|---|
| `dotnet build tests\Andreja.PublicSiteTests\Andreja.PublicSiteTests.csproj --configuration Release --no-restore --nologo` | Passed; zero warnings/errors |
| `dotnet test --project tests\Andreja.PublicSiteTests\Andreja.PublicSiteTests.csproj --configuration Release --no-build` | Passed; 28/28, including real-source and emitted-artifact mutations |
| `dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- build src\Andreja.PublicSite\Content src\Andreja.PublicSite\Content\local.config.json artifacts\public-site-adapter-verified 2026-10-15` | Passed; 12 chapters emitted; integrity verification passed |
| `dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- verify artifacts\public-site-adapter-verified` | Passed; local-only boundary retained |
| `node --test scripts\public-website\local-preview.test.mjs` | Passed; 8 focused adapter cases (9/9 tests including parent), including malformed-target liveness, expiry boundary and safe unexpected-read failure |
| `node scripts\public-website\validate-local-site.mjs artifacts\public-site-adapter-verified` | Passed; all 12 pages at 320/768/1280 px, keyboard skip/search/Tab/Enter/Escape, live/no-results, header and network/storage checks |
| `dotnet format src\Andreja.PublicSite\Andreja.PublicSite.csproj --verify-no-changes --no-restore` | Passed |
| `dotnet format tests\Andreja.PublicSiteTests\Andreja.PublicSiteTests.csproj --verify-no-changes --no-restore` | Passed |
| Pre-migration documentation consistency check (now `dotnet run --project src\Andreja.Docs\Andreja.Docs.csproj -- check-consistency`) | Passed |
| `node --check scripts\public-website\local-preview.mjs` | Passed |
| `node --check scripts\public-website\local-preview.test.mjs` | Passed |
| `node --check scripts\public-website\validate-local-site.mjs` | Passed |
| `git diff --check` | Passed |

The first focused run caught an assertion mismatch in the invalid-slug mutation;
validation was made more specific to name the invalid page before the generic
missing-index check. The rerun passed. Two builds in the reproducibility test
are byte-identical across every emitted file. This is not external release
provenance, whole-product testing or launch approval. Manual assistive-technology
and WCAG 2.2 AA review, non-Edge coverage, approved deployment/security-contact
evidence and the broader #93 gates were not performed.

### PR feedback corrections — 2026-10-18

The preview subprocess arguments now use platform-native path joins. The browser
validator uses an explicit loopback-only origin and checked-in slug inventory;
it verifies file-backed page titles locally rather than sending them through the
browser debugging socket. Update the explicit origin/slug list with any reviewed
local config or chapter inventory change. Chapter expiry is rechecked per HTTP
request; from the earliest expiry date onward the running adapter returns an
empty `410 Gone`.

| Exact command | Result |
|---|---|
| `node --check scripts\public-website\local-preview.mjs` | Passed |
| `node --check scripts\public-website\local-preview.test.mjs` | Passed |
| `node --check scripts\public-website\validate-local-site.mjs` | Passed |
| `node --test scripts\public-website\local-preview.test.mjs` | Passed; 9/9, including UTC expiry boundary |
| `dotnet build tests\Andreja.PublicSiteTests\Andreja.PublicSiteTests.csproj --configuration Release --no-restore --nologo` | Passed; zero warnings/errors |
| `dotnet test --project tests\Andreja.PublicSiteTests\Andreja.PublicSiteTests.csproj --configuration Release --no-build` | Passed; 28/28 |
| `dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- build src\Andreja.PublicSite\Content src\Andreja.PublicSite\Content\local.config.json artifacts\public-site-review-verified 2026-10-18` | Passed |
| `dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- verify artifacts\public-site-review-verified` | Passed |
| `node scripts\public-website\validate-local-site.mjs artifacts\public-site-review-verified` | Passed; 12 pages, responsive/keyboard checks and local-only network boundary |
| `dotnet format src\Andreja.PublicSite\Andreja.PublicSite.csproj --verify-no-changes --no-restore` | Passed |
| Pre-migration documentation consistency check (now `dotnet run --project src\Andreja.Docs\Andreja.Docs.csproj -- check-consistency`) | Passed |
| `git diff --check` | Passed |

Hosted CodeQL/DevSkim review for these corrections has not yet run. Manual
screen-reader/WCAG conformance remains unverified.

### Local execution evidence — 2026-11-08

Windows, .NET SDK 10.0.402 and local Edge; no AppHost, database, cloud service,
or public endpoint was started. Commands run from the repository root:

| Exact command | Result |
|---|---|
| `dotnet build src\Andreja.PublicSite\Andreja.PublicSite.csproj --configuration Release` | Passed; zero warnings/errors |
| `dotnet test --project tests\Andreja.PublicSiteTests\Andreja.PublicSiteTests.csproj --configuration Release` | Passed; 28/28 |
| `node --test scripts\public-website\local-preview.test.mjs` | Passed; 9/9, including malformed-target liveness and UTC expiry boundary |
| `dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- build src\Andreja.PublicSite\Content src\Andreja.PublicSite\Content\local.config.json artifacts\issue-93-validation-site 2026-11-08` | Passed; 12 pages emitted, integrity verification passed |
| `dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- verify artifacts\issue-93-validation-site` | Passed; local-only boundary retained |
| `node scripts\public-website\validate-local-site.mjs artifacts\issue-93-validation-site` | Passed; 12 pages at 320/768/1280 px, keyboard/search checks, strict headers, no app routes, network requests, cookies or persistence |

This does not establish screen-reader review, WCAG 2.2 AA conformance,
cross-browser coverage, external SBOM/provenance, production preview or
deployment evidence. The checked-in content passed automated freshness and
metadata validation, but its expiry remains **2026-11-14**; the expiry was not
extended.

### Live gate state — 2026-11-08

Live GitHub states were rechecked for this work: #3 is closed; #6 is open;
#155, #156 and #157 are closed; #158 is open. The closure comments for #155–#157
record administrative/specification-only dispositions while required
counsel/review/runtime/vendor/cost evidence remains unresolved. Their closed
states are not operational approvals or activation authority. The latest #158
comment is stale about the predecessor issue states, but still records no
Evidence Authorization, hosting/spend, public collection or launch authority.
Keep #158 and #6 as separate unresolved gates; none of these states approves
public wording, a production generator/provider, domain, preview, publication,
deployment, security contact or launch.

### CI registration correction — 2026-10-15

The service-free `Andreja.PublicSiteTests` project is explicitly executed in
both `.NET Validation` configurations, emits its own TRX, and is checked by the
same current-inventory discovery/execution/skip parity gate as the other
service-free suites. The project references the already centrally pinned
`Microsoft.Testing.Extensions.TrxReport` so the isolated test assembly can emit
the expected TRX; no package version or global runner setting changed.
The report requires explicit outcomes for each build-test operation and lists
the project, command, and runtime result in the JSON evidence and step summary.
The regression script verifies missing and invalid outcomes, failed outcomes, an
unclassified project, and missing public-site TRX. PostgreSQL remains compiled
and discovered separately, with runtime unavailable unless a disposable
database is provided. The immutable historical baseline was not changed.

Local commands run from the repository root with SDK `10.0.301` on Windows
ARM64:

| Exact command | Result |
|---|---|
| `dotnet restore Andreja.slnx --nologo` | Passed |
| `dotnet restore tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj --nologo` | Passed |
| `dotnet build Andreja.slnx --configuration Debug --no-restore --nologo` | Passed; zero warnings/errors |
| `dotnet build tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj --configuration Debug --no-restore --nologo` | Passed; zero warnings/errors |
| `dotnet build Andreja.slnx --configuration Release --no-restore --nologo` | Passed; zero warnings/errors |
| `dotnet build tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj --configuration Release --no-restore --nologo` | Passed; zero warnings/errors |
| `dotnet test --test-modules tests\Andreja.PublicSiteTests\bin\Debug\net10.0\Andreja.PublicSiteTests.dll --no-build --report-trx --report-trx-filename Andreja.PublicSiteTests-Debug.trx --results-directory artifacts\Debug\test-results\Andreja.PublicSiteTests` | Passed; 28/28, 0 skipped |
| `dotnet test --test-modules tests\Andreja.PublicSiteTests\bin\Release\net10.0\Andreja.PublicSiteTests.dll --no-build --report-trx --report-trx-filename Andreja.PublicSiteTests-Release.trx --results-directory artifacts\Release\test-results\Andreja.PublicSiteTests` | Passed; 28/28, 0 skipped |
| `dotnet test --project tests\Andreja.PublicSiteTests\Andreja.PublicSiteTests.csproj --configuration Debug --no-build --list-tests` | Passed; discovery count 28 |
| `dotnet test --project tests\Andreja.PublicSiteTests\Andreja.PublicSiteTests.csproj --configuration Release --no-build --list-tests` | Passed; discovery count 28 |
| `dotnet format tests\Andreja.PublicSiteTests\Andreja.PublicSiteTests.csproj --verify-no-changes --no-restore` | Passed |
| `./.github/scripts/test-dotnet-test-parity.ps1 -Configuration Debug -ResultsRoot artifacts/Debug/test-results -InventoryPath docs/research/test-suite-current-inventory-112.json -OutputPath artifacts/Debug/test-inventory-parity.json` | Passed; all current project discovery/TRX counts matched |
| `./.github/scripts/test-dotnet-test-parity.ps1 -Configuration Release -ResultsRoot artifacts/Release/test-results -InventoryPath docs/research/test-suite-current-inventory-112.json -OutputPath artifacts/Release/test-inventory-parity.json` | Passed; all current project discovery/TRX counts matched |
| `./.github/scripts/test-dotnet-validation-report.ps1 -Configuration Debug` | Passed; valid inclusion, missing/invalid outcome, failed outcome, unclassified project, and missing-TRX cases |
| `./.github/scripts/test-dotnet-validation-report.ps1 -Configuration Release` | Passed; valid inclusion, missing/invalid outcome, failed outcome, unclassified project, and missing-TRX cases |
| Pre-migration documentation consistency check (now `dotnet run --project src\Andreja.Docs\Andreja.Docs.csproj -- check-consistency`) | Passed |
| `git diff --check` | Passed |

The local evidence validates the CI wiring and report/parity contracts, but it
does not establish that the hosted workflow has passed. The cited hosted run
`38789823031` predates this correction and failed on the previously
unclassified project inventory.

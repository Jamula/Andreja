# Local development

## Prerequisites

- .NET SDK 11.0.100, pinned by `global.json`; .NET 11 is STS through 2028-11-14

## GitHub Codespaces

The checked-in `.devcontainer/devcontainer.json` configures Codespaces with
Node.js 26.12.1 and the pinned .NET SDK 11.0.100, and container creation
installs the latest `npm`.
Rebuild the container after changing these versions. Codespaces use Linux, so
Windows Package Manager (`winget`) is not available there.

The foundation does not require cloud accounts, provider credentials, containers,
or external services.

## Solution layout

- `src\Andreja.AppHost`: the composition root, authenticated typed HTTP API, and
  responsive Blazor Open Loops host.
- `src\Andreja.Api.Contracts`: the versioned HTTP contract boundary.
- `src\Andreja.Platform.Contracts`: framework-neutral shared boundary contracts.
- `src\Modules\Andreja.Modules`: capability seams for Identity, Open Loops,
  Assistant, Skills, Channels, Portability, and in-memory semantic conformance.
- `src\Adapters\Andreja.Adapters`: outer seams for PostgreSQL, ASP.NET Core
  Identity, OpenAI-compatible assistants, and OpenTelemetry.
- `src\Andreja.Portability.Cli`: the local operator-only CLI for AES-256-GCM
  encrypted application export and dry-run/approved import. See the
  [application portability contract](operations/portability.md).
- `src\Andreja.PublicSite`: the deterministic static field-guide generator and
  verifier (`local-unpublished` loopback-only mode; public publication remains
  gated on [issue #158](https://github.com/Jamula/Andreja/issues/158); closure of
  [issue #93](https://github.com/Jamula/Andreja/issues/93) did not approve
  publication). See the
  [local build guide](public-website/local-build.md).
- `src\Andreja.Docs`: the deterministic `.NET 11` documentation consistency,
  feedback-readiness, and architecture-diagram CLI.
- `tests\Andreja.ArchitectureTests`, `tests\Andreja.UnitTests`,
  `tests\Andreja.PublicSiteTests`, and `tests\Andreja.DocsTests`: dependency
  direction, domain/application, typed API, authorization-negative, antiforgery,
  provider-failure, cancellation, telemetry, static public-site conformance,
  and documentation/diagram parity suites in `Andreja.slnx`.
- `tests\Andreja.PostgreSqlIntegrationTests`: separately compiled live
  PostgreSQL identity, task, confirmation, and portability integration suite
  kept outside `Andreja.slnx` and gated on a disposable `andreja_test_*`
  database.
- `compose.yaml`, `Dockerfile`, `deploy`, and `scripts\operations`: the local-only
  self-host, observability, backup, and recovery contract. See the
  [operations runbook](operations/self-hosting.md).
- `docs\operations\application-export-v1.schema.json`: the versioned,
  inspectable [application portability contract](operations/portability.md).

Modules and adapters begin as one assembly each. They should split only when a
real forbidden reference or adapter isolation requirement needs a compiler
boundary, as required by ADR 0001.

SDK analyzers, nullable reference types, warnings-as-errors, package versions,
and deterministic compilation are configured centrally.

### Playwright UI tests

The Playwright suite starts its own Debug/Development app on loopback with an
in-memory store and the development-only sign-in helper. It exercises keyboard
navigation, responsive layouts, and proposal confirmation at phone, tablet,
and desktop widths. It does not replace the real passkey, recovery, or human
assistive-technology evidence.

```powershell
npm ci
npx playwright install chromium
npm run test:ui
```

Port 5187 must be free. The runner refuses to reuse an existing server. To use
an installed Chromium-compatible browser instead of downloading one, set
`PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH` to its executable before the last command.
Only synthetic test data is used; local keys are written under ignored
`artifacts/playwright-keys`.

The optional Aspire standalone dashboard receives the existing content-suppressed
OTLP signals only with the dashboard Compose override; it is not an Aspire
distributed AppHost. See the [self-host operations runbook](operations/self-hosting.md).

The pinned .NET 11 SDK selects Microsoft Testing Platform mode through
`global.json`. All five .NET test projects (`Andreja.UnitTests`,
`Andreja.ArchitectureTests`, `Andreja.PublicSiteTests`, and `Andreja.DocsTests`
in `Andreja.slnx`, plus separately compiled
`Andreja.PostgreSqlIntegrationTests`) use `MSTest.Sdk` `4.5.3` and
`Microsoft.Testing.Extensions.TrxReport` `2.5.3`. The SDK uses the `None`
extension profile with only the MIT-licensed TRX report extension enabled, so
retained CI reports do not pull unused coverage or CI-report extensions. MSTest
analyzers use the `Default` rule set; repository warnings remain errors. Local
and hosted test commands keep both the .NET CLI and MTP telemetry opt-outs
enabled.

Hosted CI builds each configuration first, then invokes the compiled unit,
architecture, public-site, and documentation test assemblies with
`dotnet test --test-modules`. This uses MTP directly without repeating MSBuild
evaluation; local aggregate runs can still use `--solution` or `--project`.

When changing the test suite, update
`docs\research\test-suite-current-inventory-112.json` with the expected MTP
discovery and TRX counters. Keep
`docs\research\test-suite-baseline-112.json` immutable as historical
pre-migration evidence.

## Validate

Run these commands from the repository root:

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
dotnet restore Andreja.slnx
dotnet restore tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj
dotnet build Andreja.slnx --configuration Debug --no-restore
dotnet build tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj --configuration Debug --no-restore
dotnet test --test-modules tests\Andreja.UnitTests\bin\Debug\net11.0\Andreja.UnitTests.dll --no-build
dotnet test --test-modules tests\Andreja.ArchitectureTests\bin\Debug\net11.0\Andreja.ArchitectureTests.dll --no-build
dotnet test --test-modules tests\Andreja.PublicSiteTests\bin\Debug\net11.0\Andreja.PublicSiteTests.dll --no-build
dotnet test --test-modules tests\Andreja.DocsTests\bin\Debug\net11.0\Andreja.DocsTests.dll --no-build
dotnet build Andreja.slnx --configuration Release --no-restore
dotnet build tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj --configuration Release --no-restore
dotnet test --test-modules tests\Andreja.UnitTests\bin\Release\net11.0\Andreja.UnitTests.dll --no-build
dotnet test --test-modules tests\Andreja.ArchitectureTests\bin\Release\net11.0\Andreja.ArchitectureTests.dll --no-build
dotnet test --test-modules tests\Andreja.PublicSiteTests\bin\Release\net11.0\Andreja.PublicSiteTests.dll --no-build
dotnet test --test-modules tests\Andreja.DocsTests\bin\Release\net11.0\Andreja.DocsTests.dll --no-build
dotnet format Andreja.slnx --verify-no-changes --no-restore
dotnet format tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj --verify-no-changes --no-restore
dotnet run --project src\Andreja.Docs\Andreja.Docs.csproj --configuration Release --no-build -- check-consistency
dotnet run --project src\Andreja.Docs\Andreja.Docs.csproj --configuration Release --no-build -- check-feedback-readiness
dotnet run --project src\Andreja.Docs\Andreja.Docs.csproj --configuration Release --no-build -- architecture-diagram --check
pwsh -NoProfile -File .github\scripts\invoke-nuget-vulnerability-scan.ps1
pwsh -NoProfile -File scripts\operations\validate-contract.ps1
pwsh -NoProfile -File scripts\supply-chain\Test-SupplyChainPolicy.ps1
pwsh -NoProfile -File scripts\supply-chain\Invoke-NegativeTests.ps1
bash -n scripts/operations/*.sh
node .github\scripts\squad-readiness.js
node --test .github\scripts\squad-readiness.test.js
node --test .github\scripts\weekly-retrospective.test.js
```

The [Squad readiness runbook](operations/squad-readiness.md) documents the
functional roster, read-only heartbeat, and fresh-checkout fallback boundary.
The [weekly retrospective runbook](operations/weekly-retrospective.md)
documents the GitHub Issues admission and exactly-once logging contract.

PowerShell parser/PSScriptAnalyzer validation includes the explicit
`scripts\operations\migrate-database.ps1` wrapper. Normal web startup is
schema-read-only; see the [self-host operations runbook](operations/self-hosting.md)
for the backup/review-gated migration command.

The architecture test project enforces inward dependency direction. The unit test
project verifies composition-root registration and startup-options validation.

### Reproducing Code Quality findings

GitHub Code Quality findings are separate from code-scanning security alerts. If
the findings API is unavailable, reproduce the Code Quality workflow locally using
the CodeQL CLI version recorded in its analysis log and the bundled
`csharp-code-quality.qls` and `javascript-code-quality.qls` suites. Use a clean
checkout containing no runtime or credential files, then create databases and
analyze each language, for example:

```powershell
codeql database create .andreja/quality-db --db-cluster `
  --language=csharp,javascript --build-mode=none --source-root=.
codeql database analyze .andreja/quality-db/csharp `
  codeql/csharp-queries:codeql-suites/csharp-code-quality.qls `
  --format=sarif-latest --output=.andreja/csharp-quality.sarif
```

Repeat analysis for JavaScript with its matching suite. Keep databases,
SARIF, and tool downloads outside Git, and recreate databases after source changes.
Do not suppress rules or treat a clean security scan as a clean Code Quality scan.

### OpenAI-compatible transport conformance

`OpenAiCompatibleConformanceTests` hosts an OpenAI-shaped `/v1/chat/completions`
endpoint entirely in-process. It exercises local and HTTPS URI handling without DNS,
external traffic, provider accounts, funded proxies, paid tokens, connector
credentials, or Copilot entitlement. The deterministic provider remains the normal
offline test and CI default.

```powershell
dotnet test --project tests\Andreja.UnitTests\Andreja.UnitTests.csproj `
  --filter "FullyQualifiedName~OpenAiCompatibleConformanceTests|FullyQualifiedName~AssistantProviderTests"
```

The fixture verifies the exact typed Open Loops proposal boundary and never confirms
or writes the proposed task. It also covers timeout versus caller cancellation,
bounded retries, nonretryable rejection, oversized and malformed bodies, unknown or
invalid tool calls, redirect/allowlist confusion, secret redaction, provider-reported
usage, read-only file rotation/revocation, zero-budget stop, and deterministic
fallback. No live-provider smoke is authorized by these tests.

### Skill and channel contract fixtures

`Andreja.Platform.Contracts` owns provider-neutral `ISkillHost` and `IChannelHost`
boundaries. Their manifests carry schema and semantic versions, lifecycle,
publisher, permission/purpose/data-class/disclosure, execution, retention,
help/support, compatibility, and integrity metadata. Optional or future fields are
never omitted ambiguously: they carry an explicit `NotApplicable` state and reason.

Both in-memory hosts use the same `ExecutionAuthorizationEvaluator`. Every call keeps
`TenantId`, authoritative `AppUserId`, and `PrincipalId` distinct and must intersect
the user policy, active bilateral consent, active purpose-bound grant, declared
capability, operation, data class, time/revocation state, and disclosure ceiling.
Allow and deny audits contain identifiers and policy facts only, never invocation
arguments or returned content.

The channel implementation is a deterministic local conformance fixture. It has no
provider SDK, OAuth account/scope, credential or token passthrough, network
destination, query/sync/publish mode, webhook/change feed, external execution,
marketplace path, live federation traffic, or persistence migration. Open Loops
continues to return a proposal without writing and now propagates the authoritative
app-user identifier rather than substituting the principal identifier.

### Semantic profile and provenance fixtures

`SemanticAssertionConformanceTests` exercises the version `1.0` contracts and the
pinned `Fixtures\semantic-profile-v1.jsonld` projection. The in-memory ledger proves
append-only source references, explicit lineage/lifecycle, scope and purpose
failures, least exposure, privacy-preserving export/delete behavior, tamper and
concurrency handling. It is not production persistence or automatic inference and
requires no database, graph provider, embedding, model, credential, or network.

### Local PostgreSQL identity evidence

Identity database tests require a disposable local PostgreSQL database and are not
part of the service-free solution test. Follow
[`tests\Andreja.PostgreSqlIntegrationTests\README.md`](../tests/Andreja.PostgreSqlIntegrationTests/README.md).
When PostgreSQL is unavailable, record this evidence as blocked; do not mark it
skipped or successful.

### Hosted .NET validation

`.github\workflows\dotnet-validation.yml` runs on pull requests, pushes to
`main`, and merge-queue groups. It uses the exact SDK in `global.json` on the
explicit `ubuntu-24.04` runner, immutable action SHAs, read-only repository
permissions, non-persisted checkout credentials, concurrency cancellation, and
14-day evidence retention. Fork pull requests receive no secrets or
write-capable token.

Debug and Release each restore, build, and test the service-free solution, then
compile `Andreja.PostgreSqlIntegrationTests` separately. The hosted workflow
does not provision PostgreSQL or receive a database credential, so the database
runtime evidence remains **unavailable**, never passed or skipped. Every job
summary and machine-readable artifact enumerates:

- **Included runtime projects:** `Andreja.ArchitectureTests`,
  `Andreja.PublicSiteTests`, and `Andreja.UnitTests`.
- **Excluded from solution runtime but compiled:**
  `Andreja.PostgreSqlIntegrationTests`.
- **Unavailable runtime projects:** `Andreja.PostgreSqlIntegrationTests`, with
  the missing disposable PostgreSQL dependency recorded.

The repository was observed public on 2026-09-07 and has secret scanning and
repository push protection enabled. Public-visibility and licensing governance
remain tracked in [issue #6](https://github.com/Jamula/Andreja/issues/6)
(`docs/plan.md:1074-1077`). The former disabled repository-owned CodeQL
workflow has been removed and is not claimed as C# SAST evidence. Instead, the
committed hosted C# SAST gate runs pinned Microsoft DevSkim CLI `1.0.90`
locally on the runner, uploads no source, and fails closed on remaining C#
findings. Two noisy lexical rules are excluded explicitly: `DS137138` flags the
intentional loopback HTTP URLs used by local development and transport-boundary
tests, while `DS162092` flags the words `Debug` and `Development` in safeguards
that prevent development behavior from shipping in Release. Their exclusion is
recorded in every SAST artifact. Re-evaluate both exclusions and CodeQL if the
code or entitlement changes.

GitHub may also attach a platform-managed dynamic `Analyze (csharp)` CodeQL
check to public pull requests. That platform check is supplementary only:
because the repository-owned CodeQL workflow was removed, dynamic pull-request
analysis does not establish committed push-to-`main` or `merge_group` coverage.
As observed on 2026-09-07 while the repository was public, the code-scanning
default-setup and alerts API endpoints returned `200` and listed `csharp`, so
the earlier `403` entitlement denial no longer applied at that time; re-verify
live before relying on platform CodeQL, since repository visibility and licensing
governance remain open in [issue #6](https://github.com/Jamula/Andreja/issues/6).
No repository-owned CodeQL workflow or additional CodeQL language coverage is
claimed.

Default-branch required-check enforcement and the entitlement-aware merge
procedure are defined by
[ADR 0011](adr/0011-default-branch-required-gates.md) and the
[default-branch runbook](operations/default-branch-protection.md). OCI SBOM,
image scanning, and provenance are implemented by the entitlement-neutral
[`OCI Supply Chain`](../.github/workflows/oci-supply-chain.yml) gate. It builds
twice from a clean commit, generates SPDX and CycloneDX inventories, applies the
High/Critical dependency/image/container/IaC policy, and generates provenance.
The host first restores with the pinned SDK, then the BuildKit stage receives only
the exact resolved package directories as a read-only named context, copies them
into a transient writable cache, runs with network disabled, and removes the cache
before committing the build layer. Container
restore disables NuGet's online audit because that isolated stage may have no
trusted network path; the separate direct/transitive NuGet audit and pinned Grype
scans remain mandatory and fail closed. Only the source-unavailable `NU1801`
warning is demoted there; an absent resolved package remains a blocking restore
error. The SDK records publish wall-clock times in static-asset endpoint
`Last-Modified` headers, so the Dockerfile normalizes only those metadata values to
the reviewed commit epoch after deterministic precompression. Asset bytes,
fingerprints, ETags, and cache policy remain unchanged.

The audited `final` stage is the only application-image target and is the
Dockerfile default. A plain `docker build .` intentionally fails because it cannot
silently use a network restore. For an untrusted local developer image, explicitly
provide the already-restored package cache; this exercises the same final target
but does not create signed evidence and must not be used as `ANDREJA_IMAGE`:

```powershell
dotnet restore src\Andreja.AppHost\Andreja.AppHost.csproj
$revision = git rev-parse HEAD
$epoch = git show -s --format=%ct HEAD
docker buildx build --load --network none `
  --build-context "nuget-cache=$HOME\.nuget\packages" `
  --build-arg "SOURCE_REVISION=$revision" `
  --build-arg "SOURCE_DATE_EPOCH=$epoch" `
  --tag andreja:developer .
```

Trusted/operator use must go through `New-OciEvidence.ps1`, which supplies a
minimal exact package context, selects that same `final` target, builds twice,
scans, and signs.
The hosted job is read-only, receives no secrets, uploads nothing, and deliberately
does not sign. Trusted evidence uses the local operator-held key workflow in the
[self-host runbook](operations/self-hosting.md); unsigned hosted output cannot
authorize startup, update, release, or publication.

## Run the host

```powershell
dotnet dev-certs https --trust
dotnet run --project src\Andreja.AppHost\Andreja.AppHost.csproj --launch-profile https
```

The committed `https` launch profile listens deterministically on
`https://localhost:5001` (and redirects the `http://localhost:5000` listener), which
matches `Andreja:OpenLoops:PublicOrigin`. Trust the standard ASP.NET Core development
certificate before starting. Do not change only one side of this origin contract.
For development self-calls only, the typed client accepts the development
certificate exclusively when the target URI is loopback. Production retains normal
certificate validation and never receives this relaxation.

Development enables the Open Loops UI with an in-memory task store and an explicit
**Sign in to the development workspace** action. That action uses a fixed local
development identity, is compiled only in Debug builds, and is mapped only when
`IWebHostEnvironment.IsDevelopment()` is true. A Release build cannot expose it even
if its environment is misconfigured as Development. It is not passkey evidence and
must never be enabled as a production workaround.

Production refuses to enable Open Loops without PostgreSQL. The self-host bundle
enables PostgreSQL, persisted Data Protection keys, and ASP.NET Core Identity
passkey bootstrap/sign-in/recovery. Apply the explicit identity migration, configure
the exact HTTPS RP origin, and follow
[local identity help](help/local-identity.md). Real browser/authenticator,
PostgreSQL runtime, backup/restore, and hosted checks remain required evidence; the
implementation alone does not establish Phase 1A exit.

The API routes are under `/api/v1/open-loops`; Blazor components use only
`IOpenLoopsApiClient` and versioned DTOs. See the
[Open Loops help](help/open-loops.md) and [testing matrix](testing-matrix.md).
Cookie challenges under `/api/**` return safe JSON `401`/`403` responses and never
redirect to an HTML login page. Browser UI challenges redirect only to the existing
`/Account/Login` route with a locally validated `ReturnUrl`.

Interactive Server components do not forward request cookies or use
`IHttpContextAccessor`; there is no stable request `HttpContext` after a Blazor
circuit starts. `OpenLoopsApiClient` is resolved inside the circuit scope and reads
that scope's `AuthenticationStateProvider` directly at each call. It issues a Data
Protection-protected, one-minute, single-use token for the exact
`andreja.internal.open-loops.v1` audience and attaches it to that request. The
`IHttpClientFactory` pipeline is pooled and deliberately stateless: no delegating
handler captures a principal, circuit service, request cookie, or `HttpContext`.

The protected token binds tenant, app user, principal, subject, issue/expiry times,
and nonce. Invalid, expired, replayed, wrong-audience, missing, or conflicting
identity context fails closed. External API callers continue to use the approved
Identity cookie/passkey scheme; unsigned tenant/principal headers are never
accepted.

The task page disables prerendering so initialization runs once inside the
authenticated circuit. API, transport, cancellation, and delegation initialization
failures become a visible safe error state rather than escaping as an unhandled
render exception.

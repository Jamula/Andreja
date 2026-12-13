# Phase 1A evidence run 44

- **Status:** Blocking evidence run; Phase 1A exit is **not** claimed
- **Issues:** [#44](https://github.com/Jamula/Andreja/issues/44),
  [#62](https://github.com/Jamula/Andreja/issues/62), and blocking defect
  [#87](https://github.com/Jamula/Andreja/issues/87)
- **Execution window:** original run 2026-08-24 15:41–17:14 PDT; cumulative rerun 2026-09-07 11:54–11:55 PDT
- **Evidence coordinator:** Quality lead
- **Operations owner:** Operations lead
- **Security/privacy challenge:** Security lead and Privacy lead
- **Final exit and residual-risk authority:** Cyrus

The evidence uses synthetic test inputs; no paid external calls were made.
Execution occurred locally and in hosted GitHub Actions, as identified below.
No cloud resource, account, subscription, public deployment, paid model, user
data, reusable credential, cookie, recovery code, private key, database dump, or
private OCI layer is committed or attached. Ignored runtime artifacts were
destroyed after recording the bounded results below.

## Candidate M02.05 operator package (#313)

On 2026-12-12, a disposable local fixture exercised the operator package from
implementation commit `4f15cefa84a45b721a2ec46bf485b2352f31527f`. The application
image used only for the synthetic fixture was
`local/andreja-m02-evidence@sha256:a723e474234654328e6cd89d6b05816b5c20993bbccfe9a76a563c0dea76799d`.
This is candidate evidence, not merged release evidence, a signed release, or
Phase 1A exit authorization.

| Gate | Exact command or check | Candidate result and boundary |
| --- | --- | --- |
| Combined encrypted recovery and restored browser identity | `node scripts\evidence\browser-e2e.mjs --config .andreja\evidence\andreja-evidence-m02-313\fixture.json` | **PASS (synthetic disposable):** the runner captured a PostgreSQL custom dump and one Data Protection key, authenticated an encrypted bundle, removed the allowlisted fixture volumes, restored into a clean PostgreSQL instance and key volume, and completed passkey sign-in. Source/restored counts matched: one tenant, user, passkey and task; two task-audit rows; one task receipt; one identity security-audit row. The encrypted bundle SHA-256 was `4e10fff327f61d0b2f1318a0ede2f9a6574ba19f7bf3c49764318d2383f6e06f`. It proved the candidate operator path, not production backup custody. |
| Provider-failure UX and task safety | The browser runner above, followed by focused unit test `dotnet test --project tests\Andreja.UnitTests\Andreja.UnitTests.csproj --filter 'FullyQualifiedName~DeterministicEvidenceProviderFailureHasNoTaskEffect'` | **PASS:** the deterministic provider failure rendered an actionable `role="alert"` message, no proposal or task appeared, and the normal lifecycle then passed proposal, confirmation, list, completion, export, and delete. The focused MTP test passed 1/1. |
| Browser continuity and responsive/keyboard basics | The browser runner above | **PASS WITH BOUNDARY:** restart/reconnect was observed, the existing virtual WebAuthn credential signed in after restore, six Tab events traversed controls, all sampled layouts had a labelled main region and no unnamed controls or horizontal overflow. The mobile emulation request for 320 CSS pixels reported an inner width of 358; 768 and 1280 matched. This is automated evidence only, not a human assistive-technology study. |
| Recovery, transition, accessibility, and bounds contracts | `pwsh -NoProfile -File scripts\operations\Test-EncryptedRecoveryBundle.ps1`;<br>`pwsh -NoProfile -File scripts\operations\Test-SignedRevisionPairPlan.ps1`;<br>`pwsh -NoProfile -File scripts\operations\Test-SignedRevisionTransitionReceipt.ps1`;<br>`pwsh -NoProfile -File scripts\evidence\Test-AccessibilityWalkthroughEvidence.ps1`;<br>`pwsh -NoProfile -File scripts\evidence\Test-M02OperatingBounds.ps1` | **PASS:** encryption permissions/integrity/legacy compatibility, pair-plan non-mutation/distinct revision rules, transition receipt continuity, human-walkthrough normalization including blocked results, and exact unapproved M02 bounds passed. These are tooling contracts; no human accessibility review, signed tag pair, or transition run is represented as complete. |
| Candidate unit inventory and docs | Debug/Release `--list-tests`; `dotnet run --project src\Andreja.Docs -- check-consistency` | **PASS (historical 2026-12-12 candidate revision):** Debug discovered 345 tests and Release discovered 334; all documentation consistency checks passed. These counts record that candidate revision and do not claim to match the later-maintained current inventory. |

### Review-follow-up inventory validation

On 2026-12-13, review follow-up added five unit-test rows. The following
separate validation was rerun at commit
`af19433e7bbd46c50cb48068e7b2cebcb355d3ab` with the installed .NET SDK
`11.0.101`; the repository's pinned SDK `11.0.100` was unavailable.

| Gate | Exact command or check | Later result and boundary |
| --- | --- | --- |
| Current unit inventory and docs | `dotnet test --project tests\Andreja.UnitTests\Andreja.UnitTests.csproj --configuration Debug --list-tests`;<br>`dotnet test --project tests\Andreja.UnitTests\Andreja.UnitTests.csproj --configuration Release --list-tests`;<br>`dotnet run --project src\Andreja.Docs\Andreja.Docs.csproj -- check-consistency` | **PASS (discovery and docs only):** Debug discovered 350 tests and Release discovered 339, matching the discovery counts in `docs/research/test-suite-current-inventory-112.json`; all documentation consistency checks passed. These later counts did not occur in the original candidate run. This validation neither repeats the candidate operator-package/browser/recovery gates nor changes any human-gate boundary. |

The proposed values in
[`m02-operating-bounds.proposed.json`](m02-operating-bounds.proposed.json) are
exact but unapproved: 99% task/sign-in SLOs, 2-second p95 confirmation, 95%
typed-tool success, zero content-policy violations, 24-hour RPO, 4-hour RTO,
30/35/90/180-day retention buckets, two encrypted recovery copies, and zero
external-model units/dollars with a pre-I/O hard stop.

The candidate remains blocked on a qualifying reviewed protected `v*` pair,
independently trusted keyless Sigstore roots/policies, the actual two-revision
Compose upgrade/rollback receipt, a human assistive-technology walkthrough,
approved recovery custody, Cyrus's numeric-policy and residual-risk decisions,
and the separate issue #261 human exit decision. No protected tag was pushed,
no release/artifact was published, no cloud resource was provisioned, no spend
occurred, no external provider was contacted, and no M02 exit or release approval
was made.

## Current identity acceptance evidence (#41)

Quality lead reran the service-free identity/architecture coverage and PostgreSQL
integration-project compile/discovery on 2026-10-15 PDT. These results are bound
to commit `d9d7d89c9d52d6d6fc2a7240d14a522476a2f2c2` and source tree
`dcadd3712a8974ca1df489514468cd6c65753bcb`, the clean branch tip and fetched
`origin/main` at admission. The SDK was .NET `10.0.301` on `arm64`.

| Gate | Exact command or check | Current result and boundary |
| --- | --- | --- |
| Service-free Debug solution tests | `dotnet test --solution Andreja.slnx --configuration Debug` | **PASS:** 276 passed; zero failed or skipped. Includes the solution's unit and architecture test assemblies. |
| Service-free Release solution tests | `dotnet test --solution Andreja.slnx --configuration Release` | **PASS:** 272 passed; zero failed or skipped. Includes the solution's unit and architecture test assemblies. |
| PostgreSQL integration project, Debug | `dotnet build tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj --configuration Debug` | **PASS (compile only):** zero warnings and errors; no database runtime result. |
| PostgreSQL integration project, Release | `dotnet build tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj --configuration Release` | **PASS (compile only):** zero warnings and errors; no database runtime result. |
| PostgreSQL MTP discovery | `dotnet test --project tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj --list-tests` | **PASS (discovery only):** 22 tests discovered, including empty-database/two-tenant constraints, issuer/subject uniqueness, bootstrap/recovery, passkey limits, cross-tenant task denial, and recent-auth replay protection. |
| PostgreSQL runtime availability | `docker info --format '{{.ServerVersion}}'` | **UNAVAILABLE:** Docker server did not respond. This was the single bounded availability check; no service/container was started and no database was contacted. |
| PostgreSQL integration runtime | `dotnet test --project tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj` | **NOT RUN:** no already-proven approved disposable `andreja_test_*` database was supplied. The test README and fixture confirm this suite drops its target database before and after execution; compilation/discovery are not represented as migration or database acceptance evidence. |

This rerun provides current service-free test and PostgreSQL-project compile/
discovery evidence only. Issue #41 remains open. Runtime two-tenant database
constraints, migrations from an empty database, persisted passkey bootstrap and
recovery, and related PostgreSQL-backed identity acceptance remain unproven at
this revision. No managed identity/CIAM/cloud dependency, application external
provider, shared database, provisioning, or spend was used.

## Current cumulative rerun

Quality lead reran every gate available on the issue #44 worktree on 2026-09-07 PDT.
This rerun is bound to commit
`0b8edac57e050cb5d51e0b4597b690cbd76b26c3`, source tree
`87d334312617791ca4430fbc51bbc38fe2f02816`, and .NET SDK `10.0.301`.
The canonical artifact is this section; linked hosted runs are retained by GitHub
under their stated artifact-retention policies. Historical runtime results later
in this file remain evidence for their recorded revisions only and are not
silently generalized to this revision.

| Gate | Owner | Command or artifact | Current result and boundary |
| --- | --- | --- | --- |
| Service-free Debug tests | Quality lead | `dotnet test Andreja.slnx --configuration Debug --logger "console;verbosity=minimal"` | **PASS:** 257 unit and 18 architecture tests; zero failed or skipped. The PostgreSQL project is outside `Andreja.slnx` and is not included. |
| Service-free Release tests | Quality lead | `dotnet test Andreja.slnx --configuration Release --logger "console;verbosity=minimal"` | **PASS WITH RECORDED WARNING:** 253 unit and 18 architecture tests; zero failed or skipped. MSBuild retried a contended `apphost.exe` copy seven times before succeeding, so this is not represented as a warning-free build. The PostgreSQL project is not included. |
| PostgreSQL project compile | Quality lead | `dotnet build tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj --configuration Release` | **PASS (compile only):** zero warnings and errors. This does not execute the live PostgreSQL tests. |
| Formatting, dependency advisories, and documentation contracts | Quality lead | `dotnet format Andreja.slnx --verify-no-changes --no-restore`;<br>`dotnet format tests/Andreja.PostgreSqlIntegrationTests/Andreja.PostgreSqlIntegrationTests.csproj --verify-no-changes --no-restore`;<br>`pwsh -NoProfile -File .github/scripts/invoke-nuget-vulnerability-scan.ps1`;<br>`python3 -m unittest tests/test_check_docs_consistency.py`;<br>`python3 .github/scripts/check_docs_consistency.test.py`;<br>`python3 .github/scripts/check_docs_consistency.py`;<br>`python3 scripts/docs/generate_architecture_diagram.py --check`;<br>`python3 scripts/docs/test_architecture_diagram.py` | **PASS:** both format checks, the direct/transitive advisory scan, 19 docs-consistency unit tests, 20 plan/hash/catalog tests, nine status-artifact hashes, deterministic architecture rendering, and 21 PNG structural tests passed. |
| Hosted .NET validation at the cumulative source revision | Quality lead / Security lead | [run 34153528787](https://github.com/Jamula/Andreja/actions/runs/34153528787) at `0b8edac57e050cb5d51e0b4597b690cbd76b26c3`; [Debug job](https://github.com/Jamula/Andreja/actions/runs/34153528787/job/101840511742), artifact `dotnet-Debug-evidence-1` (`sha256:d8e5aff2615b3ada0ad693090735c6870885bcdd51218ce6b6d7bc1613018b80`); [Release job](https://github.com/Jamula/Andreja/actions/runs/34153528787/job/101840511478), artifact `dotnet-Release-evidence-1` (`sha256:ccb18299c071c7d33c18523321a48c77411b1672342c9f2556a3214d12b2ac6f`); [format job](https://github.com/Jamula/Andreja/actions/runs/34153528787/job/101840511677), artifact `dotnet-format-evidence-1` (`sha256:9a073bde667820af89fa18dab4cb9836b8ff9a83d6d12f4125b17e6b875cf463`); [NuGet audit job](https://github.com/Jamula/Andreja/actions/runs/34153528787/job/101840511667), artifact `nuget-vulnerability-evidence-1` (`sha256:37fc4d1470aabf574ff72c5eeaddde650bdb5bfc63c6c223b3b1ae37f0e4765a`) | **PASS:** Debug and Release solution build/test, separate Debug and Release PostgreSQL-project compiles, formatting, and NuGet vulnerability audit all succeeded. Artifacts share the 2026-09-17 18:54:53 UTC retention deadline; the hosted jobs did not execute PostgreSQL runtime tests. |
| Hosted C# SAST (DevSkim) at the cumulative source revision | Security lead / Quality lead | [.NET Validation run 34153528787, job 101840511727](https://github.com/Jamula/Andreja/actions/runs/34153528787/job/101840511727); [csharp-sast-evidence-1](https://github.com/Jamula/Andreja/actions/runs/34153528787/artifacts/10030174103), artifact ZIP `sha256:116597819704f0ecc861f255e7c87e0ec947881d18e733a61c6eb884f2c61f62` | **PASS WITH RECORDED WARNINGS:** DevSkim `1.0.90` analysis and finding gate passed with zero findings at the exact cumulative commit. Scope was `**/*.cs`, excluding `**/.git/**,**/bin/**,**/obj/**,**/artifacts/**,**/.tools/**`; baseline rule exclusions were `DS137138` (loopback URLs) and `DS162092` (Debug-guard false positives). This is DevSkim evidence, not C# CodeQL or runtime coverage. Node/action deprecation warnings were emitted; requested 14-day artifact retention was capped at 10 days, expiring 2026-09-17 18:54:53 UTC. |
| Supply-chain policy and fail-closed vectors | Quality lead / Security lead | `pwsh -NoProfile -File scripts\supply-chain\Test-SupplyChainPolicy.ps1`; `pwsh -NoProfile -File scripts\supply-chain\Invoke-NegativeTests.ps1` | **PASS:** pins and policy passed; all 36 negative cases produced their expected rejection or bounded acceptance. This proves policy behavior, not a signed release. |
| Evidence harness static validity | Quality lead | `node --check scripts\evidence\browser-e2e.mjs`;<br>`pwsh -NoProfile -Command '& { $tokens = $null; $errors = $null; [System.Management.Automation.Language.Parser]::ParseFile("scripts/evidence/Test-OfflineEvidence.ps1", [ref]$tokens, [ref]$errors) > $null; if ($errors.Count) { $errors \| Format-List; exit 1 } }'`;<br>`pwsh -NoProfile -Command '& { $tokens = $null; $errors = $null; [System.Management.Automation.Language.Parser]::ParseFile("scripts/evidence/Test-TelemetryEvidence.ps1", [ref]$tokens, [ref]$errors) > $null; if ($errors.Count) { $errors \| Format-List; exit 1 } }'` | **PASS (syntax only):** all three scripts parsed. No browser, Compose, offline, or telemetry runtime result is inferred. |
| Hosted OCI build/audit at the cumulative source revision | Operations lead / Quality lead | [OCI Supply Chain run 34153528772](https://github.com/Jamula/Andreja/actions/runs/34153528772) | **PASS WITH RECORDED WARNINGS (unsigned audit only):** the ordinary `push` run for the exact cumulative commit produced manifest `sha256:573c255b7e30fa85bb696568a73d7757fafe043d6e879f5c67723166e7ea0a64` and config `sha256:e039a1eb8e310d4ccd106c16828d7063a8cefcabb2fcb57e84ddf6a4159588b1`. Restore emitted repeated NU1801 source-index warnings, Trivy fell back to embedded checks because cached policy content was absent, and runner/action Node deprecation warnings were emitted. The run passed, but it was not a version-tag event, so the keyless signing job did not run and cannot authorize release, startup, or update. |
| Keyless version-tag signing and offline verification | Security lead / Operations lead | `.github\workflows\oci-supply-chain.yml`;<br>`pwsh -NoProfile -File scripts\supply-chain\Test-OciEvidence.ps1 -BundleDirectory artifacts\supply-chain -TrustedPolicyPath D:\trusted\supply-chain-policy.json -TrustedRootPath D:\trusted\sigstore-trusted-root.json -ExpectedSigningMode keyless-sigstore` | **BLOCKED:** ADR 0010's implementation and 36 policy vectors are present, but repository history contains no qualifying `v*` push run or retained signed bundle for this revision. A reviewed tag decision and independently authenticated root are external prerequisites. |
| PostgreSQL integration and application import | Quality lead | `dotnet test tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj` | **UNAVAILABLE, NOT RUN:** Docker client `29.7.2` was installed but no server responded; `pg_dump`, `pg_restore`, and `psql` were unavailable. No database result is claimed for this revision. |
| Compose browser, passkey, viewport, reconnect, provider-failure, offline, and all-signal OTel evidence | Quality lead / Operations lead | `node scripts\evidence\browser-e2e.mjs`;<br>`pwsh -NoProfile -File scripts\evidence\Test-OfflineEvidence.ps1 -AuditedAppImage $env:ANDREJA_IMAGE`;<br>`pwsh -NoProfile -File scripts\evidence\Test-TelemetryEvidence.ps1 -CollectorMetricsUrl http://127.0.0.1:18888/metrics -PrometheusUrl http://127.0.0.1:19090 -MinimumRequestSpanDelta 10` | **UNAVAILABLE, NOT RUN:** run these commands from the repository root in PowerShell with the evidence stack configured. `ANDREJA_IMAGE` must be the audited application reference (`repository@sha256:` plus 64 lowercase hex digits) for the revision under test, matching Compose; all Compose images must be immutable and preloaded for the offline gate. Browser/telemetry require Edge (`EDGE_PATH` if non-default), the local TLS certificate and bootstrap-token file, the reachable app, and Collector/Prometheus on the specified ports. These prerequisites remain unavailable. The prior run below remains bounded to its historical digest. Human assistive-technology review also remains unavailable. |
| Encrypted database plus Data Protection recovery and restored sign-in | Operations lead / Security lead / Quality lead | Backup, key-custody, clean restore, then real passkey sign-in drill in `docs\operations\self-hosting.md` | **BLOCKED:** neither a current runtime drill nor approved recovery custody exists. Database-only restore is insufficient. |
| Approved update and rollback pair | Operations lead / Security lead / Quality lead | Two separately approved and signed immutable revisions, preserving state in both directions | **BLOCKED:** there is no approved signed pair. Restart evidence and an unsigned image replacement cannot substitute. |
| Numeric SLO, RPO/RTO, retention, and model-spend limits | Cyrus / FinOps lead / Operations lead | Candidate queries in `evidence-gates.md`; canonical `docs\cost-model.md` and `docs\privacy.md` | **BLOCKED ON HUMAN DECISION:** candidates exist, but no governing numeric limits or Phase 1A model-spend envelope/hard stop are approved. No external model call or spend occurred in this rerun. |
| Specialist challenge and residual-risk acceptance | Named packet reviewers / Cyrus | `exit-checklist.md` | **BLOCKED ON REVIEW:** unchecked packet-approval rows remain open. Quality lead does not waive or self-approve another owner's gate. |

The rerun therefore includes the service-free unit/architecture projects,
out-of-solution PostgreSQL compilation, format/advisory/documentation checks,
supply-chain policy vectors, evidence-script syntax, and the exact-revision hosted
OCI audit and C# DevSkim finding gate. It explicitly excludes PostgreSQL runtime execution, all
Compose/browser/operations runtime drills, a qualifying keyless tag run, and human
approvals. An unavailable gate is a milestone blocker, never a skip or a
success-shaped fallback.

## Provenance and versions

| Item | Recorded value |
| --- | --- |
| Live `main` and branch base | `4cf532ef763a1709589ac8d0cf004b7404b8b5b4` |
| Audited implementation commit | `6bfddbc1556e7dc587e44a77a10278382a1e45b0` |
| Audited source tree | `65f3a0e468b0de593f4c62e939583715b21914f4` |
| OCI platform | `linux/arm64` |
| OCI manifest | `sha256:c222231aee9ba30208be27c024f8f534ae998066392f129dc9676302cdfac079` |
| OCI config | `sha256:ca311e7267f5e3a767769d8b665836c7971adb85d0f465e191ec30818fcb2360` |
| Reproducibility | two no-cache builds produced the same manifest digest |
| SPDX 2.3 | `sha256:4e7bf1bb5ad2f44ea54cfa2b375f2845c691ffad2ffa1ff2d55a828ce060c515` |
| CycloneDX 1.6 | `sha256:dcf259b0177c84e38ee7eed1cc10c8df0582dee4037b97f72045881f8ad8cc04` |
| Dependency/final-image/IaC scans | Grype/Grype/Trivy: zero forbidden High/Critical findings |
| SDK/runtime | .NET SDK `10.0.301`; Docker `29.7.2`; Buildx `0.36.1`; Compose `5.4.0` |
| Scanners | Syft `1.28.0`; Grype `0.100.0`; Trivy `0.67.2`; Cosign `2.6.1` |
| Browser harness | Node `22.23.2`; Edge `152.0.4191.41`; CDP virtual CTAP2 authenticator |
| PostgreSQL | `17.6-bookworm@sha256:f3bd19c606e442c3d7bdfa8002e03fe260a1023351e0ea4598032022b68dd6e3` |
| TLS proxy | `caddy@sha256:4c6e91c6ed0e2fa03efd5b44747b625fec79bc9cd06ac5235a779726618e530d` |

The OCI bundle is **unsigned hosted-style evidence**. Local
`Test-OciEvidence.ps1` correctly rejected `-AllowUnsignedHostedEvidence` because
this was not a hosted CI run. No operator trust anchor was available, and the
agent did not generate or self-approve one. The image is audited and
reproducible, but it is not authorized for release, update, or production
startup.

This is a historical record. Accepted
[ADR 0010](../adr/0010-keyless-sigstore-github-oidc.md) and the later Cosign
`3.1.3` policy do not retroactively sign this run. A reviewed hosted version-tag
run must still produce and retain the keyless bundle/root copy and pass
network-blocked verification against an independently held trusted root.

The executed configuration hashes were:

| Configuration | SHA-256 |
| --- | --- |
| `compose.yaml` | `1d798c23f121b399e344bc1c3e832020042f2b907d0b9502d1083e75006fa023` |
| `deploy/compose.evidence.yaml` | `f06b21d940f54d04f531e96a3b40737ebb0e3ddcea127cb94db431ed9ed3e25e` |
| `deploy/compose.offline-evidence.yaml` | `58120166a3ce19ebb57421717300589cfa1e98764e7fe0cb7b682ea7d147f1f6` |
| `deploy/Caddyfile.evidence` | `de8eff3c1e1f574a6b950e2b3afd003af346483f00f7fff32b6f49586e259f6d` |
| `deploy/otel-collector.yaml` | `0f3c290142ec39c1fedd931992edf6d2bc907c84c8229243f5682946699fdb93` |
| Reviewed migration SQL | `4573a249a23f384cb58f9693cc06eebbffec0f4913f0f0fcef1fb76d1a800b4f` |

The local certificate's public trust-anchor SHA-256 was
`b53d79bb145f22df1e23bd5c192de7d31eafaf681becfe6947b628cc0d7b08c3`.
The browser trusted only its exact SPKI; `curl --cacert` trusted only that public
certificate. The private key stayed ignored and was deleted.

## Reproduction boundary

Create random PostgreSQL/bootstrap values and a short-lived localhost
certificate outside Git. On Docker Desktop, stage the bootstrap token into a
volume with the required Linux identity and mode; do not weaken the application
check:

```powershell
docker volume create `
  --label com.docker.compose.project=andreja `
  --label com.docker.compose.volume=evidence-bootstrap `
  andreja_evidence-bootstrap
$source = (Resolve-Path .andreja\bootstrap_token_source).Path
docker run --rm --network none --user 0 --entrypoint /bin/sh `
  --mount type=volume,source=andreja_evidence-bootstrap,target=/secure `
  --mount "type=bind,source=$source,target=/source,readonly" `
  caddy@sha256:4c6e91c6ed0e2fa03efd5b44747b625fec79bc9cd06ac5235a779726618e530d `
  -c 'cp /source /secure/bootstrap_token &&
      chown 1654:1654 /secure/bootstrap_token &&
      chmod 0400 /secure/bootstrap_token'
```

With `.env` pointing only to ignored files and immutable images:

```powershell
docker compose -f compose.yaml -f deploy\compose.evidence.yaml config --quiet
docker compose up --detach postgres
dotnet ef migrations script --idempotent `
  --project src\Adapters\Andreja.Adapters\Andreja.Adapters.csproj `
  --context AndrejaIdentityDbContext `
  --output .andreja\reviewed-migration.sql
$approvedMigrations = @(
  '20260824031732_InitialIdentityTenancy'
  '20260824043341_Phase1AOpenLoopsTasks'
  '20260824075115_ProductionPasskeyIdentity'
  '20260824102012_DurableRecentAuthenticationGrants'
  '20260824154149_DurableProposalConfirmation'
)
& scripts\operations\migrate-database.ps1 `
  -BackupDumpPath backups\postgres\andreja-pre-migration.dump `
  -ReviewedMigrationScriptPath .andreja\reviewed-migration.sql `
  -DatabaseName andreja `
  -ApprovedMigrations $approvedMigrations `
  -ConfirmBackupRestoreAndMigrationReview
docker compose --profile evidence -f compose.yaml `
  -f deploy\compose.evidence.yaml up --detach
curl.exe --fail --cacert .andreja\localhost.pem `
  https://localhost:8443/health/ready
$env:ANDREJA_BOOTSTRAP_TOKEN_FILE =
  (Resolve-Path .andreja\bootstrap_token_source).Path
pwsh -NoProfile -File scripts\evidence\Test-TelemetryEvidence.ps1
```

The migration command applied exactly five approved migrations. It emitted a
known chiseled-image warning that `libgssapi_krb5.so.2` was absent; PostgreSQL
password authentication and all migrations still completed. This warning was
not represented as a clean log.

The audited OCI command was:

```powershell
pwsh -NoProfile -File scripts\supply-chain\New-OciEvidence.ps1 `
  -OutputDirectory artifacts\supply-chain-e44-r3 `
  -Platform linux/arm64 -HostedUnsigned
```

The resulting ignored bundle and reports are not distributable evidence. A
separately trusted operator must rerun without `-HostedUnsigned` and supply the
approved external signing key and trust anchor.

### Exact offline reproduction

Acquire and verify every signed artifact first. The local run used the audited
but unsigned bundle only as non-release evidence; that does not authorize
startup. Preload the exact archive and all four pinned support images while
networking is available, then set `.env` to the audited immutable reference:

```powershell
docker load --input artifacts\supply-chain-e44-r3\image.oci.tar
$env:ANDREJA_IMAGE =
  'andreja-local@sha256:c222231aee9ba30208be27c024f8f534ae998066392f129dc9676302cdfac079'
# Persist the same value in the ignored .env used by Compose.

$files = @(
  'compose.yaml'
  'deploy\compose.evidence.yaml'
  'deploy\compose.offline-evidence.yaml'
)
docker compose --profile evidence $(
  $files | ForEach-Object { '--file'; $_ }
) config --images | ForEach-Object { docker image inspect $_ *> $null }

pwsh -NoProfile -File scripts\evidence\Test-OfflineEvidence.ps1 `
  -AuditedAppImage $env:ANDREJA_IMAGE `
  -DestroySyntheticVolumes
```

The script uses those three Compose files, `up --detach --pull never`, and no
pull or registry fallback. It requires both `${COMPOSE_PROJECT_NAME:-andreja}_edge`
and `${COMPOSE_PROJECT_NAME:-andreja}_backend` to report `Internal=true`,
requires live/ready before and after `docker compose restart app`, and runs a
preloaded pinned Caddy helper in the app network namespace. The helper must
reach both loopback health endpoints and must fail to connect to reserved
TEST-NET address `192.0.2.1`. It always stops the stack; the switch above also
removes the synthetic volumes.

Expected single-line result after cleanup:

```json
{"status":"passed","imagesPreloaded":5,"auditedAppImage":"andreja-local@sha256:c222231aee9ba30208be27c024f8f534ae998066392f129dc9676302cdfac079","pullPolicy":"never","edgeInternal":true,"backendInternal":true,"startupHealthy":true,"restartHealthy":true,"testNetEgressBlocked":true}
```

## Pass/fail matrix

| Gate | Result | Evidence and exclusion |
| --- | --- | --- |
| Clean/live-main precondition | **PASS** | Worktree started clean at live `main` `4cf532e`. |
| Unit and architecture | **PASS** | Release: 242 unit + 18 architecture; Debug: 246 unit + 18 architecture; zero failed/skipped. |
| PostgreSQL integration | **PASS** | Pinned 17.6 disposable database: 16/16, including tenant, concurrency, crash, restart, and idempotency vectors. |
| OCI reproducible build and scans | **PASS (audit only)** | Two equal ARM64 manifests; both SBOMs; dependency, image, and IaC scans reported zero forbidden findings. |
| Trusted OCI authorization | **BLOCKED** | Unsigned local hosted-style evidence was rejected. No separately trusted operator key was available. |
| Explicit migration and readiness | **PASS** | Empty schema, reviewed SQL digest, exact five-ID approval, no startup migration; direct and TLS `/health/live` and `/health/ready` returned 200. |
| Local TLS/reverse proxy | **PASS** | Exact `172.30.44.10` trusted proxy, exact `https://localhost:8443` origin, scoped public trust anchor, replacement forwarded headers, no trust-all callback. |
| Passkey bootstrap/sign-in/recovery | **PASS** | Real Edge CDP virtual CTAP2 authenticator: one-time bootstrap, sign-out/sign-in, lost-credential recovery, replacement sign-in, and used-code replay rejection. Recovery values were held only in process memory. |
| Open Loops/BYOK seam | **PASS within local scope** | Deterministic browser path completed proposal, confirmation, persistence, list, completion, JSON export, and two-step delete. Unit conformance covers local OpenAI-compatible timeout/cancel/malformed/error/revoke/budget cases. No external provider or paid call ran. |
| Restart/reconnect persistence | **PASS** | Browser observed reconnect UI; completed task, identity cookie, Data Protection state, database state, audit, and subsequent deletion survived app restart. |
| Phone/tablet/desktop and keyboard | **PASS (basic)** | 320/768/1280 had no horizontal overflow, a labelled main region, and zero unnamed interactive controls; six real Tab events reached at least three distinct controls. No human assistive-technology study was performed. |
| PostgreSQL dump/restore | **PARTIAL / BLOCKED for exit** | Pinned `pg_dump`/`pg_restore` clean-instance rehearsal restored 5 migrations, 1 synthetic identity, 1 passkey, 4 security-audit rows, and 0 deleted tasks. The plaintext synthetic dump was checksum-verified and destroyed, but encrypted recovery-set custody plus restored app sign-in with restored keys was not run. |
| Data Protection persistence/at-rest | **PARTIAL / BLOCKED for exit** | One mode-`0600` key file persisted; browser sign-in survived app restart. Host-volume encryption and an encrypted, separately held recovery copy were not independently demonstrated. |
| Application export/import | **PASS (supplemental #87)** | Production local CLI emitted a canonical authenticated archive from a repeatable-read tenant snapshot; exact-schema dry-run and serializable clean-instance commit passed against two disposable PostgreSQL 17 databases. Source/target portable counts matched `1|1|1|1|1|1|1|1|1`; the user-visible task matched; excluded credential/passkey/recovery/grant/token/login/bootstrap rows totaled zero; identical retry was idempotent. No real data or archive was retained. |
| Offline startup/no egress | **PASS for local evidence** | `Test-OfflineEvidence.ps1` verified all 5 immutable images were preloaded, used `--pull never`, required both networks internal, passed audited-image live/ready before and after restart, and rejected a TEST-NET `192.0.2.1` connection from the app network namespace. |
| OTel metrics/traces/logs | **PASS** | Counters were sampled before and strictly after the complete browser flow plus app restart. Accepted spans increased `1 -> 188` (delta `187`, versus the required non-health threshold `10`), metric points `0 -> 119`, and fixed-content logs `1 -> 2`. Prometheus reported policy checks `55`, suppressed attributes `181`, and `sum(violations) or vector(0) = 0`. Unit canaries prove task/prompt/response/token/recovery/raw-ID attributes are removed. |
| Update/rollback | **BLOCKED** | The audited digest started against preserved state, but no second separately approved and signed revision existed. Restart or replacing an unaudited test image is not represented as an update/rollback rehearsal. |
| SLO/RPO/RTO and cost approval | **BLOCKED** | Nonzero telemetry baselines exist, but numeric SLO/RPO/RTO, retention, and external model-spend envelopes still require Cyrus approval. |

## Commands also passed

- `dotnet format Andreja.slnx --verify-no-changes --no-restore`
- PostgreSQL-project format verification
- NuGet direct/transitive vulnerability scan
- supply-chain pin policy
- all 20 fail-closed supply-chain negative cases
- evidence Compose interpolation
- `node --check scripts\evidence\browser-e2e.mjs`
- strict post-browser `Test-TelemetryEvidence.ps1`
- exact preloaded-image `Test-OfflineEvidence.ps1`

## Decision

Issue #62's tooling premise is resolved: local Linux ARM64 Docker, PostgreSQL,
and a real-browser virtual authenticator are available and reproducible. Phase
1A exit remains blocked by trusted OCI signing, encrypted database-plus-key
recovery with restored sign-in, a genuine
approved update/rollback pair, and human approval of SLO/RPO/RTO, retention,
cost, and residual risk. None of those gates is waived by the passing rows.

## Supplemental application-portability evidence (#87)

The #87 fallback began from clean live `main`
`27a702c9a6308aa7be41ec9930829b417a6d5e3e`. It used only synthetic fixed
records and a locally generated one-run archive key. PostgreSQL `17-alpine` ran
locally in Docker; two explicitly migrated disposable databases were used.

- solution build: zero warnings/errors;
- unit/WAF operations contract: duplicate-area and no-web-mutation negatives;
- live integration:
  `ApplicationPortabilityTests.ExportDryRunAndAtomicImportRoundTripPortableDataOnly`;
- concurrency regression: four fresh-database races between distinct export IDs
  each produced exactly one commit; the waiting importer began a fresh serializable
  transaction and rejected the committed ledger/dirty state. Exact replay remained
  idempotent. Cancellation, bounded lock timeout, injected pre-transaction failure,
  and invalid archive validation all released or avoided the dedicated non-pooled
  session lock and a following import succeeded;
- operator rehearsal: dry-run, approved atomic commit, source/target count and
  visible-task comparison, excluded-table zero check, and idempotent retry;
- authenticated-envelope tamper was rejected before any mutation;
- temporary archive, key, SQL fixtures, databases, and container were destroyed.

This closes only #87's implementation/evidence gap. It does not claim Phase 1A
exit, release authorization, trusted OCI provenance, recovery custody, or
update/rollback approval.

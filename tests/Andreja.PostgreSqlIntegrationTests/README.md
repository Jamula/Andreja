# Local PostgreSQL identity evidence

These tests are intentionally outside `Andreja.slnx`: the normal deterministic test
suite has no database dependency. By default, the assembly fixture uses
`Testcontainers.PostgreSql` to start the pinned
`postgres:17.6-bookworm@sha256:f3bd19c606e442c3d7bdfa8002e03fe260a1023351e0ea4598032022b68dd6e3`
image through the local Docker daemon and disposes it after the run.

Run the complete single-command suite:

```powershell
dotnet test --project tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj
```

To use an existing disposable loopback database instead, create an empty database
whose name starts with `andreja_test_` and set the explicit override:

```powershell
$env:ANDREJA_TEST_POSTGRES = 'Host=localhost;Database=andreja_test_identity;Username=postgres;Password=<local-only>'
dotnet test --project tests\Andreja.PostgreSqlIntegrationTests\Andreja.PostgreSqlIntegrationTests.csproj
```

The fixture refuses non-loopback hosts, invalid connection strings, and any other
database name. It creates isolated per-test `andreja_test_*` databases, drops
them before and after each test,
applies the real migrations from empty, and proves tenant-filtered enumeration,
fail-closed writes, composite cross-tenant foreign keys, global issuer/subject
uniqueness, durable Open Loops tasks, idempotent task receipts, and cross-tenant
task denial. It also proves durable proposal/audit/receipt persistence, atomic task
confirmation, process restart and simulated crash-before/crash-after-commit recovery,
microsecond/UTC canonical payload round-trips, concurrent confirmation, conflicting
idempotency reuse, exact tenant/user/purpose denial, and composite actor/active-resource
references. The forward-only schema-split migration is exercised from the previous
schema with retained rows. Concurrent distinct and duplicate passkey registrations
prove serialized device limits without lost updates. If neither Docker nor an
explicit override is available, startup fails closed with a `BLOCKED` error; no test
is silently skipped. Do not use a shared or production database.

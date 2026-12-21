using Andreja.Adapters.PostgreSql;
using Andreja.Adapters.Identity.AspNetCore;
using Andreja.Adapters.OpenLoops;
using Andreja.Modules.Identity;
using Andreja.Modules.OpenLoops;
using Andreja.Modules.Proposals;
using Andreja.Platform.Contracts.Proposals;
using Andreja.Platform.Contracts.OpenLoops;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;
using System.Buffers.Binary;
using System.Data.Common;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Andreja.PostgreSqlIntegrationTests;

[TestClass]
[DoNotParallelize]
public sealed class PostgreSqlIdentityTests
{
    private static readonly string[] ExpectedVisibleTenantNames = ["ALPHA"];
    private static readonly string[] ExpectedModuleSchemas =
        ["control_plane", "identity", "open_loops"];
    private static readonly string[] ExpectedWeeklyTags = ["work", "weekly"];
    private static readonly byte[] PriorAttestationObject = [1];
    private static readonly byte[] PriorClientDataJson = [2];
    private static readonly string[] PriorTransports = ["internal"];
    private string adminConnectionString = string.Empty;
    private string connectionString = string.Empty;
    private string databaseName = string.Empty;

    private ServiceProvider services = null!;
    private string tokenPath = null!;
    private string bootstrapToken = null!;

    [TestInitialize]
    public async Task InitializeAsync()
    {
        adminConnectionString = PostgreSqlTestDatabase.GetConnectionString();

        try
        {
            var configured = new Npgsql.NpgsqlConnectionStringBuilder(adminConnectionString);
            var adminDatabaseName = configured.Database;
            if (string.IsNullOrWhiteSpace(adminDatabaseName)
                || !adminDatabaseName.StartsWith("andreja_test_", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "ANDREJA_TEST_POSTGRES must target a disposable database named andreja_test_*.");
            }

            databaseName = $"andreja_test_identity_{Guid.NewGuid():N}";
            configured.Database = databaseName;
            connectionString = configured.ConnectionString;
            await CreateDatabaseAsync(databaseName);

            var tokenBytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            bootstrapToken = Convert.ToBase64String(tokenBytes);
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(tokenBytes);
            tokenPath = Path.Join(AppContext.BaseDirectory, $"{Guid.NewGuid():N}.bootstrap");
            await File.WriteAllTextAsync(tokenPath, bootstrapToken);
            MakeReadOnly(tokenPath);

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [$"{LocalIdentityOptions.SectionName}:AuthenticationScheme"] =
                        IdentityConstants.ApplicationScheme,
                    [$"{LocalIdentityOptions.SectionName}:RelyingPartyId"] = "localhost",
                    [$"{LocalIdentityOptions.SectionName}:AllowedOrigins:0"] = "https://localhost",
                    [$"{LocalIdentityOptions.SectionName}:BootstrapTokenFile"] = tokenPath,
                    [$"{LocalIdentityOptions.SectionName}:BootstrapTokenBytes"] = "32",
                    [$"{LocalIdentityOptions.SectionName}:MaximumPasskeysPerUser"] = "3",
                    [$"{LocalIdentityOptions.SectionName}:RecoveryCodeCount"] = "8",
                    [$"{LocalIdentityOptions.SectionName}:RecoveryCodeLifetime"] = "90.00:00:00",
                    [$"{LocalIdentityOptions.SectionName}:RecoveryRateLimitAttempts"] = "3",
                    [$"{LocalIdentityOptions.SectionName}:RecoveryRateLimitWindow"] = "00:15:00",
                })
                .Build();
            var collection = new ServiceCollection();
            collection.AddLogging();
            collection.AddOptions();
            collection.AddDataProtection();
            collection.AddHttpContextAccessor();
            collection.AddSingleton(TimeProvider.System);
            collection.AddAndrejaIdentityPostgreSql(connectionString);
            collection.AddAndrejaLocalIdentity(
                configuration.GetRequiredSection(LocalIdentityOptions.SectionName));
            collection.AddAndrejaOpenLoopsPostgreSql();
            collection.AddSingleton<IRecurringTaskScheduler, IcalRecurringTaskScheduler>();
            collection.AddScoped<OpenLoopsTaskApplication>();
            services = collection.BuildServiceProvider();

            await using var scope = services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
            await database.Database.MigrateAsync();
        }
        catch (Exception initializationException)
        {
            try
            {
                await DisposeAsync();
            }
            catch (AggregateException cleanupException)
            {
                throw new AggregateException(
                    "PostgreSQL identity test initialization and cleanup both failed.",
                    initializationException,
                    cleanupException);
            }

            throw;
        }
    }

    [TestCleanup]
    public async Task DisposeAsync()
    {
        List<Exception> cleanupFailures = [];
        var currentServices = services;
        if (currentServices is not null)
        {
            try
            {
                await currentServices.DisposeAsync();
            }
            catch (Exception exception) when (
                exception is Npgsql.NpgsqlException or InvalidOperationException
                    or IOException or AggregateException)
            {
                cleanupFailures.Add(exception);
            }
            finally
            {
                services = null!;
            }
        }

        if (!string.IsNullOrEmpty(databaseName))
        {
            try
            {
                await DropDatabaseAsync(databaseName);
            }
            catch (Exception exception) when (
                exception is Npgsql.NpgsqlException or InvalidOperationException or TimeoutException)
            {
                cleanupFailures.Add(exception);
            }
            finally
            {
                databaseName = string.Empty;
            }
        }

        try
        {
            if (!string.IsNullOrEmpty(tokenPath))
            {
                DeleteReadOnlyFile(tokenPath);
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            cleanupFailures.Add(exception);
        }
        finally
        {
            tokenPath = string.Empty;
            bootstrapToken = string.Empty;
        }

        if (cleanupFailures.Count > 0)
        {
            throw new AggregateException(
                "PostgreSQL identity test cleanup failed.",
                cleanupFailures);
        }
    }

    [TestMethod]
    public async Task CleanDatabaseMigrationCreatesOnlyModuleSchemas()
    {
        await using var connection = new Npgsql.NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new Npgsql.NpgsqlCommand(
            """
            SELECT DISTINCT table_schema
            FROM information_schema.tables
            WHERE table_schema IN ('identity','control_plane','open_loops','portability')
            ORDER BY table_schema
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync();
        List<string> schemas = [];
        while (await reader.ReadAsync())
        {
            schemas.Add(reader.GetString(0));
        }

        CollectionAssert.AreEqual(
            ExpectedModuleSchemas,
            schemas);
    }

    [TestMethod]
    public async Task ForwardMigrationMovesPriorSchemaRowsWithoutRebuildingData()
    {
        await using (var resetScope = CreateScope())
        {
            var resetDatabase =
                resetScope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
            await resetDatabase.Database.EnsureDeletedAsync();
        }

        services.GetRequiredService<NpgsqlDataSource>().Clear();

        await using var scope = CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
        await database.Database.GetService<IMigrator>().MigrateAsync(
            "20260825004005_ApplicationPortability");

        var exportId = Guid.CreateVersion7();
        var tenantId = Guid.CreateVersion7();
        var appUserId = Guid.CreateVersion7();
        var credentialUserId = Guid.CreateVersion7();
        var principalId = Guid.CreateVersion7();
        var membershipId = Guid.CreateVersion7();
        var taskId = Guid.CreateVersion7();
        var proposalId = Guid.CreateVersion7();
        var auditId = Guid.CreateVersion7();
        var credentialId = RandomNumberGenerator.GetBytes(32);
        var createdAt = new DateTimeOffset(2026, 8, 25, 0, 30, 0, TimeSpan.Zero);
        using var passkeyKey = ECDsa.Create();
        passkeyKey.GenerateKey(
            ECCurve.CreateFromOid(new Oid("1.2.840.10045.3.1.7")));
        var publicKey = EncodeCosePublicKey(passkeyKey);
        var priorPasskeyData = SerializeDotNet10PasskeyData(publicKey, createdAt);
        await using (var seedConnection = new Npgsql.NpgsqlConnection(connectionString))
        {
            await seedConnection.OpenAsync();
            await using var seed = seedConnection.CreateCommand();
            seed.CommandText =
            """
                INSERT INTO identity.tenants
                    ("Id","NormalizedName","DisplayName","DataResidency","Plan","Status")
                VALUES
                    (@tenantId,'PRIOR-SCHEMA','Prior schema','local','SelfHosted',1);

                INSERT INTO identity.app_users
                    ("Id","DisplayName","PrimaryExternalIdentityId")
                VALUES
                    (@appUserId,'Prior schema owner',NULL);

                INSERT INTO identity.credential_users
                    ("Id","AppUserId","UserName","NormalizedUserName","Email","NormalizedEmail",
                     "EmailConfirmed","PasswordHash","SecurityStamp","ConcurrencyStamp",
                     "PhoneNumber","PhoneNumberConfirmed","TwoFactorEnabled","LockoutEnd",
                     "LockoutEnabled","AccessFailedCount")
                VALUES
                    (@credentialUserId,@appUserId,'prior-schema-owner','PRIOR-SCHEMA-OWNER',
                     NULL,NULL,TRUE,NULL,'prior-security-stamp','prior-concurrency-stamp',
                     NULL,FALSE,FALSE,NULL,FALSE,0);

                INSERT INTO identity.user_passkeys
                    ("CredentialId","UserId","Data")
                VALUES
                    (@credentialId,@credentialUserId,@passkeyData::jsonb);

                INSERT INTO identity.principals
                    ("Id","TenantId","AppUserId","DisplayName")
                VALUES
                    (@principalId,@tenantId,@appUserId,'Prior schema owner');

                INSERT INTO identity.memberships
                    ("Id","TenantId","AppUserId","PrincipalId","Role","Status")
                VALUES
                    (@membershipId,@tenantId,@appUserId,@principalId,1,1);

                INSERT INTO open_loops.tasks
                    ("Id","Version","TenantId","OwnerPrincipalId","Title","Details","DueAt",
                     "Status","SourceKind","SourceReference","CreatedAt","CompletedAt")
                VALUES
                    (@taskId,1,@tenantId,@principalId,'Retained task',NULL,NULL,
                     1,'assistant','assistant:prior-schema',@createdAt,NULL);

                INSERT INTO open_loops.proposals
                    ("Id","Version","TenantId","ActorId","ActorAppUserId","SourceActorId",
                     "Purpose","SourceKind","SourceReference","Operation","ResourceReference",
                     "CanonicalPayload","PayloadDigest","BeforeCanonical","AfterCanonical",
                     "CreatedAt","ExpiresAt","State","ActiveTaskId")
                VALUES
                    (@proposalId,2,@tenantId,@principalId,@appUserId,@principalId,
                     'CreateTask','assistant','assistant:prior-schema','create-task',
                     'open-loop-task:retained','{}',@digest,'{}','{"title":"Retained task"}',
                     @createdAt,@expiresAt,1,@taskId);

                INSERT INTO open_loops.proposal_receipts
                    ("TenantId","ActorId","IdempotencyKey","Intent","ProposalId",
                     "ProposalVersion","Outcome","TaskId","TaskVersion")
                VALUES
                    (@tenantId,@principalId,'prior-confirmation',@confirmationIntent,@proposalId,
                     2,0,@taskId,1);

                INSERT INTO open_loops.proposal_audit
                    ("Id","TenantId","ActorId","ProposalId","ProposalVersion","Action","Outcome",
                     "SourceKind","SourceReference","OccurredAt")
                VALUES
                    (@auditId,@tenantId,@principalId,@proposalId,2,0,0,
                     'assistant','assistant:prior-schema',@createdAt);

                INSERT INTO portability.application_imports
                    ("ExportId","ManifestSha256","TenantReference","ImportedAt")
                VALUES
                    (@exportId,@digest,'prior-schema',@createdAt)
                """;
            seed.Parameters.AddWithValue("tenantId", tenantId);
            seed.Parameters.AddWithValue("appUserId", appUserId);
            seed.Parameters.AddWithValue("credentialUserId", credentialUserId);
            seed.Parameters.AddWithValue("credentialId", credentialId);
            seed.Parameters.AddWithValue("passkeyData", priorPasskeyData);
            seed.Parameters.AddWithValue("principalId", principalId);
            seed.Parameters.AddWithValue("membershipId", membershipId);
            seed.Parameters.AddWithValue("taskId", taskId);
            seed.Parameters.AddWithValue("proposalId", proposalId);
            seed.Parameters.AddWithValue(
                "confirmationIntent",
                $"confirm:{proposalId:D}:2");
            seed.Parameters.AddWithValue("auditId", auditId);
            seed.Parameters.AddWithValue("exportId", exportId);
            seed.Parameters.AddWithValue("digest", new string('b', 64));
            seed.Parameters.AddWithValue("createdAt", createdAt);
            seed.Parameters.AddWithValue("expiresAt", createdAt.AddDays(1));
            await seed.ExecuteNonQueryAsync();
        }

        await database.Database.MigrateAsync();

        await using var connection = new Npgsql.NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new Npgsql.NpgsqlCommand(
            """
            SELECT
                to_regclass('control_plane.application_imports') IS NOT NULL,
                (SELECT count(*) FROM control_plane.application_imports WHERE "ExportId"=@id),
                to_regclass('portability.application_imports') IS NULL,
                to_regclass('open_loops.proposals') IS NULL,
                to_regclass('open_loops.proposal_receipts') IS NULL,
                to_regclass('open_loops.proposal_audit') IS NULL,
                (SELECT count(*) FROM open_loops.tasks WHERE "Id"=@taskId),
                (SELECT count(*) FROM control_plane.proposals WHERE "Id"=@proposalId),
                (SELECT count(*) FROM control_plane.proposal_receipts
                 WHERE "ProposalId"=@proposalId),
                (SELECT count(*) FROM control_plane.proposal_audit
                 WHERE "Id"=@auditId),
                EXISTS (
                    SELECT 1
                    FROM control_plane.proposals p
                    JOIN control_plane.proposal_receipts r
                      ON r."TenantId"=p."TenantId"
                     AND r."ProposalId"=p."Id"
                     AND r."ActorId"=p."ActorId"
                     AND r."TaskId"=p."ActiveTaskId"
                    JOIN control_plane.proposal_audit a
                      ON a."TenantId"=p."TenantId"
                     AND a."ProposalId"=p."Id"
                     AND a."ActorId"=p."ActorId"
                    JOIN open_loops.tasks t
                      ON t."TenantId"=p."TenantId"
                     AND t."Id"=p."ActiveTaskId"
                     AND t."OwnerPrincipalId"=p."ActorId"
                    WHERE p."Id"=@proposalId
                      AND p."TenantId"=@tenantId
                      AND p."ActorId"=@principalId
                      AND p."ActorAppUserId"=@appUserId
                      AND p."SourceActorId"=@principalId
                      AND r."TaskVersion"=t."Version"
                      AND a."ProposalVersion"=p."Version"
                )
            """,
            connection);
        command.Parameters.AddWithValue("id", exportId);
        command.Parameters.AddWithValue("taskId", taskId);
        command.Parameters.AddWithValue("proposalId", proposalId);
        command.Parameters.AddWithValue("auditId", auditId);
        command.Parameters.AddWithValue("tenantId", tenantId);
        command.Parameters.AddWithValue("principalId", principalId);
        command.Parameters.AddWithValue("appUserId", appUserId);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.IsTrue(await reader.ReadAsync());
        Assert.IsTrue(reader.GetBoolean(0));
        Assert.AreEqual(1L, reader.GetInt64(1));
        Assert.IsTrue(reader.GetBoolean(2));
        Assert.IsTrue(reader.GetBoolean(3));
        Assert.IsTrue(reader.GetBoolean(4));
        Assert.IsTrue(reader.GetBoolean(5));
        Assert.AreEqual(1L, reader.GetInt64(6));
        Assert.AreEqual(1L, reader.GetInt64(7));
        Assert.AreEqual(1L, reader.GetInt64(8));
        Assert.AreEqual(1L, reader.GetInt64(9));
        Assert.IsTrue(reader.GetBoolean(10));
        await reader.DisposeAsync();

        string requestOptions;
        string[] stateCookies;
        await using (var optionsScope = CreateScope())
        {
            var accessor = optionsScope.ServiceProvider
                .GetRequiredService<IHttpContextAccessor>();
            var passkeyContext = CreateSecureContext(optionsScope.ServiceProvider);
            accessor.HttpContext = passkeyContext;
            var users = optionsScope.ServiceProvider
                .GetRequiredService<UserManager<AspNetIdentityUser>>();
            var persistedUser = await users.FindByIdAsync(credentialUserId.ToString("D"));
            Assert.IsNotNull(persistedUser);
            var persistedPasskey = Assert.ContainsSingle(
                await users.GetPasskeysAsync(persistedUser));
            CollectionAssert.AreEqual(credentialId, persistedPasskey.CredentialId);
            CollectionAssert.AreEqual(publicKey, persistedPasskey.PublicKey);
            Assert.AreEqual(createdAt, persistedPasskey.CreatedAt);
            Assert.AreEqual(0u, persistedPasskey.SignCount);
            Assert.AreEqual("Prior schema passkey", persistedPasskey.Name);
            Assert.IsNull(persistedPasskey.Aaguid);

            var signInManager = optionsScope.ServiceProvider
                .GetRequiredService<SignInManager<AspNetIdentityUser>>();
            requestOptions = await signInManager.MakePasskeyRequestOptionsAsync(persistedUser);
            stateCookies = passkeyContext.Response.Headers.SetCookie
                .Select(header => header!.Split(';', 2)[0])
                .ToArray();
            Assert.IsNotEmpty(stateCookies);
        }

        await using (var verificationScope = CreateScope())
        {
            var assertionContext =
                CreateSecureContext(verificationScope.ServiceProvider);
            assertionContext.Request.Headers.Cookie = string.Join("; ", stateCookies);
            verificationScope.ServiceProvider
                .GetRequiredService<IHttpContextAccessor>()
                .HttpContext = assertionContext;
            var users = verificationScope.ServiceProvider
                .GetRequiredService<UserManager<AspNetIdentityUser>>();
            var persistedUser = await users.FindByIdAsync(credentialUserId.ToString("D"));
            Assert.IsNotNull(persistedUser);
            var signInManager = verificationScope.ServiceProvider
                .GetRequiredService<SignInManager<AspNetIdentityUser>>();
            var assertion = CreatePasskeyAssertionJson(
                requestOptions,
                passkeyKey,
                credentialId,
                credentialUserId.ToString("D"));
            var signInResult = await signInManager.PasskeySignInAsync(assertion);

            Assert.IsTrue(signInResult.Succeeded, signInResult.ToString());
            Assert.IsNotEmpty(assertionContext.Response.Headers.SetCookie);
            var updatedPasskey = Assert.ContainsSingle(
                await users.GetPasskeysAsync(persistedUser));
            Assert.AreEqual(1u, updatedPasskey.SignCount);
        }

        var priorContext = new TenantPrincipalContext(
            new TenantId(tenantId),
            new AppUserId(appUserId),
            new PrincipalId(principalId),
            OpenLoopsPolicy.Purpose);
        await using (var replayScope = CreateScope(priorContext))
        {
            var application = replayScope.ServiceProvider
                .GetRequiredService<OpenLoopsTaskApplication>();
            var replay = await application.ConfirmAsync(
                priorContext,
                proposalId,
                2,
                "prior-confirmation");

            Assert.AreEqual(ProposalTransitionOutcome.IdempotentReplay, replay.Outcome);
            Assert.AreEqual(taskId, replay.Task?.Id);
            Assert.AreEqual(proposalId, replay.Proposal?.ProposalId);
        }

        var exportKey = RandomNumberGenerator.GetBytes(32);
        var exportPath = Path.Join(
            AppContext.BaseDirectory,
            $"prior-schema-{Guid.NewGuid():N}.andreja");
        try
        {
            var export = await PostgreSqlApplicationPortability.ExportAsync(
                connectionString,
                tenantId,
                exportPath,
                exportKey,
                "integration-prior-schema");

            Assert.IsTrue(File.Exists(exportPath));
            Assert.AreEqual(64, export.TenantReference.Length);
            Assert.IsTrue(
                export.Counts.Values.Any(count => count > 0),
                "The upgraded tenant must produce portable data.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(exportKey);
            if (File.Exists(exportPath))
            {
                File.Delete(exportPath);
            }
        }

        await AssertForeignKeyViolationAsync(
            connectionString,
            "FK_tasks_principals_TenantId_OwnerPrincipalId",
            """
            INSERT INTO open_loops.tasks
                ("Id","Version","TenantId","OwnerPrincipalId","Title","Status",
                 "SourceKind","SourceReference","CreatedAt")
            VALUES
                (@id,1,@tenantId,@principalId,'Invalid tenant task',1,
                 'assistant','assistant:invalid-tenant',@createdAt)
            """,
            parameterized =>
            {
                parameterized.Parameters.AddWithValue("id", Guid.CreateVersion7());
                parameterized.Parameters.AddWithValue("tenantId", Guid.CreateVersion7());
                parameterized.Parameters.AddWithValue("principalId", principalId);
                parameterized.Parameters.AddWithValue("createdAt", createdAt);
            });
        await AssertForeignKeyViolationAsync(
            connectionString,
            "FK_proposal_audit_principals_TenantId_ActorId",
            """
            INSERT INTO control_plane.proposal_audit
                ("Id","TenantId","ActorId","ProposalId","ProposalVersion","Action","Outcome",
                 "SourceKind","SourceReference","OccurredAt")
            VALUES
                (@id,@tenantId,@actorId,@proposalId,2,0,0,
                 'assistant','assistant:invalid-actor',@occurredAt)
            """,
            parameterized =>
            {
                parameterized.Parameters.AddWithValue("id", Guid.CreateVersion7());
                parameterized.Parameters.AddWithValue("tenantId", tenantId);
                parameterized.Parameters.AddWithValue("actorId", Guid.CreateVersion7());
                parameterized.Parameters.AddWithValue("proposalId", proposalId);
                parameterized.Parameters.AddWithValue("occurredAt", createdAt);
            });
        await AssertForeignKeyViolationAsync(
            connectionString,
            "FK_proposal_receipts_tasks_TenantId_TaskId_ActorId",
            """
            INSERT INTO control_plane.proposal_receipts
                ("TenantId","ActorId","IdempotencyKey","Intent","ProposalId",
                 "ProposalVersion","Outcome","TaskId","TaskVersion")
            VALUES
                (@tenantId,@actorId,'invalid-task','confirm',@proposalId,
                 2,0,@taskId,1)
            """,
            parameterized =>
            {
                parameterized.Parameters.AddWithValue("tenantId", tenantId);
                parameterized.Parameters.AddWithValue("actorId", principalId);
                parameterized.Parameters.AddWithValue("proposalId", proposalId);
                parameterized.Parameters.AddWithValue("taskId", Guid.CreateVersion7());
            });
    }

    [TestMethod]
    public async Task MigrationCreatesEmptyDatabaseAndEnforcesTwoTenantIsolation()
    {
        var tenantA = await SeedTenantAsync("TENANT-A");
        var tenantB = await SeedTenantAsync("TENANT-B");

        await AddContactAsync(tenantA, "ALPHA");
        await AddContactAsync(tenantB, "BETA");

        await using var scope = CreateScope(tenantA.Context);
        var database = scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
        var visible = await database.Contacts.Select(contact => contact.NormalizedName).ToArrayAsync();

        CollectionAssert.AreEqual(ExpectedVisibleTenantNames, visible);
        database.Contacts.Add(
            new Contact(ContactId.New(), tenantB.Context.TenantId, "FORBIDDEN", "Forbidden"));
        await Assert.ThrowsExactlyAsync<IdentityAccessDeniedException>(
            () => database.SaveChangesAsync());
    }

    [TestMethod]
    public async Task CompositeReferenceAndIssuerSubjectUniquenessFailInDatabase()
    {
        var tenantA = await SeedTenantAsync("TENANT-A");
        var tenantB = await SeedTenantAsync("TENANT-B");

        await using (var scope = CreateScope(tenantA.Context))
        {
            var database = scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
            database.Contacts.Add(
                new Contact(
                    ContactId.New(),
                    tenantA.Context.TenantId,
                    "CROSS-TENANT",
                    "Cross tenant",
                    tenantB.Context.PrincipalId));
            await Assert.ThrowsExactlyAsync<DbUpdateException>(() => database.SaveChangesAsync());
        }

        await AddExternalIdentityAsync(tenantA, "https://issuer.example", "same-subject");
        await Assert.ThrowsExactlyAsync<DbUpdateException>(
            () => AddExternalIdentityAsync(
                tenantB,
                "https://issuer.example",
                "same-subject"));
    }

    [TestMethod]
    public async Task TaskMigrationPersistsIdempotentLifecycleAndEnforcesTenantIsolation()
    {
        var tenantA = await SeedTenantAsync("TASK-TENANT-A");
        var tenantB = await SeedTenantAsync("TASK-TENANT-B");
        var contextA = tenantA.Context with { Purpose = OpenLoopsPolicy.Purpose };
        var contextB = tenantB.Context with { Purpose = OpenLoopsPolicy.Purpose };
        var createdAt = new DateTimeOffset(2026, 8, 24, 4, 30, 0, TimeSpan.Zero);
        var task = new OpenLoopTask(
            Guid.CreateVersion7(),
            contextA.TenantId,
            contextA.PrincipalId,
            "Persisted task",
            null,
            null,
            "assistant",
            "assistant:integration",
            createdAt);

        await using (var scope = CreateScope(contextA))
        {
            var store = scope.ServiceProvider.GetRequiredService<IOpenLoopsTaskStore>();
            var created = await store.CreateAsync(
                contextA,
                task,
                Guid.CreateVersion7(),
                "create-integration");
            Assert.AreEqual(TaskMutationOutcome.Applied, created.Outcome);
        }

        await using (var scope = CreateScope(contextB))
        {
            var store = scope.ServiceProvider.GetRequiredService<IOpenLoopsTaskStore>();
            Assert.IsEmpty(await store.ListAsync(contextB));
            var crossTenant = await store.CompleteAsync(
                contextB,
                task.Id,
                task.Version,
                "complete-cross-tenant",
                createdAt.AddMinutes(1));
            Assert.AreEqual(TaskMutationOutcome.NotFound, crossTenant.Outcome);
        }

        await using (var scope = CreateScope(contextA))
        {
            var store = scope.ServiceProvider.GetRequiredService<IOpenLoopsTaskStore>();
            var persisted = Assert.ContainsSingle(await store.ListAsync(contextA));
            var openVersion = persisted.Version;
            var completed = await store.CompleteAsync(
                contextA,
                persisted.Id,
                openVersion,
                "complete-integration",
                createdAt.AddMinutes(1));
            var replay = await store.CompleteAsync(
                contextA,
                persisted.Id,
                openVersion,
                "complete-integration",
                createdAt.AddMinutes(2));

            Assert.AreEqual(TaskMutationOutcome.Applied, completed.Outcome);
            Assert.AreEqual(TaskMutationOutcome.IdempotentReplay, replay.Outcome);
            Assert.AreEqual(OpenLoopTaskStatus.Completed, replay.Task?.Status);
        }
    }

    [TestMethod]
    public async Task RecurringTaskStorePreservesReplayScopeAndUndoSemantics()
    {
        var identity = await SeedTenantAsync("RECURRING-TASK-TENANT");
        var context = identity.Context with { Purpose = OpenLoopsPolicy.Purpose };
        var dueAt = new DateTimeOffset(2026, 9, 1, 9, 0, 0, TimeSpan.Zero);
        Guid firstId = Guid.CreateVersion7();
        Guid secondId = Guid.CreateVersion7();
        long firstCompletedVersion;
        long secondCompletedVersion;

        await using (var scope = CreateScope(context))
        {
            var application =
                scope.ServiceProvider.GetRequiredService<OpenLoopsTaskApplication>();
            var first = await application.CreateManualAsync(
                context,
                firstId,
                new("First review", "Notes.", dueAt, ["work"], "FREQ=MONTHLY;COUNT=3"),
                "recurring-first-create");
            var second = await application.CreateManualAsync(
                context,
                secondId,
                new("Second review", "Notes.", dueAt, ["work"], "FREQ=MONTHLY;COUNT=3"),
                "recurring-second-create");
            var firstVersion = first.Task!.Version;
            var secondVersion = second.Task!.Version;
            var completedFirst = await application.CompleteAsync(
                context,
                firstId,
                firstVersion,
                "recurring-first-complete");
            var completedSecond = await application.CompleteAsync(
                context,
                secondId,
                secondVersion,
                "recurring-second-complete");
            firstCompletedVersion = completedFirst.Task!.Version;
            secondCompletedVersion = completedSecond.Task!.Version;

            var tasks = await application.ListAsync(context);
            var successors = tasks.Where(task => task.SourceKind == "recurrence").ToArray();
            Assert.HasCount(2, successors);
            Assert.AreNotEqual(successors[0].Id, successors[1].Id);
            Assert.AreNotEqual(
                successors[0].Recurrence!.SeriesId,
                successors[1].Recurrence!.SeriesId);

            var replay = await application.CompleteAsync(
                context,
                firstId,
                firstVersion,
                "recurring-first-complete");
            var changedVersion = await application.CompleteAsync(
                context,
                firstId,
                firstVersion + 1,
                "recurring-first-complete");
            Assert.AreEqual(TaskMutationOutcome.IdempotentReplay, replay.Outcome);
            Assert.AreEqual(TaskMutationOutcome.Conflict, changedVersion.Outcome);

            var reopened = await application.ReopenAsync(
                context,
                secondId,
                secondCompletedVersion,
                "recurring-second-undo");
            Assert.AreEqual(TaskMutationOutcome.Applied, reopened.Outcome);
            Assert.HasCount(3, await application.ListAsync(context));

            var firstSuccessor = successors.Single(task =>
                string.Equals(
                    task.Recurrence!.SeriesId,
                    first.Task.Recurrence!.SeriesId,
                    StringComparison.Ordinal));
            await application.CompleteAsync(
                context,
                firstSuccessor.Id,
                firstSuccessor.Version,
                "recurring-first-second-complete");
            var blockedUndo = await application.ReopenAsync(
                context,
                firstId,
                firstCompletedVersion,
                "recurring-first-blocked-undo");
            Assert.AreEqual(TaskMutationOutcome.Conflict, blockedUndo.Outcome);
        }

        await using (var scope = CreateScope(context))
        {
            var application =
                scope.ServiceProvider.GetRequiredService<OpenLoopsTaskApplication>();
            var deleted = await application.DeleteAsync(
                context,
                firstId,
                firstCompletedVersion,
                "recurring-first-delete");
            var staleReplay = await application.CompleteAsync(
                context,
                firstId,
                1,
                "recurring-first-complete");
            Assert.AreEqual(TaskMutationOutcome.Applied, deleted.Outcome);
            Assert.AreEqual(TaskMutationOutcome.IdempotentReplay, staleReplay.Outcome);
        }
    }

    [TestMethod]
    public async Task RecurringUndoDetachesReceiptsAndAdvancesSuccessorIncarnation()
    {
        var identity = await SeedTenantAsync("RECURRING-INCARNATION");
        var context = identity.Context with { Purpose = OpenLoopsPolicy.Purpose };
        var taskId = Guid.CreateVersion7();

        await using var scope = CreateScope(context);
        var application = scope.ServiceProvider.GetRequiredService<OpenLoopsTaskApplication>();
        var store = scope.ServiceProvider.GetRequiredService<IOpenLoopsTaskStore>();
        var database = scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
        var created = await application.CreateManualAsync(
            context,
            taskId,
            new(
                "Original recurring task",
                "Original notes.",
                new DateTimeOffset(2026, 9, 1, 9, 0, 0, TimeSpan.Zero),
                ["work"],
                "FREQ=MONTHLY;COUNT=3"),
            "incarnation-pg-create");
        var original = Assert.IsInstanceOfType<OpenLoopTask>(created.Task);
        var completed = await application.CompleteAsync(
            context,
            original.Id,
            original.Version,
            "incarnation-pg-complete-1");
        var firstSuccessor = (await application.ListAsync(context))
            .Single(task => task.Id != original.Id);
        var staleVersion = firstSuccessor.Version;
        var staleReceipt = await store.UpdateAsync(
            context,
            firstSuccessor.Id,
            staleVersion + 10,
            new(
                "Stale update",
                firstSuccessor.DisplayDetails,
                firstSuccessor.DueAt,
                firstSuccessor.Tags,
                firstSuccessor.RecurrenceRule),
            "incarnation-pg-stale-receipt",
            DateTimeOffset.UtcNow);
        Assert.AreEqual(TaskMutationOutcome.Conflict, staleReceipt.Outcome);

        var reopened = await application.ReopenAsync(
            context,
            original.Id,
            completed.Task!.Version,
            "incarnation-pg-reopen");
        var detached = await database.OpenLoopTaskReceipts
            .SingleAsync(receipt =>
                receipt.IdempotencyKey == "incarnation-pg-stale-receipt");
        Assert.AreEqual(TaskMutationOutcome.Applied, reopened.Outcome);
        Assert.IsNull(detached.TaskId);
        Assert.IsNull(detached.TaskVersion);

        var updated = await application.UpdateAsync(
            context,
            original.Id,
            reopened.Task!.Version,
            new(
                "Renamed recurring task",
                "Updated notes.",
                original.DueAt,
                original.Tags,
                original.RecurrenceRule),
            "incarnation-pg-update");
        var recompleted = await application.CompleteAsync(
            context,
            original.Id,
            updated.Task!.Version,
            "incarnation-pg-complete-2");
        var replacement = (await application.ListAsync(context))
            .Single(task => task.Id == firstSuccessor.Id);
        var staleUpdate = await store.UpdateAsync(
            context,
            replacement.Id,
            staleVersion,
            new(
                "Stale replacement",
                replacement.DisplayDetails,
                replacement.DueAt,
                replacement.Tags,
                replacement.RecurrenceRule),
            "incarnation-pg-stale-update",
            DateTimeOffset.UtcNow);

        Assert.AreEqual(TaskMutationOutcome.Applied, recompleted.Outcome);
        Assert.IsGreaterThan(staleVersion, replacement.Version);
        Assert.AreEqual("Renamed recurring task", replacement.Title);
        Assert.AreEqual(TaskMutationOutcome.Conflict, staleUpdate.Outcome);
        Assert.AreEqual("Renamed recurring task", staleUpdate.Task?.Title);
    }

    [TestMethod]
    public async Task CockpitMetadataAndWaitingLifecycleRoundTripInPostgreSql()
    {
        var identity = await SeedTenantAsync("COCKPIT-TENANT");
        var context = identity.Context with { Purpose = OpenLoopsPolicy.Purpose };
        var taskId = Guid.CreateVersion7();
        var occurredAt = new DateTimeOffset(2026, 12, 8, 16, 0, 0, TimeSpan.Zero);
        long version;

        await using (var scope = CreateScope(context))
        {
            var application =
                scope.ServiceProvider.GetRequiredService<OpenLoopsTaskApplication>();
            var created = await application.CreateManualAsync(
                context,
                taskId,
                new(
                    "Prepare the weekly review",
                    "Collect local evidence.",
                    occurredAt.AddDays(2),
                    ["work", "weekly"],
                    "FREQ=WEEKLY;COUNT=12;BYDAY=MO"),
                "cockpit-create-0001");
            Assert.AreEqual(TaskMutationOutcome.Applied, created.Outcome);
            version = Assert.IsInstanceOfType<OpenLoopTask>(created.Task).Version;
        }

        await using (var scope = CreateScope(context))
        {
            var application =
                scope.ServiceProvider.GetRequiredService<OpenLoopsTaskApplication>();
            var waiting = await application.WaitAsync(
                context,
                taskId,
                version,
                "cockpit-wait-0001");
            Assert.AreEqual(TaskMutationOutcome.Applied, waiting.Outcome);
            Assert.AreEqual(OpenLoopTaskStatus.WaitingFor, waiting.Task?.Status);
            version = Assert.IsInstanceOfType<OpenLoopTask>(waiting.Task).Version;

            var reopened = await application.ReopenAsync(
                context,
                taskId,
                version,
                "cockpit-reopen-0001");
            Assert.AreEqual(TaskMutationOutcome.Applied, reopened.Outcome);
            Assert.AreEqual(OpenLoopTaskStatus.Open, reopened.Task?.Status);
            var reopenedTask = Assert.IsInstanceOfType<OpenLoopTask>(reopened.Task);
            Assert.AreEqual(
                "FREQ=WEEKLY;COUNT=12;BYDAY=MO",
                reopenedTask.RecurrenceRule);
            CollectionAssert.AreEquivalent(
                ExpectedWeeklyTags,
                reopenedTask.Tags.ToArray());
        }
    }

    [TestMethod]
    public async Task ProposalConfirmationIsAtomicAndSurvivesProcessRestart()
    {
        var identity = await SeedTenantAsync("PROPOSAL-RESTART");
        var context = identity.Context with { Purpose = OpenLoopsPolicy.Purpose };
        Proposal proposal;
        ProposalConfirmationResult applied;
        await using (var scope = CreateScope(context))
        {
            var application = scope.ServiceProvider.GetRequiredService<OpenLoopsTaskApplication>();
            proposal = await application.ProposeAsync(
                context,
                new("Durable confirmation", "Restart proof", null),
                "assistant:restart-proof");
            applied = await application.ConfirmAsync(
                context,
                proposal.ProposalId,
                proposal.Version,
                "restart-confirmation");
        }

        await using var restartedServices = CreateProposalServiceProvider();
        await using var restartedScope = restartedServices.CreateAsyncScope();
        restartedScope.ServiceProvider
            .GetRequiredService<ScopedTenantPrincipalContext>()
            .Set(context);
        var restarted = restartedScope.ServiceProvider
            .GetRequiredService<OpenLoopsTaskApplication>();
        var replay = await restarted.ConfirmAsync(
            context,
            proposal.ProposalId,
            proposal.Version,
            "restart-confirmation");
        var conflictingReuse = await restarted.ConfirmAsync(
            context,
            proposal.ProposalId,
            proposal.Version + 1,
            "restart-confirmation");
        var invalidState = await restarted.ConfirmAsync(
            context,
            proposal.ProposalId,
            proposal.Version + 1,
            "restart-invalid-state");
        var database = restartedScope.ServiceProvider
            .GetRequiredService<AndrejaIdentityDbContext>();

        Assert.AreEqual(ProposalTransitionOutcome.Applied, applied.Outcome);
        Assert.AreEqual(ProposalTransitionOutcome.IdempotentReplay, replay.Outcome);
        Assert.AreEqual(applied.Task?.Id, replay.Task?.Id);
        Assert.AreEqual(ProposalTransitionOutcome.Conflict, conflictingReuse.Outcome);
        Assert.AreEqual(ProposalTransitionOutcome.InvalidState, invalidState.Outcome);
        Assert.AreEqual(ProposalState.Confirmed, replay.Proposal?.State);
        Assert.ContainsSingle(await database.OpenLoopTasks.AsNoTracking().ToArrayAsync());
        var audits = await database.ProposalAudits.AsNoTracking().ToArrayAsync();
        Assert.AreEqual(2, audits.Length);
        Assert.AreEqual(
            1,
            audits.Count(audit => audit.Outcome == ProposalTransitionOutcome.Applied));
        Assert.AreEqual(
            2,
            await database.ProposalReceipts.AsNoTracking().CountAsync());
    }

    [TestMethod]
    public async Task McpProposalPersistsWithoutOpenLoopsMaterialization()
    {
        var identity = await SeedTenantAsync("PROPOSAL-MCP");
        var context = identity.Context with { Purpose = "mcp.review" };
        var canonical = """{"serverId":"local.review","toolName":"review","arguments":{}}""";
        var createdAt = new DateTimeOffset(
            DateTimeOffset.UtcNow.UtcTicks / TimeSpan.TicksPerMicrosecond
                * TimeSpan.TicksPerMicrosecond,
            TimeSpan.Zero);
        var proposal = new Proposal(
            Guid.CreateVersion7(),
            1,
            context.TenantId.Value,
            context.PrincipalId.Value,
            context.Purpose,
            new("mcp", "local.review/review", context.PrincipalId.Value),
            new(
                "mcp.call-tool",
                "open-loops/tasks",
                canonical,
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))),
            new("{}", canonical),
            createdAt,
            createdAt.AddMinutes(10),
            ProposalState.Pending);

        await using (var scope = CreateScope(context))
        {
            var store = scope.ServiceProvider.GetRequiredService<IProposalStore>();
            Assert.IsTrue(await store.TryCreateAsync(proposal, CancellationToken.None));
            var invalid = proposal with
            {
                ProposalId = Guid.CreateVersion7(),
                Operation = proposal.Operation with { PayloadDigest = new string('0', 64) },
            };
            await Assert.ThrowsExactlyAsync<ArgumentException>(
                async () => await store.TryCreateAsync(invalid, CancellationToken.None));
        }

        await using var restartedServices = CreateProposalServiceProvider();
        await using var restartedScope = restartedServices.CreateAsyncScope();
        restartedScope.ServiceProvider
            .GetRequiredService<ScopedTenantPrincipalContext>()
            .Set(context);
        var persisted = await restartedScope.ServiceProvider
            .GetRequiredService<IProposalStore>()
            .GetAsync(
                context.TenantId.Value,
                proposal.ProposalId,
                CancellationToken.None);
        var database = restartedScope.ServiceProvider
            .GetRequiredService<AndrejaIdentityDbContext>();

        Assert.AreEqual(proposal, persisted);
        Assert.IsEmpty(await database.OpenLoopTasks.AsNoTracking().ToArrayAsync());
    }

    [TestMethod]
    [DataRow(ProposalAction.Reject, ProposalState.Rejected)]
    [DataRow(ProposalAction.Cancel, ProposalState.Cancelled)]
    public async Task McpProposalTransitionsUseStoredPurposeAndKeepExecutionBlocked(
        ProposalAction action,
        ProposalState expectedState)
    {
        var identity = await SeedTenantAsync($"PROPOSAL-MCP-{action.ToString().ToUpperInvariant()}");
        var context = identity.Context with { Purpose = "mcp.review" };
        var createdAt = new DateTimeOffset(
            DateTimeOffset.UtcNow.UtcTicks / TimeSpan.TicksPerMicrosecond
                * TimeSpan.TicksPerMicrosecond,
            TimeSpan.Zero);
        var canonical = """{"serverId":"local.review","toolName":"review","arguments":{}}""";
        var proposal = new Proposal(
            Guid.CreateVersion7(),
            1,
            context.TenantId.Value,
            context.PrincipalId.Value,
            context.Purpose,
            new("mcp", "local.review/review", context.PrincipalId.Value),
            new(
                "mcp.call-tool",
                "open-loops/tasks",
                canonical,
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))),
            new("{}", canonical),
            createdAt,
            createdAt.AddMinutes(10),
            ProposalState.Pending);

        ProposalTransitionRequest transition;
        await using (var scope = CreateScope(context))
        {
            var store = scope.ServiceProvider.GetRequiredService<IProposalStore>();
            Assert.IsTrue(await store.TryCreateAsync(proposal, CancellationToken.None));
            var blocked = await store.TryTransitionAsync(
                new(
                    proposal.ProposalId,
                    proposal.Version,
                    proposal.TenantId,
                    proposal.ActorId,
                    ProposalAction.Confirm,
                    "mcp-confirm-blocked",
                    createdAt.AddMinutes(1)),
                CancellationToken.None);
            transition = new(
                proposal.ProposalId,
                proposal.Version,
                proposal.TenantId,
                proposal.ActorId,
                action,
                $"mcp-{action.ToString().ToLowerInvariant()}-transition",
                createdAt.AddMinutes(2));
            var applied = await store.TryTransitionAsync(
                transition,
                CancellationToken.None);
            var replay = await store.TryTransitionAsync(
                transition with { OccurredAt = transition.OccurredAt.AddSeconds(1) },
                CancellationToken.None);

            Assert.AreEqual(ProposalTransitionOutcome.Conflict, blocked.Outcome);
            Assert.AreEqual(ProposalState.Pending, blocked.Proposal?.State);
            Assert.AreEqual(ProposalTransitionOutcome.Applied, applied.Outcome);
            Assert.AreEqual(expectedState, applied.Proposal?.State);
            Assert.AreEqual(ProposalTransitionOutcome.IdempotentReplay, replay.Outcome);
            Assert.IsEmpty(await scope.ServiceProvider
                .GetRequiredService<AndrejaIdentityDbContext>()
                .OpenLoopTasks
                .AsNoTracking()
                .ToArrayAsync());
        }

        await using (var scope = CreateScope(
                         context with { Purpose = OpenLoopsPolicy.Purpose }))
        {
            var store = scope.ServiceProvider.GetRequiredService<IProposalStore>();
            var wrongPurpose = await store.TryTransitionAsync(
                transition with
                {
                    IdempotencyKey = "mcp-wrong-purpose-transition",
                },
                CancellationToken.None);
            var wrongPurposeReplay = await store.TryTransitionAsync(
                transition,
                CancellationToken.None);

            Assert.AreEqual(ProposalTransitionOutcome.Denied, wrongPurpose.Outcome);
            Assert.IsNull(wrongPurpose.Proposal);
            Assert.AreEqual(ProposalTransitionOutcome.Denied, wrongPurposeReplay.Outcome);
            Assert.IsNull(wrongPurposeReplay.Proposal);
        }
    }

    [TestMethod]
    public async Task ProposalCanonicalPayloadSurvivesTimestampPrecisionAndRestart()
    {
        var identity = await SeedTenantAsync("PROPOSAL-PRECISION");
        var context = identity.Context with { Purpose = OpenLoopsPolicy.Purpose };
        var preciseNow = new DateTimeOffset(
                2026,
                8,
                24,
                21,
                14,
                33,
                TimeSpan.Zero)
            .AddTicks(1_234_567);
        var suppliedDueAt = new DateTimeOffset(
                2026,
                8,
                25,
                9,
                30,
                0,
                TimeSpan.FromHours(5.5))
            .AddTicks(765_437);
        Proposal proposal;
        await using (var proposingServices = CreateProposalServiceProvider(
                         timeProvider: new FixedTimeProvider(preciseNow)))
        await using (var proposingScope = proposingServices.CreateAsyncScope())
        {
            proposingScope.ServiceProvider
                .GetRequiredService<ScopedTenantPrincipalContext>()
                .Set(context);
            proposal = await proposingScope.ServiceProvider
                .GetRequiredService<OpenLoopsTaskApplication>()
                .ProposeAsync(
                    context,
                    new("Canonical precision", "PostgreSQL round-trip", suppliedDueAt),
                    "assistant:canonical-precision");
        }

        Assert.AreEqual(TimeSpan.Zero, proposal.CreatedAt.Offset);
        Assert.AreEqual(0, proposal.CreatedAt.Ticks % TimeSpan.TicksPerMicrosecond);
        using (var payload = JsonDocument.Parse(proposal.Operation.CanonicalPayload))
        {
            var root = payload.RootElement;
            var payloadCreatedAt = root.GetProperty("createdAt").GetDateTimeOffset();
            var payloadDueAt = root.GetProperty("dueAt").GetDateTimeOffset();
            Assert.AreEqual(proposal.CreatedAt, payloadCreatedAt);
            Assert.AreEqual(TimeSpan.Zero, payloadDueAt.Offset);
            Assert.AreEqual(0, payloadDueAt.Ticks % TimeSpan.TicksPerMicrosecond);
        }

        ProposalConfirmationResult applied;
        await using (var confirmingServices = CreateProposalServiceProvider(
                         timeProvider: new FixedTimeProvider(preciseNow.AddMinutes(1))))
        await using (var persistedScope = confirmingServices.CreateAsyncScope())
        {
            persistedScope.ServiceProvider
                .GetRequiredService<ScopedTenantPrincipalContext>()
                .Set(context);
            var application = persistedScope.ServiceProvider
                .GetRequiredService<OpenLoopsTaskApplication>();
            var persisted = await application.GetProposalAsync(context, proposal.ProposalId);
            Assert.IsNotNull(persisted);
            Assert.AreEqual(proposal.CreatedAt, persisted.CreatedAt);
            Assert.AreEqual(
                proposal.Operation.CanonicalPayload,
                persisted.Operation.CanonicalPayload);
            Assert.AreEqual(proposal.Operation.PayloadDigest, persisted.Operation.PayloadDigest);
            var discarded = await application.ProposeManualSkillAsync(
                context,
                new("Discard pending manual item", "Sensitive pending notes.", null),
                "finance-administration",
                "manual-pending-item");
            Assert.IsTrue(await application.DeleteManualProposalAsync(
                context,
                discarded.ProposalId));
            Assert.IsNull(await application.GetProposalAsync(
                context,
                discarded.ProposalId));
            var staleDiscardConfirmation = await application.ConfirmAsync(
                context,
                discarded.ProposalId,
                discarded.Version,
                "confirm-discarded-manual-pg");
            Assert.AreEqual(
                ProposalTransitionOutcome.Conflict,
                staleDiscardConfirmation.Outcome);
            Assert.AreEqual(
                ProposalState.Cancelled,
                staleDiscardConfirmation.Proposal?.State);
            Assert.AreEqual(
                discarded.Version + 1,
                staleDiscardConfirmation.Proposal?.Version);
            Assert.IsTrue(ProposalRedaction.IsRedacted(
                staleDiscardConfirmation.Proposal
                ?? throw new InvalidOperationException(
                    "Expected a cancelled proposal tombstone.")));
            Assert.IsNull(staleDiscardConfirmation.Task);
            applied = await application.ConfirmAsync(
                context,
                proposal.ProposalId,
                proposal.Version,
                "precision-confirmation");
        }

        await using var restartedServices = CreateProposalServiceProvider(
            timeProvider: new FixedTimeProvider(preciseNow.AddMinutes(2)));
        await using var restartedScope = restartedServices.CreateAsyncScope();
        restartedScope.ServiceProvider
            .GetRequiredService<ScopedTenantPrincipalContext>()
            .Set(context);
        var restarted = restartedScope.ServiceProvider
            .GetRequiredService<OpenLoopsTaskApplication>();
        var replay = await restarted.ConfirmAsync(
            context,
            proposal.ProposalId,
            proposal.Version,
            "precision-confirmation");
        var persistedTask = Assert.ContainsSingle(await restarted.ListAsync(context));

        Assert.AreEqual(ProposalTransitionOutcome.Applied, applied.Outcome);
        Assert.AreEqual(ProposalTransitionOutcome.IdempotentReplay, replay.Outcome);
        Assert.AreEqual(applied.Task?.Id, replay.Task?.Id);
        Assert.AreEqual(TimeSpan.Zero, persistedTask.CreatedAt.Offset);
        Assert.AreEqual(0, persistedTask.CreatedAt.Ticks % TimeSpan.TicksPerMicrosecond);
        Assert.AreEqual(TimeSpan.Zero, persistedTask.DueAt?.Offset);
        Assert.AreEqual(0, persistedTask.DueAt?.Ticks % TimeSpan.TicksPerMicrosecond);

        var deleted = await restarted.DeleteAsync(
            context,
            persistedTask.Id,
            persistedTask.Version,
            "precision-delete");
        Assert.AreEqual(TaskMutationOutcome.Applied, deleted.Outcome);
        Assert.IsNull(await restarted.GetProposalAsync(context, proposal.ProposalId));
        var deletionReplay = await restarted.ConfirmAsync(
            context,
            proposal.ProposalId,
            proposal.Version,
            "precision-confirmation");
        Assert.AreEqual(
            ProposalTransitionOutcome.IdempotentReplay,
            deletionReplay.Outcome);
        Assert.IsNull(deletionReplay.Task);
        if (deletionReplay.Proposal is not { } deletionTombstone)
        {
            Assert.Fail("Expected a redacted proposal tombstone.");
            return;
        }
        Assert.IsTrue(ProposalRedaction.IsRedacted(deletionTombstone));
        var conflictingKeyReuse = await restarted.ConfirmAsync(
            context,
            Guid.CreateVersion7(),
            1,
            "precision-confirmation");
        Assert.AreEqual(
            ProposalTransitionOutcome.Conflict,
            conflictingKeyReuse.Outcome);
        Assert.IsNull(conflictingKeyReuse.Task);
        Assert.IsNull(conflictingKeyReuse.Proposal);
    }

    [TestMethod]
    public async Task ProposalCreationTranslatesDatabaseFailuresAndPreservesDuplicateConflict()
    {
        var identity = await SeedTenantAsync("PROPOSAL-CREATE-FAILURE");
        var context = identity.Context with { Purpose = OpenLoopsPolicy.Purpose };
        foreach (var checkpoint in new[]
                 {
                     ProposalCreationCheckpoint.BeforeActorBindingRead,
                     ProposalCreationCheckpoint.BeforeWrite,
                 })
        {
            await using var failingServices = CreateProposalServiceProvider(
                creationFaultInjector: new ThrowDbAtCreationCheckpoint(checkpoint));
            await using var scope = failingServices.CreateAsyncScope();
            scope.ServiceProvider
                .GetRequiredService<ScopedTenantPrincipalContext>()
                .Set(context);
            var application =
                scope.ServiceProvider.GetRequiredService<OpenLoopsTaskApplication>();

            await Assert.ThrowsExactlyAsync<ProposalPersistenceException>(() =>
                application.ProposeAsync(
                    context,
                    new($"Failure at {checkpoint}", "Synthetic failure.", null),
                    $"assistant:{checkpoint}"));
        }

        await using var normalServices = CreateProposalServiceProvider();
        await using var normalScope = normalServices.CreateAsyncScope();
        normalScope.ServiceProvider
            .GetRequiredService<ScopedTenantPrincipalContext>()
            .Set(context);
        var normalApplication =
            normalScope.ServiceProvider.GetRequiredService<OpenLoopsTaskApplication>();
        var proposal = await normalApplication.ProposeAsync(
            context,
            new("Duplicate proposal", null, null),
            "assistant:duplicate-proposal");
        var store = normalScope.ServiceProvider.GetRequiredService<IProposalStore>();

        Assert.IsFalse(await store.TryCreateAsync(proposal, CancellationToken.None));
    }

    [TestMethod]
    public async Task TaskDeletionAndProposalRedactionCommitAtomically()
    {
        var identity = await SeedTenantAsync("PROPOSAL-DELETE-ATOMIC");
        var context = identity.Context with { Purpose = OpenLoopsPolicy.Purpose };

        async Task<(
            Proposal Proposal,
            OpenLoopTask Task,
            string ConfirmationKey,
            Guid LegacyProposalId)>
            CreateConfirmedAsync(string label)
        {
            await using var services = CreateProposalServiceProvider();
            await using var scope = services.CreateAsyncScope();
            scope.ServiceProvider
                .GetRequiredService<ScopedTenantPrincipalContext>()
                .Set(context);
            var application =
                scope.ServiceProvider.GetRequiredService<OpenLoopsTaskApplication>();
            var proposal = await application.ProposeAsync(
                context,
                new(label, "Sensitive notes.", null),
                $"assistant:{label}");
            var confirmationKey = $"confirm-{label}";
            var confirmed = await application.ConfirmAsync(
                context,
                proposal.ProposalId,
                proposal.Version,
                confirmationKey);
            var task = Assert.IsInstanceOfType<OpenLoopTask>(confirmed.Task);
            var legacyId = Guid.CreateVersion7();
            var legacyCanonical = """{"title":"Migrated proposal"}""";
            var legacy = ProposalRecord.FromDomain(
                new Proposal(
                    legacyId,
                    1,
                    context.TenantId.Value,
                    context.PrincipalId.Value,
                    OpenLoopsPolicy.Purpose,
                    new("assistant", $"assistant:legacy:{label}", context.PrincipalId.Value),
                    new(
                        "create-task",
                        $"open-loop-task:{label}",
                        legacyCanonical,
                        Convert.ToHexString(
                            SHA256.HashData(Encoding.UTF8.GetBytes(legacyCanonical)))),
                    new("{}", legacyCanonical),
                    DateTimeOffset.UtcNow,
                    DateTimeOffset.UtcNow.AddMinutes(10),
                    ProposalState.Pending),
                context.AppUserId);
            legacy.Confirm(task.Id);
            var database =
                scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
            database.Proposals.Add(legacy);
            await database.SaveChangesAsync();
            return (proposal, task, confirmationKey, legacyId);
        }

        var beforeCommit = await CreateConfirmedAsync("before-commit");
        var afterCommit = await CreateConfirmedAsync("after-commit");
        foreach (var (target, checkpoint) in new[]
                 {
                     (beforeCommit, OpenLoopsTaskDeletionCheckpoint.BeforeCommit),
                     (afterCommit, OpenLoopsTaskDeletionCheckpoint.AfterCommit),
                 })
        {
            await using var failingServices = CreateProposalServiceProvider(
                deletionFaultInjector: new ThrowAtDeletionCheckpoint(checkpoint));
            await using var failingScope = failingServices.CreateAsyncScope();
            failingScope.ServiceProvider
                .GetRequiredService<ScopedTenantPrincipalContext>()
                .Set(context);
            await Assert.ThrowsExactlyAsync<SimulatedProcessCrashException>(() =>
                failingScope.ServiceProvider
                    .GetRequiredService<OpenLoopsTaskApplication>()
                    .DeleteAsync(
                        context,
                        target.Task.Id,
                        target.Task.Version,
                        $"delete-{target.Task.Id:D}"));

            await using var verification = CreateScope(context);
            var verificationApplication =
                verification.ServiceProvider.GetRequiredService<OpenLoopsTaskApplication>();
            var persisted = await verificationApplication.GetProposalAsync(
                context,
                target.Proposal.ProposalId);
            var persistedLegacy = await verification.ServiceProvider
                .GetRequiredService<AndrejaIdentityDbContext>()
                .Proposals
                .SingleAsync(candidate => candidate.Id == target.LegacyProposalId);
            if (checkpoint == OpenLoopsTaskDeletionCheckpoint.BeforeCommit)
            {
                Assert.IsNotNull(persisted);
                Assert.IsFalse(ProposalRedaction.IsRedacted(persisted));
                Assert.AreEqual(target.Task.Id, persistedLegacy.ActiveTaskId);
                Assert.AreEqual(
                    """{"title":"Migrated proposal"}""",
                    persistedLegacy.CanonicalPayload);
                Assert.IsFalse(
                    ProposalRedaction.IsRedacted(persistedLegacy.ToDomain()));
                Assert.Contains(
                    target.Task.Id,
                    (await verificationApplication.ListAsync(context))
                    .Select(task => task.Id));
            }
            else
            {
                Assert.IsNull(persisted);
                Assert.IsNull(persistedLegacy.ActiveTaskId);
                Assert.AreEqual(
                    """{"title":"Migrated proposal"}""",
                    persistedLegacy.CanonicalPayload);
                Assert.IsFalse(
                    ProposalRedaction.IsRedacted(persistedLegacy.ToDomain()));
                Assert.DoesNotContain(
                    target.Task.Id,
                    (await verificationApplication.ListAsync(context))
                    .Select(task => task.Id));
                var replay = await verificationApplication.ConfirmAsync(
                    context,
                    target.Proposal.ProposalId,
                    target.Proposal.Version,
                    target.ConfirmationKey);
                Assert.AreEqual(
                    ProposalTransitionOutcome.IdempotentReplay,
                    replay.Outcome);
                Assert.IsNull(replay.Task);
                Assert.IsTrue(ProposalRedaction.IsRedacted(
                    replay.Proposal
                    ?? throw new InvalidOperationException(
                        "Expected a redacted proposal tombstone.")));
            }
        }
    }

    [TestMethod]
    public async Task ConcurrentProposalConfirmationsCommitExactlyOneEffect()
    {
        var identity = await SeedTenantAsync("PROPOSAL-CONCURRENCY");
        var context = identity.Context with { Purpose = OpenLoopsPolicy.Purpose };
        Proposal proposal;
        await using (var scope = CreateScope(context))
        {
            proposal = await scope.ServiceProvider
                .GetRequiredService<OpenLoopsTaskApplication>()
                .ProposeAsync(
                    context,
                    new("Concurrent confirmation", null, null),
                    "assistant:concurrency");
        }

        async Task<ProposalConfirmationResult> ConfirmAsync(string key)
        {
            await using var scope = CreateScope(context);
            return await scope.ServiceProvider
                .GetRequiredService<OpenLoopsTaskApplication>()
                .ConfirmAsync(context, proposal.ProposalId, proposal.Version, key);
        }

        var results = await Task.WhenAll(
            ConfirmAsync("concurrent-confirm-a"),
            ConfirmAsync("concurrent-confirm-b"));

        Assert.AreEqual(
            1,
            results.Count(result => result.Outcome == ProposalTransitionOutcome.Applied));
        Assert.AreEqual(
            1,
            results.Count(result => result.Outcome == ProposalTransitionOutcome.Conflict));
        await using var verification = CreateScope(context);
        var database = verification.ServiceProvider
            .GetRequiredService<AndrejaIdentityDbContext>();
        Assert.ContainsSingle(await database.OpenLoopTasks.AsNoTracking().ToArrayAsync());
        Assert.ContainsSingle(
            await database.ProposalAudits
                .AsNoTracking()
                .Where(audit => audit.Outcome == ProposalTransitionOutcome.Applied)
                .ToArrayAsync());
    }

    [TestMethod]
    public async Task ConfirmationRecoversFromCrashBeforeAndAfterCommit()
    {
        var identity = await SeedTenantAsync("PROPOSAL-CRASH");
        var context = identity.Context with { Purpose = OpenLoopsPolicy.Purpose };
        Proposal beforeCommitProposal;
        Proposal afterCommitProposal;
        await using (var scope = CreateScope(context))
        {
            var application = scope.ServiceProvider.GetRequiredService<OpenLoopsTaskApplication>();
            beforeCommitProposal = await application.ProposeAsync(
                context,
                new("Crash before commit", null, null),
                "assistant:before-commit");
            afterCommitProposal = await application.ProposeAsync(
                context,
                new("Crash after commit", null, null),
                "assistant:after-commit");
        }

        await using (var crashingServices = CreateProposalServiceProvider(
                         new ThrowAtCheckpoint(ProposalConfirmationCheckpoint.BeforeCommit)))
        await using (var crashingScope = crashingServices.CreateAsyncScope())
        {
            crashingScope.ServiceProvider
                .GetRequiredService<ScopedTenantPrincipalContext>()
                .Set(context);
            await Assert.ThrowsExactlyAsync<SimulatedProcessCrashException>(
                () => crashingScope.ServiceProvider
                    .GetRequiredService<OpenLoopsTaskApplication>()
                    .ConfirmAsync(
                        context,
                        beforeCommitProposal.ProposalId,
                        beforeCommitProposal.Version,
                        "crash-before-commit"));
        }

        await using (var verification = CreateScope(context))
        {
            var application = verification.ServiceProvider
                .GetRequiredService<OpenLoopsTaskApplication>();
            var pending = await application.GetProposalAsync(
                context,
                beforeCommitProposal.ProposalId);
            Assert.AreEqual(ProposalState.Pending, pending?.State);
            Assert.IsEmpty(await application.ListAsync(context));
            var retry = await application.ConfirmAsync(
                context,
                beforeCommitProposal.ProposalId,
                beforeCommitProposal.Version,
                "crash-before-commit");
            Assert.AreEqual(ProposalTransitionOutcome.Applied, retry.Outcome);
        }

        await using (var crashingServices = CreateProposalServiceProvider(
                         new ThrowAtCheckpoint(ProposalConfirmationCheckpoint.AfterCommit)))
        await using (var crashingScope = crashingServices.CreateAsyncScope())
        {
            crashingScope.ServiceProvider
                .GetRequiredService<ScopedTenantPrincipalContext>()
                .Set(context);
            await Assert.ThrowsExactlyAsync<SimulatedProcessCrashException>(
                () => crashingScope.ServiceProvider
                    .GetRequiredService<OpenLoopsTaskApplication>()
                    .ConfirmAsync(
                        context,
                        afterCommitProposal.ProposalId,
                        afterCommitProposal.Version,
                        "crash-after-commit"));
        }

        await using (var restarted = CreateScope(context))
        {
            var replay = await restarted.ServiceProvider
                .GetRequiredService<OpenLoopsTaskApplication>()
                .ConfirmAsync(
                    context,
                    afterCommitProposal.ProposalId,
                    afterCommitProposal.Version,
                    "crash-after-commit");
            Assert.AreEqual(ProposalTransitionOutcome.IdempotentReplay, replay.Outcome);
            Assert.AreEqual(2, (await restarted.ServiceProvider
                .GetRequiredService<OpenLoopsTaskApplication>()
                .ListAsync(context)).Count);
        }
    }

    [TestMethod]
    public async Task ProposalConfirmationFailsClosedForWrongIdentityPurposeAndOrphanReferences()
    {
        var owner = await SeedTenantAsync("PROPOSAL-OWNER");
        var otherTenant = await SeedTenantAsync("PROPOSAL-OTHER");
        var context = owner.Context with { Purpose = OpenLoopsPolicy.Purpose };
        var otherPrincipal = await SeedAdditionalPrincipalAsync(owner, "PROPOSAL-PEER");
        Proposal proposal;
        await using (var scope = CreateScope(context))
        {
            proposal = await scope.ServiceProvider
                .GetRequiredService<OpenLoopsTaskApplication>()
                .ProposeAsync(
                    context,
                    new("Tenant constrained", null, null),
                    "assistant:tenant-constraint");
        }

        var otherTenantContext = otherTenant.Context with { Purpose = OpenLoopsPolicy.Purpose };
        await using (var scope = CreateScope(otherTenantContext))
        {
            var result = await scope.ServiceProvider
                .GetRequiredService<OpenLoopsTaskApplication>()
                .ConfirmAsync(
                    otherTenantContext,
                    proposal.ProposalId,
                    proposal.Version,
                    "wrong-tenant-confirm");
            Assert.AreEqual(ProposalTransitionOutcome.NotFound, result.Outcome);
        }

        var wrongUser = context with { AppUserId = AppUserId.New() };
        await using (var scope = CreateScope(wrongUser))
        {
            var result = await scope.ServiceProvider
                .GetRequiredService<OpenLoopsTaskApplication>()
                .ConfirmAsync(
                    wrongUser,
                    proposal.ProposalId,
                    proposal.Version,
                    "wrong-user-confirm");
            Assert.AreEqual(ProposalTransitionOutcome.Denied, result.Outcome);
        }

        await using (var scope = CreateScope(otherPrincipal))
        {
            var result = await scope.ServiceProvider
                .GetRequiredService<OpenLoopsTaskApplication>()
                .ConfirmAsync(
                    otherPrincipal,
                    proposal.ProposalId,
                    proposal.Version,
                    "wrong-principal-confirm");
            Assert.AreEqual(ProposalTransitionOutcome.Denied, result.Outcome);
        }

        var wrongPurpose = context with { Purpose = "task.export" };
        await using (var scope = CreateScope(wrongPurpose))
        {
            await Assert.ThrowsExactlyAsync<IdentityAccessDeniedException>(
                () => scope.ServiceProvider
                    .GetRequiredService<OpenLoopsTaskApplication>()
                    .ConfirmAsync(
                        wrongPurpose,
                        proposal.ProposalId,
                        proposal.Version,
                        "wrong-purpose-confirm"));
        }

        await using (var scope = CreateScope(context))
        {
            var database = scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
            var orphan = ProposalRecord.FromDomain(
                proposal with
                {
                    ProposalId = Guid.CreateVersion7(),
                    ActorId = otherTenant.Context.PrincipalId.Value,
                    Source = proposal.Source with
                    {
                        ActorId = otherTenant.Context.PrincipalId.Value,
                    },
                },
                context.AppUserId);
            database.Proposals.Add(orphan);
            await Assert.ThrowsExactlyAsync<DbUpdateException>(() => database.SaveChangesAsync());
        }
    }

    [TestMethod]
    public async Task BootstrapIsAtomicSingleUseAndPersistsPasskeyAndHashedRecoveryCodes()
    {
        BootstrapIdentityResult created;
        byte[] credentialId = [1, 2, 3, 4, 5, 6, 7, 8];
        var reservedCredentialUserId = Guid.CreateVersion7();
        await using (var scope = services.CreateAsyncScope())
        {
            var operations = scope.ServiceProvider.GetRequiredService<LocalIdentityOperations>();
            created = await operations.CompleteBootstrapAsync(
                CreateSecureRequest(),
                bootstrapToken,
                "Personal workspace",
                "Local owner",
                reservedCredentialUserId,
                CreatePasskey(credentialId),
                CancellationToken.None);
        }

        await using (var scope = services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
            Assert.ContainsSingle(await database.Tenants.IgnoreQueryFilters().ToArrayAsync());
            Assert.ContainsSingle(await database.Memberships.IgnoreQueryFilters().ToArrayAsync());
            Assert.ContainsSingle(await database.IdentityBootstrapStates.ToArrayAsync());
            var storedCodes = await database.IdentityRecoveryCodes.ToArrayAsync();
            Assert.AreEqual(8, storedCodes.Length);
            foreach (var code in storedCodes)
            {
                Assert.AreEqual(32, code.LookupHash.Length);
                Assert.AreEqual(16, code.Salt.Length);
                Assert.AreEqual(32, code.VerificationHash.Length);
            }
            Assert.IsFalse(created.RecoveryCodes.Any(plaintext => storedCodes.Any(code =>
                    Convert.ToBase64String(code.LookupHash) == plaintext
                    || Convert.ToBase64String(code.VerificationHash) == plaintext)));

            var users = scope.ServiceProvider.GetRequiredService<UserManager<AspNetIdentityUser>>();
            var persisted = Assert.ContainsSingle(
                await users.Users.Where(user => user.Id == created.User.Id).ToArrayAsync());
            Assert.AreEqual(reservedCredentialUserId, persisted.Id);
            var passkey = Assert.ContainsSingle(await users.GetPasskeysAsync(persisted));
            CollectionAssert.AreEqual(credentialId, passkey.CredentialId);
            Assert.AreEqual(
                "Local owner",
                await scope.ServiceProvider
                    .GetRequiredService<IAppUserDisplayNameResolver>()
                    .ResolveAsync(persisted));

            var operations = scope.ServiceProvider.GetRequiredService<LocalIdentityOperations>();
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => operations.CompleteBootstrapAsync(
                    CreateSecureRequest(),
                    bootstrapToken,
                    "Replay",
                    "Replay",
                    Guid.CreateVersion7(),
                    CreatePasskey([9, 9, 9]),
                    CancellationToken.None));
        }
    }

    [TestMethod]
    public async Task ConcurrentBootstrapAllowsExactlyOneCommit()
    {
        async Task<bool> AttemptAsync(byte discriminator)
        {
            await using var scope = services.CreateAsyncScope();
            try
            {
                await scope.ServiceProvider.GetRequiredService<LocalIdentityOperations>()
                    .CompleteBootstrapAsync(
                        CreateSecureRequest(),
                        bootstrapToken,
                        $"Workspace {discriminator}",
                        $"Owner {discriminator}",
                        Guid.CreateVersion7(),
                        CreatePasskey([discriminator, 1, 2, 3]),
                        CancellationToken.None);
                return true;
            }
            catch (Exception exception) when (
                exception is InvalidOperationException
                    or DbUpdateException
                    or Npgsql.PostgresException)
            {
                return false;
            }
        }

        var outcomes = await Task.WhenAll(AttemptAsync(1), AttemptAsync(2));

        Assert.AreEqual(1, outcomes.Count(outcome => outcome));
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
        Assert.ContainsSingle(await database.IdentityBootstrapStates.ToArrayAsync());
        Assert.ContainsSingle(await database.Tenants.IgnoreQueryFilters().ToArrayAsync());
        Assert.ContainsSingle(await database.Memberships.IgnoreQueryFilters().ToArrayAsync());
    }

    [TestMethod]
    public async Task RecoveryRotatesCodesReplacesPasskeysAndInvalidatesSecurityStamp()
    {
        byte[] initialCredential = [10, 11, 12, 13];
        BootstrapIdentityResult bootstrap;
        await using (var scope = services.CreateAsyncScope())
        {
            bootstrap = await scope.ServiceProvider
                .GetRequiredService<LocalIdentityOperations>()
                .CompleteBootstrapAsync(
                    CreateSecureRequest(),
                    bootstrapToken,
                    "Recovery workspace",
                    "Recovery owner",
                    Guid.CreateVersion7(),
                    CreatePasskey(initialCredential),
                    CancellationToken.None);
        }

        await using var recoveryScope = services.CreateAsyncScope();
        var operations =
            recoveryScope.ServiceProvider.GetRequiredService<LocalIdentityOperations>();
        var users = recoveryScope.ServiceProvider
            .GetRequiredService<UserManager<AspNetIdentityUser>>();
        var before = await users.FindByIdAsync(bootstrap.User.Id.ToString("D"));
        Assert.IsNotNull(before);
        var oldStamp = before.SecurityStamp;
        var start = await operations.BeginRecoveryAsync(
            bootstrap.RecoveryCodes[0],
            CancellationToken.None);
        Assert.IsNotNull(start);
        byte[] replacementCredential = [20, 21, 22, 23];

        var recovered = await operations.CompleteRecoveryAsync(
            start,
            CreatePasskey(replacementCredential),
            CancellationToken.None);

        Assert.AreEqual(8, recovered.RecoveryCodes.Count);
        var after = await users.FindByIdAsync(bootstrap.User.Id.ToString("D"));
        Assert.IsNotNull(after);
        Assert.AreNotEqual(oldStamp, after.SecurityStamp);
        var passkey = Assert.ContainsSingle(await users.GetPasskeysAsync(after));
        CollectionAssert.AreEqual(replacementCredential, passkey.CredentialId);
        Assert.IsNull(await operations.BeginRecoveryAsync(
            bootstrap.RecoveryCodes[0],
            CancellationToken.None));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => operations.CompleteRecoveryAsync(
                start,
                CreatePasskey([30, 31, 32]),
                CancellationToken.None));
    }

    [TestMethod]
    public async Task PasskeyLimitAndLastAuthenticationPathFailClosed()
    {
        BootstrapIdentityResult bootstrap;
        await using var scope = services.CreateAsyncScope();
        var operations = scope.ServiceProvider.GetRequiredService<LocalIdentityOperations>();
        bootstrap = await operations.CompleteBootstrapAsync(
            CreateSecureRequest(),
            bootstrapToken,
            "Limits workspace",
            "Limits owner",
            Guid.CreateVersion7(),
            CreatePasskey([40, 41, 42]),
            CancellationToken.None);
        await operations.RegisterPasskeyAsync(
            bootstrap.User,
            CreatePasskey([43, 44, 45]),
            "Backup one",
            CancellationToken.None);
        await operations.RegisterPasskeyAsync(
            bootstrap.User,
            CreatePasskey([46, 47, 48]),
            "Backup two",
            CancellationToken.None);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => operations.RegisterPasskeyAsync(
                bootstrap.User,
                CreatePasskey([49, 50, 51]),
                "Over limit",
                CancellationToken.None));

        var users = scope.ServiceProvider.GetRequiredService<UserManager<AspNetIdentityUser>>();
        var passkeys = await users.GetPasskeysAsync(bootstrap.User);
        await operations.RevokePasskeyAsync(
            bootstrap.User,
            passkeys[0].CredentialId,
            CancellationToken.None);
        await operations.RevokePasskeyAsync(
            bootstrap.User,
            passkeys[1].CredentialId,
            CancellationToken.None);
        var database = scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
        var now = DateTimeOffset.UtcNow;
        foreach (var code in await database.IdentityRecoveryCodes
                     .Where(code => code.ConsumedAt == null)
                     .ToArrayAsync())
        {
            code.Consume(now);
        }

        await database.SaveChangesAsync(CancellationToken.None);
        var remaining = Assert.ContainsSingle(await users.GetPasskeysAsync(bootstrap.User));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => operations.RevokePasskeyAsync(
                bootstrap.User,
                remaining.CredentialId,
                CancellationToken.None));
    }

    [TestMethod]
    public async Task ConcurrentDistinctRegistrationsSerializeToPasskeyLimit()
    {
        BootstrapIdentityResult bootstrap;
        await using (var scope = services.CreateAsyncScope())
        {
            bootstrap = await scope.ServiceProvider
                .GetRequiredService<LocalIdentityOperations>()
                .CompleteBootstrapAsync(
                    CreateSecureRequest(),
                    bootstrapToken,
                    "Concurrent registration",
                    "Concurrent owner",
                    Guid.CreateVersion7(),
                    CreatePasskey([60, 61, 62]),
                    CancellationToken.None);
        }

        var ready = 0;
        var allUsersLoaded = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<bool> RegisterAsync(byte discriminator)
        {
            await using var scope = services.CreateAsyncScope();
            var users = scope.ServiceProvider
                .GetRequiredService<UserManager<AspNetIdentityUser>>();
            var user = await users.FindByIdAsync(bootstrap.User.Id.ToString("D"));
            Assert.IsNotNull(user);
            if (Interlocked.Increment(ref ready) == 3)
            {
                allUsersLoaded.SetResult();
            }

            await allUsersLoaded.Task;
            try
            {
                await scope.ServiceProvider
                    .GetRequiredService<LocalIdentityOperations>()
                    .RegisterPasskeyAsync(
                        user,
                        CreatePasskey([discriminator, 70, 71]),
                        $"Device {discriminator}",
                        CancellationToken.None);
                return true;
            }
            catch (Exception exception) when (
                exception is InvalidOperationException
                    or DbUpdateException
                    or Npgsql.PostgresException)
            {
                return false;
            }
        }

        var outcomes = await Task.WhenAll(
            RegisterAsync(1),
            RegisterAsync(2),
            RegisterAsync(3));

        Assert.AreEqual(2, outcomes.Count(outcome => outcome));
        await using var verificationScope = services.CreateAsyncScope();
        var verificationUsers = verificationScope.ServiceProvider
            .GetRequiredService<UserManager<AspNetIdentityUser>>();
        var persisted = await verificationUsers.FindByIdAsync(
            bootstrap.User.Id.ToString("D"));
        Assert.IsNotNull(persisted);
        var passkeys = await verificationUsers.GetPasskeysAsync(persisted);
        Assert.AreEqual(3, passkeys.Count);
        Assert.IsTrue(passkeys.Any(
            passkey => passkey.CredentialId.SequenceEqual(new byte[] { 60, 61, 62 })));
        Assert.AreEqual(
            2,
            passkeys.Count(passkey =>
                passkey.CredentialId.Length == 3
                && passkey.CredentialId[1] == 70
                && passkey.CredentialId[2] == 71));
    }

    [TestMethod]
    public async Task ConcurrentDuplicatePasskeyRegistrationFailsClosed()
    {
        BootstrapIdentityResult bootstrap;
        await using (var scope = services.CreateAsyncScope())
        {
            bootstrap = await scope.ServiceProvider
                .GetRequiredService<LocalIdentityOperations>()
                .CompleteBootstrapAsync(
                    CreateSecureRequest(),
                    bootstrapToken,
                    "Concurrent duplicate",
                    "Concurrent owner",
                    Guid.CreateVersion7(),
                    CreatePasskey([72, 73, 74]),
                    CancellationToken.None);
        }

        var ready = 0;
        var bothUsersLoaded = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        byte[] duplicateCredentialId = [75, 76, 77];

        async Task<bool> RegisterAsync(string deviceName)
        {
            await using var scope = services.CreateAsyncScope();
            var users = scope.ServiceProvider
                .GetRequiredService<UserManager<AspNetIdentityUser>>();
            var user = await users.FindByIdAsync(bootstrap.User.Id.ToString("D"));
            Assert.IsNotNull(user);
            if (Interlocked.Increment(ref ready) == 2)
            {
                bothUsersLoaded.SetResult();
            }

            await bothUsersLoaded.Task;
            try
            {
                await scope.ServiceProvider
                    .GetRequiredService<LocalIdentityOperations>()
                    .RegisterPasskeyAsync(
                        user,
                        CreatePasskey(duplicateCredentialId),
                        deviceName,
                        CancellationToken.None);
                return true;
            }
            catch (Exception exception) when (
                exception is InvalidOperationException
                    or DbUpdateException
                    or Npgsql.PostgresException)
            {
                return false;
            }
        }

        var outcomes = await Task.WhenAll(
            RegisterAsync("Duplicate one"),
            RegisterAsync("Duplicate two"));

        Assert.AreEqual(1, outcomes.Count(outcome => outcome));
        await using var verificationScope = services.CreateAsyncScope();
        var verificationUsers = verificationScope.ServiceProvider
            .GetRequiredService<UserManager<AspNetIdentityUser>>();
        var persisted = await verificationUsers.FindByIdAsync(
            bootstrap.User.Id.ToString("D"));
        Assert.IsNotNull(persisted);
        var passkeys = await verificationUsers.GetPasskeysAsync(persisted);
        Assert.AreEqual(2, passkeys.Count);
        Assert.AreEqual(
            1,
            passkeys.Count(passkey => passkey.CredentialId.SequenceEqual(duplicateCredentialId)));
    }

    [TestMethod]
    public async Task ConcurrentRevocationPreservesOneAuthenticationPath()
    {
        BootstrapIdentityResult bootstrap;
        byte[][] credentialIds;
        await using (var scope = services.CreateAsyncScope())
        {
            var operations =
                scope.ServiceProvider.GetRequiredService<LocalIdentityOperations>();
            bootstrap = await operations.CompleteBootstrapAsync(
                CreateSecureRequest(),
                bootstrapToken,
                "Concurrent revocation",
                "Concurrent owner",
                Guid.CreateVersion7(),
                CreatePasskey([80, 81, 82]),
                CancellationToken.None);
            await operations.RegisterPasskeyAsync(
                bootstrap.User,
                CreatePasskey([83, 84, 85]),
                "Second device",
                CancellationToken.None);
            var database =
                scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
            foreach (var code in await database.IdentityRecoveryCodes
                         .Where(code => code.ConsumedAt == null)
                         .ToArrayAsync())
            {
                code.Consume(DateTimeOffset.UtcNow);
            }

            await database.SaveChangesAsync();
            var users = scope.ServiceProvider
                .GetRequiredService<UserManager<AspNetIdentityUser>>();
            credentialIds = (await users.GetPasskeysAsync(bootstrap.User))
                .Select(passkey => passkey.CredentialId)
                .ToArray();
        }

        async Task<bool> RevokeAsync(byte[] credentialId)
        {
            await using var scope = services.CreateAsyncScope();
            var users = scope.ServiceProvider
                .GetRequiredService<UserManager<AspNetIdentityUser>>();
            var user = await users.FindByIdAsync(bootstrap.User.Id.ToString("D"));
            Assert.IsNotNull(user);
            try
            {
                await scope.ServiceProvider
                    .GetRequiredService<LocalIdentityOperations>()
                    .RevokePasskeyAsync(
                        user,
                        credentialId,
                        CancellationToken.None);
                return true;
            }
            catch (Exception exception) when (
                exception is InvalidOperationException
                    or DbUpdateException
                    or Npgsql.PostgresException)
            {
                return false;
            }
        }

        var outcomes = await Task.WhenAll(
            RevokeAsync(credentialIds[0]),
            RevokeAsync(credentialIds[1]));

        Assert.AreEqual(1, outcomes.Count(outcome => outcome));
        await using var verificationScope = services.CreateAsyncScope();
        var verificationUsers = verificationScope.ServiceProvider
            .GetRequiredService<UserManager<AspNetIdentityUser>>();
        var persisted = await verificationUsers.FindByIdAsync(
            bootstrap.User.Id.ToString("D"));
        Assert.IsNotNull(persisted);
        Assert.ContainsSingle(await verificationUsers.GetPasskeysAsync(persisted));
    }

    [TestMethod]
    public async Task RecentAuthenticationGrantIsConsumedExactlyOnce()
    {
        BootstrapIdentityResult bootstrap;
        var nonceHash = System.Security.Cryptography.SHA256.HashData(
            [1, 2, 3, 4, 5, 6, 7, 8]);
        var now = DateTimeOffset.UtcNow;
        await using (var scope = services.CreateAsyncScope())
        {
            bootstrap = await scope.ServiceProvider
                .GetRequiredService<LocalIdentityOperations>()
                .CompleteBootstrapAsync(
                    CreateSecureRequest(),
                    bootstrapToken,
                    "Recent auth workspace",
                    "Recent auth owner",
                    Guid.CreateVersion7(),
                    CreatePasskey([90, 91, 92]),
                    CancellationToken.None);
            await scope.ServiceProvider
                .GetRequiredService<IRecentAuthenticationGrantStore>()
                .IssueAsync(
                    bootstrap.User.Id,
                    nonceHash,
                    now.AddMinutes(5));
        }

        async Task<bool> ConsumeAsync()
        {
            await using var scope = services.CreateAsyncScope();
            return await scope.ServiceProvider
                .GetRequiredService<IRecentAuthenticationGrantStore>()
                .TryConsumeAsync(
                    bootstrap.User.Id,
                    nonceHash,
                    now);
        }

        var outcomes = await Task.WhenAll(ConsumeAsync(), ConsumeAsync());

        Assert.AreEqual(1, outcomes.Count(consumed => consumed));
        await using var verificationScope = services.CreateAsyncScope();
        Assert.IsFalse(await verificationScope.ServiceProvider
            .GetRequiredService<IRecentAuthenticationGrantStore>()
            .IsValidAsync(
                bootstrap.User.Id,
                nonceHash,
                now));
        System.Security.Cryptography.CryptographicOperations.ZeroMemory(nonceHash);
    }

    private async Task<SeededIdentity> SeedTenantAsync(string normalizedName)
    {
        var context = new TenantPrincipalContext(
            TenantId.New(),
            AppUserId.New(),
            PrincipalId.New(),
            "integration-test");
        await using var scope = CreateScope(context);
        var database = scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
        database.AddRange(
            new Tenant(context.TenantId, normalizedName, normalizedName, "local"),
            new AppUser(context.AppUserId, normalizedName),
            new Principal(
                context.PrincipalId,
                context.TenantId,
                context.AppUserId,
                normalizedName),
            new Membership(
                MembershipId.New(),
                context.TenantId,
                context.AppUserId,
                context.PrincipalId,
                MembershipRole.Owner));
        await database.SaveChangesAsync();
        return new SeededIdentity(context);
    }

    private async Task AddContactAsync(SeededIdentity identity, string normalizedName)
    {
        await using var scope = CreateScope(identity.Context);
        var database = scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
        database.Contacts.Add(
            new Contact(
                ContactId.New(),
                identity.Context.TenantId,
                normalizedName,
                normalizedName));
        await database.SaveChangesAsync();
    }

    private async Task AddExternalIdentityAsync(
        SeededIdentity identity,
        string issuer,
        string subject)
    {
        await using var scope = CreateScope(identity.Context);
        var database = scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
        database.ExternalIdentities.Add(
            new ExternalIdentity(
                ExternalIdentityId.New(),
                identity.Context.AppUserId,
                issuer,
                subject));
        await database.SaveChangesAsync();
    }

    private async Task<TenantPrincipalContext> SeedAdditionalPrincipalAsync(
        SeededIdentity tenant,
        string displayName)
    {
        var context = new TenantPrincipalContext(
            tenant.Context.TenantId,
            AppUserId.New(),
            PrincipalId.New(),
            OpenLoopsPolicy.Purpose);
        await using var scope = CreateScope(tenant.Context);
        var database = scope.ServiceProvider.GetRequiredService<AndrejaIdentityDbContext>();
        database.AddRange(
            new AppUser(context.AppUserId, displayName),
            new Principal(
                context.PrincipalId,
                context.TenantId,
                context.AppUserId,
                displayName),
            new Membership(
                MembershipId.New(),
                context.TenantId,
                context.AppUserId,
                context.PrincipalId,
                MembershipRole.Member));
        await database.SaveChangesAsync();
        return context;
    }

    private AsyncServiceScope CreateScope(TenantPrincipalContext? context = null)
    {
        var scope = services.CreateAsyncScope();
        if (context is not null)
        {
            scope.ServiceProvider.GetRequiredService<ScopedTenantPrincipalContext>().Set(context);
        }

        return scope;
    }

    private async Task CreateDatabaseAsync(string targetDatabaseName)
    {
        var configured = new Npgsql.NpgsqlConnectionStringBuilder(adminConnectionString)
        {
            Database = "postgres",
        };
        await using var connection = new Npgsql.NpgsqlConnection(configured.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE \"{targetDatabaseName}\"";
        await command.ExecuteNonQueryAsync();
    }

    private async Task DropDatabaseAsync(string targetDatabaseName)
    {
        var configured = new Npgsql.NpgsqlConnectionStringBuilder(adminConnectionString)
        {
            Database = "postgres",
        };
        await using var connection = new Npgsql.NpgsqlConnection(configured.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP DATABASE IF EXISTS \"{targetDatabaseName}\" WITH (FORCE)";
        await command.ExecuteNonQueryAsync();
    }

    private ServiceProvider CreateProposalServiceProvider(
        IProposalConfirmationFaultInjector? faultInjector = null,
        TimeProvider? timeProvider = null,
        IProposalCreationFaultInjector? creationFaultInjector = null,
        IOpenLoopsTaskDeletionFaultInjector? deletionFaultInjector = null)
    {
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddOptions();
        collection.AddSingleton(timeProvider ?? TimeProvider.System);
        collection.AddAndrejaIdentityPostgreSql(connectionString);
        collection.AddAndrejaOpenLoopsPostgreSql();
        collection.AddSingleton<IRecurringTaskScheduler, IcalRecurringTaskScheduler>();
        collection.AddScoped<OpenLoopsTaskApplication>();
        if (faultInjector is not null || creationFaultInjector is not null)
        {
            collection.AddScoped<PostgreSqlProposalStore>(provider => new(
                provider.GetRequiredService<AndrejaIdentityDbContext>(),
                provider.GetRequiredService<ITenantPrincipalContextAccessor>(),
                faultInjector,
                creationFaultInjector));
        }
        if (deletionFaultInjector is not null)
        {
            collection.Replace(ServiceDescriptor.Scoped<IOpenLoopsTaskStore>(provider => new PostgreSqlOpenLoopsTaskStore(
                provider.GetRequiredService<AndrejaIdentityDbContext>(),
                provider.GetRequiredService<ITenantPrincipalContextAccessor>(),
                deletionFaultInjector)));
        }

        return collection.BuildServiceProvider(
            new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true,
            });
    }

    private sealed record SeededIdentity(TenantPrincipalContext Context);

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class ThrowAtCheckpoint(ProposalConfirmationCheckpoint target)
        : IProposalConfirmationFaultInjector
    {
        public ValueTask OnCheckpointAsync(
            ProposalConfirmationCheckpoint checkpoint,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (checkpoint == target)
            {
                throw new SimulatedProcessCrashException();
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class ThrowDbAtCreationCheckpoint(ProposalCreationCheckpoint target)
        : IProposalCreationFaultInjector
    {
        public ValueTask OnCheckpointAsync(
            ProposalCreationCheckpoint checkpoint,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (checkpoint == target)
            {
                throw new SimulatedDbException();
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class SimulatedDbException : DbException;

    private sealed class ThrowAtDeletionCheckpoint(
        OpenLoopsTaskDeletionCheckpoint target)
        : IOpenLoopsTaskDeletionFaultInjector
    {
        public ValueTask OnCheckpointAsync(
            OpenLoopsTaskDeletionCheckpoint checkpoint,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (checkpoint == target)
            {
                throw new SimulatedProcessCrashException();
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class SimulatedProcessCrashException : Exception;

    private static async Task AssertForeignKeyViolationAsync(
        string targetConnectionString,
        string expectedConstraint,
        string sql,
        Action<Npgsql.NpgsqlCommand> addParameters)
    {
        await using var connection = new Npgsql.NpgsqlConnection(targetConnectionString);
        await connection.OpenAsync();
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        addParameters(command);
        var exception = await Assert.ThrowsExactlyAsync<Npgsql.PostgresException>(
            async () => await command.ExecuteNonQueryAsync());
        Assert.AreEqual("23503", exception.SqlState);
        Assert.AreEqual(expectedConstraint, exception.ConstraintName);
    }

    private static HttpRequest CreateSecureRequest()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost");
        context.Request.Headers.Origin = "https://localhost";
        return context.Request;
    }

    private static DefaultHttpContext CreateSecureContext(IServiceProvider services)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = services,
        };
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost");
        context.Request.Headers.Origin = "https://localhost";
        return context;
    }

    private static string SerializeDotNet10PasskeyData(
        byte[] publicKey,
        DateTimeOffset createdAt) =>
        JsonSerializer.Serialize(
            new
            {
                AttestationObject = PriorAttestationObject,
                ClientDataJson = PriorClientDataJson,
                CreatedAt = createdAt,
                IsBackedUp = false,
                IsBackupEligible = false,
                IsUserVerified = true,
                Name = "Prior schema passkey",
                PublicKey = publicKey,
                SignCount = 0,
                Transports = PriorTransports,
            });

    private static string CreatePasskeyAssertionJson(
        string requestOptionsJson,
        ECDsa key,
        byte[] credentialId,
        string userHandle)
    {
        using var options = JsonDocument.Parse(requestOptionsJson);
        var challenge = options.RootElement.GetProperty("challenge").GetString()
            ?? throw new InvalidOperationException("The passkey challenge is required.");
        var clientData = JsonSerializer.SerializeToUtf8Bytes(new
        {
            type = "webauthn.get",
            challenge,
            origin = "https://localhost",
            crossOrigin = false,
        });
        var authenticatorData = CreateAuthenticatorData();
        var signedData = new byte[authenticatorData.Length + 32];
        authenticatorData.CopyTo(signedData, 0);
        SHA256.HashData(clientData).CopyTo(signedData, authenticatorData.Length);
        var signature = key.SignData(
            signedData,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);
        return JsonSerializer.Serialize(new
        {
            id = WebEncoders.Base64UrlEncode(credentialId),
            rawId = WebEncoders.Base64UrlEncode(credentialId),
            type = "public-key",
            clientExtensionResults = new { },
            response = new
            {
                clientDataJSON = WebEncoders.Base64UrlEncode(clientData),
                authenticatorData = WebEncoders.Base64UrlEncode(authenticatorData),
                signature = WebEncoders.Base64UrlEncode(signature),
                userHandle = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(userHandle)),
            },
        });
    }

    private static byte[] EncodeCosePublicKey(ECDsa key)
    {
        var parameters = key.ExportParameters(includePrivateParameters: false);
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(5);
        writer.WriteInt32(1);
        writer.WriteInt32(2);
        writer.WriteInt32(3);
        writer.WriteInt32(-7);
        writer.WriteInt32(-1);
        writer.WriteInt32(1);
        writer.WriteInt32(-2);
        writer.WriteByteString(parameters.Q.X!);
        writer.WriteInt32(-3);
        writer.WriteByteString(parameters.Q.Y!);
        writer.WriteEndMap();
        return writer.Encode();
    }

    private static byte[] CreateAuthenticatorData()
    {
        var result = new byte[37];
        SHA256.HashData(Encoding.UTF8.GetBytes("localhost")).CopyTo(result, 0);
        result[32] = 0x05;
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(33), 1);
        return result;
    }

    private static UserPasskeyInfo CreatePasskey(byte[] credentialId) =>
        new(
            credentialId,
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(77),
            DateTimeOffset.UtcNow,
            signCount: 0,
            transports: ["internal"],
            isUserVerified: true,
            isBackupEligible: false,
            isBackedUp: false,
            attestationObject: [1],
            clientDataJson: [2]);

    private static void MakeReadOnly(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        }
        else
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead);
        }
    }

    private static void DeleteReadOnlyFile(string path)
    {
        if (OperatingSystem.IsWindows() && File.Exists(path))
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }

        File.Delete(path);
    }
}

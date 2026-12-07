using Npgsql;
using Testcontainers.PostgreSql;

namespace Andreja.PostgreSqlIntegrationTests;

[TestClass]
public static class PostgreSqlTestDatabase
{
    internal const string ApprovedImage =
        "postgres:17.6-bookworm@sha256:f3bd19c606e442c3d7bdfa8002e03fe260a1023351e0ea4598032022b68dd6e3";

    private static PostgreSqlContainer? container;
    private static string? injectedConnectionString;
    private static string connectionString = string.Empty;

    [AssemblyInitialize]
    public static async Task InitializeAsync(TestContext _)
    {
        var configured = Environment.GetEnvironmentVariable("ANDREJA_TEST_POSTGRES");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            connectionString = ValidateConnectionString(configured);
            return;
        }

        var suffix = Guid.NewGuid().ToString("N")[..12];
        var password = Convert.ToBase64String(
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        container = new PostgreSqlBuilder(ApprovedImage)
            .WithDatabase($"andreja_test_{suffix}")
            .WithUsername("andreja_test")
            .WithPassword(password)
            .Build();
        try
        {
            await container.StartAsync();
            connectionString = ValidateConnectionString(container.GetConnectionString());
            injectedConnectionString = connectionString;
            Environment.SetEnvironmentVariable("ANDREJA_TEST_POSTGRES", connectionString);
        }
        catch (Exception exception) when (
            exception is NpgsqlException
                or TimeoutException
                or OperationCanceledException
                or InvalidOperationException
                or HttpRequestException)
        {
            await DisposeContainerAsync();
            throw new InvalidOperationException(
                "BLOCKED: ANDREJA_TEST_POSTGRES is unset and the pinned disposable PostgreSQL " +
                "Testcontainer could not start. Verify Docker is available or set an explicit " +
                "loopback andreja_test_* connection.",
                exception);
        }
    }

    [AssemblyCleanup]
    public static async Task CleanupAsync()
    {
        if (injectedConnectionString is not null)
        {
            if (string.Equals(
                    Environment.GetEnvironmentVariable("ANDREJA_TEST_POSTGRES"),
                    injectedConnectionString,
                    StringComparison.Ordinal))
            {
                Environment.SetEnvironmentVariable("ANDREJA_TEST_POSTGRES", value: null);
            }

            injectedConnectionString = null;
        }

        await DisposeContainerAsync();
        connectionString = string.Empty;
    }

    internal static string GetConnectionString()
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "The PostgreSQL integration test database fixture was not initialized.");
        }

        return connectionString;
    }

    internal static string ValidateConnectionString(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        NpgsqlConnectionStringBuilder configured;
        try
        {
            configured = new NpgsqlConnectionStringBuilder(value);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException(
                "ANDREJA_TEST_POSTGRES is not a valid PostgreSQL connection string.",
                exception);
        }

        if (!IsLoopbackHost(configured.Host))
        {
            throw new InvalidOperationException(
                "ANDREJA_TEST_POSTGRES must target an explicit loopback host.");
        }

        if (string.IsNullOrWhiteSpace(configured.Database)
            || !System.Text.RegularExpressions.Regex.IsMatch(
                configured.Database,
                @"\Aandreja_test_[a-z0-9_]+\z",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                TimeSpan.FromSeconds(1)))
        {
            throw new InvalidOperationException(
                "ANDREJA_TEST_POSTGRES must target a disposable database named " +
                "andreja_test_* using lowercase letters, digits, and underscores only.");
        }

        configured.IncludeErrorDetail = false;
        return configured.ConnectionString;
    }

    private static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)
            || host.Contains(',', StringComparison.Ordinal))
        {
            return false;
        }

        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return System.Net.IPAddress.TryParse(host, out var address)
            && System.Net.IPAddress.IsLoopback(address);
    }

    private static async Task DisposeContainerAsync()
    {
        var current = container;
        container = null;
        if (current is not null)
        {
            await current.DisposeAsync();
        }
    }
}

using Docker.DotNet;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Images;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Andreja.PostgreSqlIntegrationTests;

[TestClass]
public static class PostgreSqlTestDatabase
{
    internal const string ApprovedImage =
        "postgres:17.6-bookworm@sha256:f3bd19c606e442c3d7bdfa8002e03fe260a1023351e0ea4598032022b68dd6e3";
    internal const string ApprovedResourceReaperImage =
        "testcontainers/ryuk:0.14.0@sha256:7c1a8a9a47c780ed0f983770a662f80deb115d95cce3e2daa3d12115b8cd28f0";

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

        TestcontainersSettings.ResourceReaperEnabled = true;
        TestcontainersSettings.ResourceReaperImage =
            new DockerImage(ApprovedResourceReaperImage);
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var password = Convert.ToBase64String(
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var dockerEndpoint = SelectDockerEndpoint(
            Environment.GetEnvironmentVariable("DOCKER_HOST"),
            OperatingSystem.IsWindows());
        try
        {
            container = new PostgreSqlBuilder(ApprovedImage)
                .WithDockerEndpoint(dockerEndpoint)
                .WithDatabase($"andreja_test_{suffix}")
                .WithUsername("andreja_test")
                .WithPassword(password)
                .WithPortBinding(
                    PostgreSqlBuilder.PostgreSqlPort,
                    assignRandomHostPort: true)
                .WithCreateParameterModifier(parameters =>
                {
                    var publishedPort = $"{PostgreSqlBuilder.PostgreSqlPort}/tcp";
                    if (parameters.HostConfig?.PortBindings is null
                        || !parameters.HostConfig.PortBindings.TryGetValue(
                            publishedPort,
                            out var bindings)
                        || bindings is null
                        || bindings.Count == 0)
                    {
                        throw new InvalidOperationException(
                            "BLOCKED: Testcontainers did not configure the PostgreSQL " +
                            "published port binding.");
                    }

                    foreach (var binding in bindings)
                    {
                        binding.HostIP = "127.0.0.1";
                    }
                })
                .Build();
            await container.StartAsync();
            connectionString = ValidateConnectionString(container.GetConnectionString());
            injectedConnectionString = connectionString;
            Environment.SetEnvironmentVariable("ANDREJA_TEST_POSTGRES", connectionString);
        }
        catch (Exception exception) when (
            exception is NpgsqlException
                or DockerUnavailableException
                or DockerApiException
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

    internal static string SelectDockerEndpoint(string? configured, bool isWindows)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return isWindows
                ? "npipe://./pipe/docker_engine"
                : "unix:///var/run/docker.sock";
        }

        var endpoint = configured.Trim();
        if (isWindows)
        {
            if (string.Equals(
                    endpoint,
                    "npipe://./pipe/docker_engine",
                    StringComparison.OrdinalIgnoreCase))
            {
                return endpoint;
            }
        }
        else if (Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
                 && uri.Scheme.Equals("unix", StringComparison.OrdinalIgnoreCase)
                 && string.IsNullOrEmpty(uri.Host)
                 && uri.AbsolutePath.StartsWith('/', StringComparison.Ordinal)
                 && uri.AbsolutePath.Length > 1
                 && string.IsNullOrEmpty(uri.Query)
                 && string.IsNullOrEmpty(uri.Fragment))
        {
            return endpoint;
        }

        throw new InvalidOperationException(
            "BLOCKED: DOCKER_HOST must select an approved local Docker endpoint.");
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

[TestClass]
public sealed class PostgreSqlTestDatabaseSecurityTests
{
    [TestMethod]
    [DataRow("tcp://127.0.0.1:2375", true)]
    [DataRow("ssh://localhost/run/docker.sock", false)]
    [DataRow("unix://remote-host/run/docker.sock", false)]
    [DataRow("npipe://./pipe/other-engine", true)]
    public void SelectDockerEndpointRejectsNonApprovedEndpoint(
        string endpoint,
        bool isWindows)
    {
        Assert.ThrowsExactly<InvalidOperationException>(
            () => PostgreSqlTestDatabase.SelectDockerEndpoint(endpoint, isWindows));
    }

    [TestMethod]
    [DataRow(null, true, "npipe://./pipe/docker_engine")]
    [DataRow("npipe://./pipe/docker_engine", true, "npipe://./pipe/docker_engine")]
    [DataRow(null, false, "unix:///var/run/docker.sock")]
    [DataRow("unix:///var/run/docker.sock", false, "unix:///var/run/docker.sock")]
    [DataRow("unix:///run/user/1000/docker.sock", false, "unix:///run/user/1000/docker.sock")]
    public void SelectDockerEndpointAcceptsOnlyApprovedLocalEndpoints(
        string? endpoint,
        bool isWindows,
        string expected)
    {
        Assert.AreEqual(
            expected,
            PostgreSqlTestDatabase.SelectDockerEndpoint(endpoint, isWindows));
    }

    [TestMethod]
    [DataRow("Host=localhost;Database=andreja_test_local;Username=test")]
    [DataRow("Host=127.0.0.1;Database=andreja_test_local;Username=test")]
    [DataRow("Host=::1;Database=andreja_test_local;Username=test")]
    public void ValidateConnectionStringAcceptsLoopbackDisposableDatabase(string connectionString)
    {
        var validated = PostgreSqlTestDatabase.ValidateConnectionString(connectionString);

        var parsed = new NpgsqlConnectionStringBuilder(validated);
        Assert.IsTrue(
            parsed.Host == "localhost"
            || System.Net.IPAddress.TryParse(parsed.Host, out var address)
                && System.Net.IPAddress.IsLoopback(address));
        Assert.AreEqual("andreja_test_local", parsed.Database);
        Assert.IsFalse(parsed.IncludeErrorDetail);
    }

    [TestMethod]
    [DataRow("Host=database.example.test;Database=andreja_test_local;Username=test")]
    [DataRow("Host=127.0.0.1,10.0.0.2;Database=andreja_test_local;Username=test")]
    [DataRow("Host=127.0.0.1;Database=andreja;Username=test")]
    [DataRow("Host=127.0.0.1;Database=andreja_test_UPPER;Username=test")]
    [DataRow("Host=127.0.0.1;Database=andreja_test_")]
    [DataRow("not-a-connection-string")]
    public void ValidateConnectionStringRejectsUnsafeOrNonDisposableTarget(
        string connectionString)
    {
        Assert.ThrowsExactly<InvalidOperationException>(
            () => PostgreSqlTestDatabase.ValidateConnectionString(connectionString));
    }
}

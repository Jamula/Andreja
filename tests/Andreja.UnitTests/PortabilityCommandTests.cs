extern alias PortabilityCli;

using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using PortabilityCommand = PortabilityCli::PortabilityCommand;

namespace Andreja.UnitTests;

[TestClass]
public sealed class PortabilityCommandTests
{
    [TestMethod]
    [DynamicData(nameof(InfrastructureFailures))]
    public void InfrastructureFailuresUseFixedContentMinimizedMessages(
        Exception exception,
        string expected)
    {
        var message = PortabilityCommand.GetFailureMessage(exception);

        Assert.AreEqual(expected, message);
        Assert.DoesNotContain("CANARY-SENSITIVE", message, StringComparison.Ordinal);
    }

    public static IEnumerable<(Exception exception, string expected)> InfrastructureFailures =>
    [
        (
            new IOException("CANARY-SENSITIVE path"),
            "Portability operation failed: file access failed."),
        (
            new NpgsqlException("CANARY-SENSITIVE database detail"),
            "Portability operation failed: database access failed."),
        (
            new UnauthorizedAccessException("CANARY-SENSITIVE acl"),
            "Portability operation failed: file access failed."),
        (
            new TimeoutException("CANARY-SENSITIVE lock"),
            "Portability operation failed: the import lock timed out."),
        (
            new InvalidDataException("CANARY-SENSITIVE archive"),
            "Portability operation rejected: archive validation failed."),
        (
            new JsonException("CANARY-SENSITIVE json"),
            "Portability operation rejected: archive validation failed."),
        (
            new ArgumentException("CANARY-SENSITIVE argument"),
            "Portability operation rejected: command arguments are invalid."),
        (
            new FormatException("CANARY-SENSITIVE format"),
            "Portability operation rejected: command arguments are invalid."),
        (
            new InvalidOperationException("CANARY-SENSITIVE precondition"),
            "Portability operation rejected: operation preconditions were not met."),
    ];

    [TestMethod]
    public void UnexpectedFailuresAreNotRewritten()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => PortabilityCommand.GetFailureMessage(new NotSupportedException("CANARY-SENSITIVE")));
    }

    [TestMethod]
    public async Task UsageExitsBeforeReadingSecrets()
    {
        Assert.AreEqual(2, await PortabilityCommand.RunAsync([]));
        Assert.AreEqual(0, await PortabilityCommand.RunAsync(["--help"]));
        Assert.AreEqual(0, await PortabilityCommand.RunAsync(["-h"]));
    }

    [TestMethod]
    public async Task MalformedOptionsAreRejectedBeforeEnvironmentAccess()
    {
        Assert.AreEqual(1, await PortabilityCommand.RunAsync(["export", "--not-supported"]));
        Assert.AreEqual(1, await PortabilityCommand.RunAsync(["export", "--tenant"]));
        Assert.AreEqual(1, await PortabilityCommand.RunAsync(["export", "--tenant", "a", "--tenant", "b"]));
        Assert.AreEqual(1, await PortabilityCommand.RunAsync(["export", "tenant"]));
    }

    [TestMethod]
    public async Task MissingOrInvalidSecretsAreRejectedWithoutOpeningADatabase()
    {
        var connection = NewEnvironmentName();
        var key = NewEnvironmentName();
        try
        {
            Assert.AreEqual(
                1,
                await PortabilityCommand.RunAsync(["export", "--connection-env", connection, "--key-env", key]));

            Environment.SetEnvironmentVariable(connection, "Host=127.0.0.1;Database=unused");
            Assert.AreEqual(
                1,
                await PortabilityCommand.RunAsync(["export", "--connection-env", connection, "--key-env", key]));

            Environment.SetEnvironmentVariable(key, "not base64");
            Assert.AreEqual(
                1,
                await PortabilityCommand.RunAsync(["export", "--connection-env", connection, "--key-env", key]));

            Environment.SetEnvironmentVariable(key, Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)));
            Assert.AreEqual(
                1,
                await PortabilityCommand.RunAsync(["export", "--connection-env", connection, "--key-env", key]));
        }
        finally
        {
            Environment.SetEnvironmentVariable(connection, null);
            Environment.SetEnvironmentVariable(key, null);
        }
    }

    [TestMethod]
    public async Task InvalidCommandsStopBeforeDatabaseAccess()
    {
        var connection = NewEnvironmentName();
        var key = NewEnvironmentName();
        Environment.SetEnvironmentVariable(connection, "Host=127.0.0.1;Database=unused");
        Environment.SetEnvironmentVariable(key, Convert.ToBase64String(new byte[32]));
        var missingArchive = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing.archive");
        try
        {
            Assert.AreEqual(
                1,
                await PortabilityCommand.RunAsync(["frob", "--connection-env", connection, "--key-env", key]));
            Assert.AreEqual(
                1,
                await PortabilityCommand.RunAsync(["export", "--connection-env", connection, "--key-env", key]));
            Assert.AreEqual(
                1,
                await PortabilityCommand.RunAsync(
                    ["import", "--archive", missingArchive, "--dry-run", "--commit", "--connection-env", connection, "--key-env", key]));
            Assert.AreEqual(
                1,
                await PortabilityCommand.RunAsync(
                    ["import", "--archive", missingArchive, "--connection-env", connection, "--key-env", key]));
            Assert.AreEqual(
                1,
                await PortabilityCommand.RunAsync(
                    ["import", "--archive", missingArchive, "--commit", "--connection-env", connection, "--key-env", key]));
            Assert.AreEqual(
                1,
                await PortabilityCommand.RunAsync(
                    ["import", "--archive", missingArchive, "--dry-run", "--connection-env", connection, "--key-env", key]));
        }
        finally
        {
            Environment.SetEnvironmentVariable(connection, null);
            Environment.SetEnvironmentVariable(key, null);
        }
    }

    private static string NewEnvironmentName() =>
        "ANDREJA_PORTABILITY_TEST_" + Guid.NewGuid().ToString("N");
}

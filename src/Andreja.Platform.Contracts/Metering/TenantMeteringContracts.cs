using System.Text.Json.Serialization;

namespace Andreja.Platform.Contracts.Metering;

public static class TenantMeteringContract
{
    public const string Version = "1.0";
    public const string ProcessLocalEvidenceClass = "process-local-comparison-only";

    public static bool IsUsableDimension(TenantMeteringDimension dimension) =>
        dimension != TenantMeteringDimension.Invalid && Enum.IsDefined(dimension);
}

public readonly record struct MeteringTenantId(Guid Value);

[JsonConverter(typeof(JsonStringEnumConverter<TenantMeteringDimension>))]
public enum TenantMeteringDimension
{
    Invalid = 0,
    ComputeMilliseconds = 1,
    StorageByteDays = 2,
    ModelInputTokens = 3,
    ModelOutputTokens = 4,
    EgressBytes = 5,
    QueueOperations = 6,
    NotificationOperations = 7,
}

public sealed record TenantUsageReading(
    MeteringTenantId TenantId,
    TenantMeteringDimension Dimension,
    long Units);

public sealed record ProcessLocalTenantUsageSnapshot(
    string ContractVersion,
    string EvidenceClass,
    DateTimeOffset WindowStartedAtUtc,
    DateTimeOffset CapturedAtUtc,
    IReadOnlyList<TenantUsageReading> Readings);

public sealed record InvoiceUsageLine(
    string InvoiceLineReference,
    TenantMeteringDimension Dimension,
    DateTimeOffset WindowStartedAtUtc,
    DateTimeOffset WindowEndedAtUtc,
    long BilledUnits,
    decimal Amount,
    string CurrencyCode);

[JsonConverter(typeof(JsonStringEnumConverter<ProcessLocalMeterInvoiceComparisonOutcome>))]
public enum ProcessLocalMeterInvoiceComparisonOutcome
{
    Invalid = 0,
    Matched = 1,
    ProcessLocalUnitsHigher = 2,
    InvoiceUnitsHigher = 3,
    MissingInvoiceLine = 4,
    InvoiceWithoutMeteredUsage = 5,
}

public sealed record ProcessLocalMeterInvoiceComparison(
    string ContractVersion,
    string EvidenceClass,
    TenantMeteringDimension Dimension,
    DateTimeOffset WindowStartedAtUtc,
    DateTimeOffset WindowEndedAtUtc,
    long ProcessLocalUnits,
    long InvoiceUnits,
    decimal InvoiceAmount,
    string? CurrencyCode,
    IReadOnlyList<string> InvoiceLineReferences,
    ProcessLocalMeterInvoiceComparisonOutcome Outcome);

public interface ITenantUsageMetricSink
{
    /// <summary>
    /// Publishes one aggregate measurement. Publication failures are returned rather
    /// than thrown so committed local usage can be distinguished from record failures.
    /// </summary>
    TenantUsagePublicationResult RecordUnits(
        TenantMeteringDimension dimension,
        long units);
}

public readonly record struct TenantUsagePublicationResult(
    bool IsSuccessful,
    Exception? PublicationFailure)
{
    public static TenantUsagePublicationResult Success { get; } = new(true, null);

    public static TenantUsagePublicationResult Failed(Exception publicationFailure)
    {
        ArgumentNullException.ThrowIfNull(publicationFailure);
        return new(false, publicationFailure);
    }
}

public sealed class NullTenantUsageMetricSink : ITenantUsageMetricSink
{
    public static NullTenantUsageMetricSink Instance { get; } = new();

    private NullTenantUsageMetricSink()
    {
    }

    public TenantUsagePublicationResult RecordUnits(
        TenantMeteringDimension dimension,
        long units) => TenantUsagePublicationResult.Success;
}

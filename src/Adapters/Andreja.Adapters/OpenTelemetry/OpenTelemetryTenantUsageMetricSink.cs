using System.Diagnostics.CodeAnalysis;
using Andreja.Platform.Contracts.Metering;

namespace Andreja.Adapters.OpenTelemetry;

public sealed class OpenTelemetryTenantUsageMetricSink : ITenantUsageMetricSink
{
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Meter listeners execute synchronously inside Counter.Add and may throw arbitrary user exceptions. The adapter must convert non-fatal listener failures into the explicit publication result contract.")]
    public TenantUsagePublicationResult RecordUnits(
        TenantMeteringDimension dimension,
        long units)
    {
        if (!TenantMeteringContract.IsUsableDimension(dimension))
        {
            throw new ArgumentOutOfRangeException(nameof(dimension), dimension, "Unknown metering dimension.");
        }
        if (units <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(units), units, "Units must be positive.");
        }

        try
        {
            AndrejaTelemetry.TenantUsageUnits.Add(
                units,
                new KeyValuePair<string, object?>(
                    "andreja.meter.dimension",
                    DimensionTag(dimension)));
            return TenantUsagePublicationResult.Success;
        }
        catch (Exception publicationFailure) when (!IsFatal(publicationFailure))
        {
            return TenantUsagePublicationResult.Failed(publicationFailure);
        }
    }

    private static bool IsFatal(Exception failure) =>
        failure is OutOfMemoryException or StackOverflowException or AccessViolationException;

    private static string DimensionTag(TenantMeteringDimension dimension) =>
        dimension switch
        {
            TenantMeteringDimension.ComputeMilliseconds => "compute-milliseconds",
            TenantMeteringDimension.StorageByteDays => "storage-byte-days",
            TenantMeteringDimension.ModelInputTokens => "model-input-tokens",
            TenantMeteringDimension.ModelOutputTokens => "model-output-tokens",
            TenantMeteringDimension.EgressBytes => "egress-bytes",
            TenantMeteringDimension.QueueOperations => "queue-operations",
            TenantMeteringDimension.NotificationOperations => "notification-operations",
            _ => throw new ArgumentOutOfRangeException(nameof(dimension), dimension, null),
        };
}

using Andreja.Platform.Contracts.Metering;

namespace Andreja.Adapters.OpenTelemetry;

public sealed class OpenTelemetryTenantUsageMetricSink : ITenantUsageMetricSink
{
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

        AndrejaTelemetry.TenantUsageUnits.Add(
            units,
            new KeyValuePair<string, object?>(
                "andreja.meter.dimension",
                DimensionTag(dimension)));
        return TenantUsagePublicationResult.Success;
    }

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

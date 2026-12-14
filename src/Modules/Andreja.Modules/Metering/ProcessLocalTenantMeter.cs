using Andreja.Platform.Contracts.Metering;

namespace Andreja.Modules.Metering;

public sealed class ProcessLocalTenantMeter
{
    private readonly object gate = new();
    private readonly TimeProvider timeProvider;
    private readonly ITenantUsageMetricSink metricSink;
    private readonly Dictionary<(MeteringTenantId TenantId, TenantMeteringDimension Dimension), long>
        totals = [];
    private readonly DateTimeOffset windowStartedAtUtc;

    public ProcessLocalTenantMeter(
        TimeProvider? timeProvider = null,
        ITenantUsageMetricSink? metricSink = null)
    {
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.metricSink = metricSink ?? NullTenantUsageMetricSink.Instance;
        windowStartedAtUtc = this.timeProvider.GetUtcNow();
    }

    public void RecordUnits(
        MeteringTenantId tenantId,
        TenantMeteringDimension dimension,
        long units)
    {
        if (tenantId.Value == Guid.Empty)
        {
            throw new ArgumentException("The metering tenant ID is required.", nameof(tenantId));
        }
        if (!Enum.IsDefined(dimension))
        {
            throw new ArgumentOutOfRangeException(nameof(dimension), dimension, "Unknown metering dimension.");
        }
        if (units <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(units), units, "Units must be positive.");
        }
        if (Monitor.IsEntered(gate))
        {
            throw new InvalidOperationException(
                "Reentrant process-local metering is not supported.");
        }

        lock (gate)
        {
            var key = (tenantId, dimension);
            var current = totals.GetValueOrDefault(key);
            var updated = checked(current + units);
            metricSink.RecordUnits(dimension, units);
            totals[key] = updated;
        }
    }

    public ProcessLocalTenantUsageSnapshot GetSnapshot()
    {
        lock (gate)
        {
            var capturedAtUtc = timeProvider.GetUtcNow();
            if (capturedAtUtc < windowStartedAtUtc)
            {
                throw new InvalidOperationException(
                    "The process clock moved before the metering window started.");
            }

            var readings = totals
                .OrderBy(pair => pair.Key.TenantId.Value)
                .ThenBy(pair => pair.Key.Dimension)
                .Select(pair => new TenantUsageReading(
                    pair.Key.TenantId,
                    pair.Key.Dimension,
                    pair.Value))
                .ToArray();

            return new(
                TenantMeteringContract.Version,
                TenantMeteringContract.ProcessLocalEvidenceClass,
                windowStartedAtUtc,
                capturedAtUtc,
                readings);
        }
    }
}

using System.Collections.Concurrent;
using Andreja.Platform.Contracts.Metering;

namespace Andreja.Modules.Metering;

public sealed class ProcessLocalTenantMeter
{
    private readonly object gate = new();
    private readonly ConcurrentDictionary<int, byte> recordingThreadIds = [];
    private readonly TimeProvider timeProvider;
    private readonly ITenantUsageMetricSink metricSink;
    private readonly Dictionary<(MeteringTenantId TenantId, TenantMeteringDimension Dimension), long>
        totals = [];
    private readonly DateTimeOffset windowStartedAtUtc;
    private DateTimeOffset lastObservedAtUtc;

    public ProcessLocalTenantMeter(
        TimeProvider? timeProvider = null,
        ITenantUsageMetricSink? metricSink = null)
    {
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.metricSink = metricSink ?? NullTenantUsageMetricSink.Instance;
        windowStartedAtUtc = this.timeProvider.GetUtcNow();
        lastObservedAtUtc = windowStartedAtUtc;
    }

    /// <remarks>
    /// The local reading is committed before aggregate publication. If the sink reports failure,
    /// <see cref="TenantUsagePublicationException"/> reports that publication is
    /// indeterminate but the local reading remains committed; callers must not retry
    /// the same logical usage event.
    /// </remarks>
    public void RecordUnits(
        MeteringTenantId tenantId,
        TenantMeteringDimension dimension,
        long units)
    {
        if (tenantId.Value == Guid.Empty)
        {
            throw new ArgumentException("The metering tenant ID is required.", nameof(tenantId));
        }
        if (!TenantMeteringContract.IsUsableDimension(dimension))
        {
            throw new ArgumentOutOfRangeException(nameof(dimension), dimension, "Unknown metering dimension.");
        }
        if (units <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(units), units, "Units must be positive.");
        }
        var currentThreadId = Environment.CurrentManagedThreadId;
        if (!recordingThreadIds.TryAdd(currentThreadId, 0))
        {
            throw new InvalidOperationException(
                "Reentrant process-local metering is not supported.");
        }

        try
        {
            lock (gate)
            {
                var observedAtUtc = timeProvider.GetUtcNow();
                if (observedAtUtc < lastObservedAtUtc)
                {
                    throw new InvalidOperationException(
                        "The process clock moved backwards within the metering window.");
                }

                var key = (tenantId, dimension);
                var current = totals.GetValueOrDefault(key);
                totals[key] = checked(current + units);
                lastObservedAtUtc = observedAtUtc;
            }

            var publication = metricSink.RecordUnits(dimension, units);
            if (!publication.IsSuccessful)
            {
                throw publication.PublicationFailure is { } failure
                    ? new TenantUsagePublicationException(failure)
                    : new TenantUsagePublicationException();
            }
        }
        finally
        {
            recordingThreadIds.TryRemove(currentThreadId, out _);
        }
    }

    public ProcessLocalTenantUsageSnapshot GetSnapshot()
    {
        lock (gate)
        {
            var capturedAtUtc = timeProvider.GetUtcNow();
            if (capturedAtUtc < lastObservedAtUtc)
            {
                throw new InvalidOperationException(
                    "The process clock moved backwards within the metering window.");
            }
            lastObservedAtUtc = capturedAtUtc;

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

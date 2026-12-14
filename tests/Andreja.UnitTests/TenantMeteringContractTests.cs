using Andreja.Adapters.OpenTelemetry;
using Andreja.Modules.Metering;
using Andreja.Platform.Contracts.Metering;
using System.Diagnostics.Metrics;
using System.Text.Json;

namespace Andreja.UnitTests;

[TestClass]
public sealed class TenantMeteringContractTests
{
    private static readonly MeteringTenantId SyntheticTenantA =
        new(Guid.Parse("00000000-0000-4000-8000-0000000000A1"));
    private static readonly MeteringTenantId SyntheticTenantB =
        new(Guid.Parse("00000000-0000-4000-8000-0000000000B2"));
    private static readonly DateTimeOffset SyntheticWindowStart =
        new(2035, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [TestMethod]
    public void ProcessLocalMeterSeparatesSyntheticTenantsAndAggregatesOnlyUnitTags()
    {
        var measurements = new List<(long Value, KeyValuePair<string, object?>[] Tags)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == AndrejaTelemetry.MeterName
                && instrument.Name == "andreja_product_metered_units_total")
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, measurement, tags, _) =>
        {
            lock (measurements)
            {
                measurements.Add((measurement, tags.ToArray()));
            }
        });
        listener.Start();

        var time = new FixedTimeProvider(SyntheticWindowStart);
        var meter = new ProcessLocalTenantMeter(
            time,
            new OpenTelemetryTenantUsageMetricSink());
        meter.RecordUnits(
            SyntheticTenantA,
            TenantMeteringDimension.ModelInputTokens,
            2);
        meter.RecordUnits(
            SyntheticTenantB,
            TenantMeteringDimension.ModelInputTokens,
            3);
        time.Advance(TimeSpan.FromMinutes(1));

        var snapshot = meter.GetSnapshot();

        Assert.AreEqual(
            TenantMeteringContract.ProcessLocalEvidenceClass,
            snapshot.EvidenceClass);
        Assert.HasCount(2, snapshot.Readings);
        Assert.AreEqual(2L, snapshot.Readings.Single(reading =>
            reading.TenantId == SyntheticTenantA).Units);
        Assert.AreEqual(3L, snapshot.Readings.Single(reading =>
            reading.TenantId == SyntheticTenantB).Units);
        Assert.AreEqual(5L, snapshot.Readings.Sum(reading => reading.Units));

        lock (measurements)
        {
            Assert.HasCount(2, measurements);
            Assert.AreEqual(5L, measurements.Sum(item => item.Value));
            foreach (var (_, tags) in measurements)
            {
                Assert.HasCount(1, tags);
                Assert.AreEqual("andreja.meter.dimension", tags[0].Key);
                Assert.AreEqual("model-input-tokens", tags[0].Value);
                var exportedText = tags[0].Value?.ToString() ?? string.Empty;
                Assert.DoesNotContain(
                    SyntheticTenantA.Value.ToString("D"),
                    exportedText,
                    StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(
                    SyntheticTenantB.Value.ToString("D"),
                    exportedText,
                    StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [TestMethod]
    public void ProcessLocalMeterRejectsInvalidOrFailedMeasurements()
    {
        var time = new FixedTimeProvider(SyntheticWindowStart);
        var meter = new ProcessLocalTenantMeter(time);

        Assert.ThrowsExactly<ArgumentException>(() =>
            meter.RecordUnits(
                new MeteringTenantId(Guid.Empty),
                TenantMeteringDimension.ComputeMilliseconds,
                1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            meter.RecordUnits(
                SyntheticTenantA,
                (TenantMeteringDimension)999,
                1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            meter.RecordUnits(
                SyntheticTenantA,
                TenantMeteringDimension.ComputeMilliseconds,
                0));

        meter.RecordUnits(
            SyntheticTenantA,
            TenantMeteringDimension.ComputeMilliseconds,
            long.MaxValue);
        Assert.ThrowsExactly<OverflowException>(() =>
            meter.RecordUnits(
                SyntheticTenantA,
                TenantMeteringDimension.ComputeMilliseconds,
                1));

    }

    [TestMethod]
    public void ProcessLocalMeterRejectsSynchronousSinkReentrancyWithoutDuplicatingOuterReading()
    {
        var time = new FixedTimeProvider(SyntheticWindowStart);
        var sink = new ReentrantTenantUsageMetricSink(
            SyntheticTenantA,
            TenantMeteringDimension.QueueOperations,
            2);
        var meter = new ProcessLocalTenantMeter(time, sink);
        sink.Attach(meter);

        Assert.ThrowsExactly<TenantUsagePublicationException>(() =>
            meter.RecordUnits(
                SyntheticTenantA,
                TenantMeteringDimension.QueueOperations,
                1));
        Assert.AreEqual(1L, Assert.ContainsSingle(meter.GetSnapshot().Readings).Units);
    }

    [TestMethod]
    public async Task ProcessLocalMeterAllowsQueuedWorkAfterPublicationReturns()
    {
        var time = new FixedTimeProvider(SyntheticWindowStart);
        var sink = new QueueDuringPublicationTenantUsageMetricSink();
        var meter = new ProcessLocalTenantMeter(time, sink);
        sink.Attach(meter);

        meter.RecordUnits(
            SyntheticTenantA,
            TenantMeteringDimension.QueueOperations,
            1);
        sink.Release();
        await sink.QueuedWork;

        Assert.AreEqual(
            3L,
            Assert.ContainsSingle(meter.GetSnapshot().Readings).Units);
    }

    [TestMethod]
    public void ProcessLocalMeterPublishesOutsideStateLock()
    {
        var time = new FixedTimeProvider(SyntheticWindowStart);
        var sink = new SnapshotDuringPublicationTenantUsageMetricSink();
        var meter = new ProcessLocalTenantMeter(time, sink);
        sink.Attach(meter);

        meter.RecordUnits(
            SyntheticTenantA,
            TenantMeteringDimension.ComputeMilliseconds,
            7);

        var snapshotDuringPublication = sink.SnapshotDuringPublication;
        Assert.IsNotNull(snapshotDuringPublication);
        Assert.AreEqual(
            7L,
            snapshotDuringPublication.Readings.Sum(reading => reading.Units));
    }

    [TestMethod]
    public void ProcessLocalMeterKeepsCommittedReadingWhenSinkPublishesThenThrows()
    {
        var time = new FixedTimeProvider(SyntheticWindowStart);
        var sink = new PublishingThenThrowingTenantUsageMetricSink();
        var meter = new ProcessLocalTenantMeter(time, sink);

        var publicationFailure = Assert.ThrowsExactly<TenantUsagePublicationException>(() =>
            meter.RecordUnits(
                SyntheticTenantB,
                TenantMeteringDimension.StorageByteDays,
                9));

        Assert.IsInstanceOfType<InvalidOperationException>(publicationFailure.InnerException);
        Assert.AreEqual(9L, sink.PublishedUnits);
        Assert.AreEqual(9L, Assert.ContainsSingle(meter.GetSnapshot().Readings).Units);
    }

    [TestMethod]
    [DoNotParallelize]
    public void ProcessLocalMeterDistinguishesThrowingMetricListenerAsPublicationFailure()
    {
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == AndrejaTelemetry.MeterName
                && instrument.Name == "andreja_product_metered_units_total")
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>(
            (_, _, _, _) => throw new InvalidOperationException(
                "Synthetic throwing metric listener."));
        listener.Start();
        var meter = new ProcessLocalTenantMeter(
            new FixedTimeProvider(SyntheticWindowStart),
            new OpenTelemetryTenantUsageMetricSink());

        var failure = Assert.ThrowsExactly<TenantUsagePublicationException>(() =>
            meter.RecordUnits(
                SyntheticTenantA,
                TenantMeteringDimension.ModelInputTokens,
                1));

        Assert.IsInstanceOfType<InvalidOperationException>(failure.InnerException);
        Assert.AreEqual(1L, Assert.ContainsSingle(meter.GetSnapshot().Readings).Units);
    }

    [TestMethod]
    public void ProcessLocalMeterRejectsClockRegressionsWithinAndBeforeWindow()
    {
        var time = new FixedTimeProvider(SyntheticWindowStart);
        var meter = new ProcessLocalTenantMeter(time);
        time.Set(SyntheticWindowStart.AddMinutes(10));
        meter.RecordUnits(
            SyntheticTenantA,
            TenantMeteringDimension.ComputeMilliseconds,
            1);

        time.Set(SyntheticWindowStart.AddMinutes(5));
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            meter.RecordUnits(
                SyntheticTenantA,
                TenantMeteringDimension.ComputeMilliseconds,
                1));
        Assert.ThrowsExactly<InvalidOperationException>(() => meter.GetSnapshot());

        var beforeStartTime = new FixedTimeProvider(SyntheticWindowStart);
        var beforeStartMeter = new ProcessLocalTenantMeter(beforeStartTime);
        beforeStartTime.Set(SyntheticWindowStart.AddSeconds(-1));
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            beforeStartMeter.RecordUnits(
                SyntheticTenantA,
                TenantMeteringDimension.ComputeMilliseconds,
                1));
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            beforeStartMeter.GetSnapshot());
        beforeStartTime.Set(SyntheticWindowStart);
        Assert.IsEmpty(beforeStartMeter.GetSnapshot().Readings);
    }

    [TestMethod]
    public void ProcessLocalComparisonMatchesSameWindowWithoutClaimingFinancialReconciliation()
    {
        var time = new FixedTimeProvider(SyntheticWindowStart);
        var meter = new ProcessLocalTenantMeter(time);
        meter.RecordUnits(
            SyntheticTenantA,
            TenantMeteringDimension.ModelInputTokens,
            31);
        meter.RecordUnits(
            SyntheticTenantB,
            TenantMeteringDimension.ModelInputTokens,
            11);
        time.Advance(TimeSpan.FromHours(1));
        var snapshot = meter.GetSnapshot();
        var comparison = Assert.ContainsSingle(
            ProcessLocalMeterInvoiceReconciler.Compare(
                snapshot,
                [
                    new(
                        "synthetic-disposable-invoice-line-a",
                        TenantMeteringDimension.ModelInputTokens,
                        snapshot.WindowStartedAtUtc,
                        snapshot.CapturedAtUtc,
                        42,
                        1.25m,
                        "USD"),
                ]));

        Assert.AreEqual(
            TenantMeteringContract.ProcessLocalEvidenceClass,
            comparison.EvidenceClass);
        Assert.AreEqual(42L, comparison.ProcessLocalUnits);
        Assert.AreEqual(42L, comparison.InvoiceUnits);
        Assert.AreEqual(1.25m, comparison.InvoiceAmount);
        Assert.AreEqual(
            ProcessLocalMeterInvoiceComparisonOutcome.Matched,
            comparison.Outcome);
        Assert.AreEqual(
            TenantMeteringContract.ProcessLocalEvidenceClass,
            comparison.EvidenceClass);
    }

    [TestMethod]
    public void ProcessLocalComparisonReportsMissingAndDirectionalVarianceWithoutTenantAttribution()
    {
        var capturedAt = SyntheticWindowStart.AddHours(1);
        var snapshot = new ProcessLocalTenantUsageSnapshot(
            TenantMeteringContract.Version,
            TenantMeteringContract.ProcessLocalEvidenceClass,
            SyntheticWindowStart,
            capturedAt,
            [
                new(
                    SyntheticTenantA,
                    TenantMeteringDimension.ModelInputTokens,
                    10),
                new(
                    SyntheticTenantB,
                    TenantMeteringDimension.ModelOutputTokens,
                    4),
            ]);
        var invoiceLines = new InvoiceUsageLine[]
        {
            new(
                "synthetic-disposable-invoice-line-input",
                TenantMeteringDimension.ModelInputTokens,
                SyntheticWindowStart,
                capturedAt,
                12,
                0.42m,
                "USD"),
            new(
                "synthetic-disposable-invoice-line-egress",
                TenantMeteringDimension.EgressBytes,
                SyntheticWindowStart,
                capturedAt,
                100,
                0.01m,
                "USD"),
        };

        var comparisons = ProcessLocalMeterInvoiceReconciler.Compare(
            snapshot,
            invoiceLines);

        Assert.HasCount(3, comparisons);
        Assert.AreEqual(
            ProcessLocalMeterInvoiceComparisonOutcome.InvoiceUnitsHigher,
            comparisons.Single(item =>
                item.Dimension == TenantMeteringDimension.ModelInputTokens).Outcome);
        Assert.AreEqual(
            ProcessLocalMeterInvoiceComparisonOutcome.MissingInvoiceLine,
            comparisons.Single(item =>
                item.Dimension == TenantMeteringDimension.ModelOutputTokens).Outcome);
        Assert.AreEqual(
            ProcessLocalMeterInvoiceComparisonOutcome.InvoiceWithoutMeteredUsage,
            comparisons.Single(item =>
                item.Dimension == TenantMeteringDimension.EgressBytes).Outcome);
        Assert.IsTrue(comparisons.All(item =>
            item.EvidenceClass == TenantMeteringContract.ProcessLocalEvidenceClass));
        Assert.IsTrue(comparisons
            .SelectMany(item => item.InvoiceLineReferences)
            .All(reference => reference.StartsWith(
                "synthetic-disposable-invoice-line-",
                StringComparison.Ordinal)));
        var serializedComparisons = JsonSerializer.Serialize(comparisons);
        Assert.DoesNotContain(
            SyntheticTenantA.Value.ToString("D"),
            serializedComparisons,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            SyntheticTenantB.Value.ToString("D"),
            serializedComparisons,
            StringComparison.OrdinalIgnoreCase);
    }

    [TestMethod]
    public void ProcessLocalComparisonRejectsInvalidEvidenceAndWindow()
    {
        var capturedAt = SyntheticWindowStart.AddMinutes(5);
        var invalidSnapshot = new ProcessLocalTenantUsageSnapshot(
            "unsupported",
            TenantMeteringContract.ProcessLocalEvidenceClass,
            SyntheticWindowStart,
            capturedAt,
            []);
        Assert.ThrowsExactly<ArgumentException>(() =>
            ProcessLocalMeterInvoiceReconciler.Compare(invalidSnapshot, []));

        var snapshot = new ProcessLocalTenantUsageSnapshot(
            TenantMeteringContract.Version,
            TenantMeteringContract.ProcessLocalEvidenceClass,
            SyntheticWindowStart,
            capturedAt,
            [
                new(
                    SyntheticTenantA,
                    TenantMeteringDimension.QueueOperations,
                    1),
            ]);
        var wrongWindowLine = new InvoiceUsageLine(
            "synthetic-disposable-invoice-line-wrong-window",
            TenantMeteringDimension.QueueOperations,
            SyntheticWindowStart.AddMinutes(1),
            capturedAt,
            1,
            0.01m,
            "USD");

        Assert.ThrowsExactly<ArgumentException>(() =>
            ProcessLocalMeterInvoiceReconciler.Compare(snapshot, [wrongWindowLine]));
        Assert.ThrowsExactly<ArgumentException>(() =>
            ProcessLocalMeterInvoiceReconciler.Compare(
                snapshot,
                [
                    new(
                        "synthetic-duplicate-reference",
                        TenantMeteringDimension.QueueOperations,
                        SyntheticWindowStart,
                        capturedAt,
                        1,
                        0.01m,
                        "USD"),
                    new(
                        "synthetic-duplicate-reference",
                        TenantMeteringDimension.QueueOperations,
                        SyntheticWindowStart,
                        capturedAt,
                        0,
                        0,
                        "USD"),
                ]));

        var missingDimensionSnapshot = JsonSerializer.Deserialize<ProcessLocalTenantUsageSnapshot>(
            $$"""
            {
              "ContractVersion": "{{TenantMeteringContract.Version}}",
              "EvidenceClass": "{{TenantMeteringContract.ProcessLocalEvidenceClass}}",
              "WindowStartedAtUtc": "{{SyntheticWindowStart:O}}",
              "CapturedAtUtc": "{{capturedAt:O}}",
              "Readings": [
                {
                  "TenantId": { "Value": "{{SyntheticTenantA.Value:D}}" },
                  "Units": 1
                }
              ]
            }
            """);
        Assert.IsNotNull(missingDimensionSnapshot);
        Assert.AreEqual(
            TenantMeteringDimension.Invalid,
            missingDimensionSnapshot.Readings[0].Dimension);
        Assert.ThrowsExactly<ArgumentException>(() =>
            ProcessLocalMeterInvoiceReconciler.Compare(missingDimensionSnapshot, []));

        var missingDimensionInvoice = JsonSerializer.Deserialize<InvoiceUsageLine>(
            $$"""
            {
              "InvoiceLineReference": "synthetic-missing-dimension",
              "WindowStartedAtUtc": "{{SyntheticWindowStart:O}}",
              "WindowEndedAtUtc": "{{capturedAt:O}}",
              "BilledUnits": 1,
              "Amount": 0.01,
              "CurrencyCode": "USD"
            }
            """);
        Assert.IsNotNull(missingDimensionInvoice);
        Assert.ThrowsExactly<ArgumentException>(() =>
            ProcessLocalMeterInvoiceReconciler.Compare(snapshot, [missingDimensionInvoice]));

        var missingOutcomeComparison =
            JsonSerializer.Deserialize<ProcessLocalMeterInvoiceComparison>(
                $$"""
                {
                  "ContractVersion": "{{TenantMeteringContract.Version}}",
                  "EvidenceClass": "{{TenantMeteringContract.ProcessLocalEvidenceClass}}",
                  "Dimension": "QueueOperations",
                  "WindowStartedAtUtc": "{{SyntheticWindowStart:O}}",
                  "WindowEndedAtUtc": "{{capturedAt:O}}",
                  "ProcessLocalUnits": 2,
                  "InvoiceUnits": 3,
                  "InvoiceAmount": 0.01,
                  "CurrencyCode": "USD",
                  "InvoiceLineReferences": ["synthetic-missing-outcome"]
                }
                """);
        Assert.IsNotNull(missingOutcomeComparison);
        Assert.AreEqual(
            ProcessLocalMeterInvoiceComparisonOutcome.Invalid,
            missingOutcomeComparison.Outcome);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;

        public void Advance(TimeSpan duration) => utcNow += duration;

        public void Set(DateTimeOffset value) => utcNow = value;
    }

    private sealed class SnapshotDuringPublicationTenantUsageMetricSink
        : ITenantUsageMetricSink
    {
        private ProcessLocalTenantMeter? meter;

        public ProcessLocalTenantUsageSnapshot? SnapshotDuringPublication { get; private set; }

        public void Attach(ProcessLocalTenantMeter target) => meter = target;

        public TenantUsagePublicationResult RecordUnits(
            TenantMeteringDimension dimension,
            long units)
        {
            SnapshotDuringPublication = Task.Run(
                () => (meter ?? throw new InvalidOperationException(
                    "Synthetic sink was not attached.")).GetSnapshot())
                .WaitAsync(TimeSpan.FromSeconds(5))
                .GetAwaiter()
                .GetResult();
            return TenantUsagePublicationResult.Success;
        }
    }

    private sealed class PublishingThenThrowingTenantUsageMetricSink : ITenantUsageMetricSink
    {
        public long PublishedUnits { get; private set; }

        public TenantUsagePublicationResult RecordUnits(
            TenantMeteringDimension dimension,
            long units)
        {
            PublishedUnits += units;
            return TenantUsagePublicationResult.Failed(
                new InvalidOperationException(
                    "Synthetic metric sink failure after publication."));
        }
    }

    private sealed class ReentrantTenantUsageMetricSink(
        MeteringTenantId tenantId,
        TenantMeteringDimension dimension,
        long units) : ITenantUsageMetricSink
    {
        private ProcessLocalTenantMeter? meter;

        public void Attach(ProcessLocalTenantMeter target) => meter = target;

        public TenantUsagePublicationResult RecordUnits(
            TenantMeteringDimension _,
            long __)
        {
            try
            {
                (meter ?? throw new InvalidOperationException("Synthetic sink was not attached."))
                    .RecordUnits(tenantId, dimension, units);
                return TenantUsagePublicationResult.Success;
            }
            catch (InvalidOperationException)
            {
                return TenantUsagePublicationResult.Failed(
                    new InvalidOperationException(
                        "Synthetic reentrant metric publication."));
            }
        }
    }

    private sealed class QueueDuringPublicationTenantUsageMetricSink
        : ITenantUsageMetricSink
    {
        private ProcessLocalTenantMeter? meter;
        private int queued;
        private readonly TaskCompletionSource release =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task QueuedWork { get; private set; } = Task.CompletedTask;

        public void Attach(ProcessLocalTenantMeter target) => meter = target;

        public void Release() => release.SetResult();

        public TenantUsagePublicationResult RecordUnits(
            TenantMeteringDimension dimension,
            long units)
        {
            if (Interlocked.Exchange(ref queued, 1) == 0)
            {
                QueuedWork = Task.Run(async () =>
                {
                    await release.Task;
                    (meter ?? throw new InvalidOperationException(
                        "Synthetic sink was not attached.")).RecordUnits(
                        SyntheticTenantA,
                        TenantMeteringDimension.QueueOperations,
                        2);
                });
            }
            return TenantUsagePublicationResult.Success;
        }
    }
}

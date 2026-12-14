using Andreja.Platform.Contracts.Metering;

namespace Andreja.Modules.Metering;

public static class ProcessLocalMeterInvoiceReconciler
{
    public static IReadOnlyList<ProcessLocalMeterInvoiceComparison> Compare(
        ProcessLocalTenantUsageSnapshot snapshot,
        IReadOnlyList<InvoiceUsageLine> invoiceLines)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(invoiceLines);
        ValidateSnapshot(snapshot);

        var lineReferences = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in invoiceLines)
        {
            ArgumentNullException.ThrowIfNull(line);
            ValidateInvoiceLine(snapshot, line);
            if (!lineReferences.Add(line.InvoiceLineReference))
            {
                throw new ArgumentException(
                    "Invoice line references must be unique.",
                    nameof(invoiceLines));
            }
        }

        var meterUnits = snapshot.Readings
            .GroupBy(reading => reading.Dimension)
            .ToDictionary(
                group => group.Key,
                group => group.Sum(reading => reading.Units));
        var invoiceGroups = invoiceLines
            .GroupBy(line => line.Dimension)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var dimensions = meterUnits.Keys
            .Concat(invoiceGroups.Keys)
            .Distinct()
            .Order()
            .ToArray();

        return dimensions
            .Select(dimension =>
            {
                var processLocalUnits = meterUnits.GetValueOrDefault(dimension);
                if (!invoiceGroups.TryGetValue(dimension, out var matchingLines))
                {
                    return new ProcessLocalMeterInvoiceComparison(
                        TenantMeteringContract.Version,
                        TenantMeteringContract.ProcessLocalEvidenceClass,
                        dimension,
                        snapshot.WindowStartedAtUtc,
                        snapshot.CapturedAtUtc,
                        processLocalUnits,
                        0,
                        0,
                        null,
                        [],
                        ProcessLocalMeterInvoiceComparisonOutcome.MissingInvoiceLine);
                }

                var invoiceUnits = matchingLines.Sum(line => line.BilledUnits);
                var invoiceAmount = matchingLines.Sum(line => line.Amount);
                var currencies = matchingLines
                    .Select(line => line.CurrencyCode)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                if (currencies.Length != 1)
                {
                    throw new ArgumentException(
                        "Invoice lines for one metering dimension must use one currency.",
                        nameof(invoiceLines));
                }

                var outcome = (processLocalUnits, invoiceUnits) switch
                {
                    (0, _) => ProcessLocalMeterInvoiceComparisonOutcome.InvoiceWithoutMeteredUsage,
                    (_, 0) => ProcessLocalMeterInvoiceComparisonOutcome.ProcessLocalUnitsHigher,
                    var values when values.Item1 == values.Item2 =>
                        ProcessLocalMeterInvoiceComparisonOutcome.Matched,
                    var values when values.Item1 > values.Item2 =>
                        ProcessLocalMeterInvoiceComparisonOutcome.ProcessLocalUnitsHigher,
                    _ => ProcessLocalMeterInvoiceComparisonOutcome.InvoiceUnitsHigher,
                };

                return new ProcessLocalMeterInvoiceComparison(
                    TenantMeteringContract.Version,
                    TenantMeteringContract.ProcessLocalEvidenceClass,
                    dimension,
                    snapshot.WindowStartedAtUtc,
                    snapshot.CapturedAtUtc,
                    processLocalUnits,
                    invoiceUnits,
                    invoiceAmount,
                    currencies[0],
                    matchingLines
                        .Select(line => line.InvoiceLineReference)
                        .Order(StringComparer.Ordinal)
                        .ToArray(),
                    outcome);
            })
            .ToArray();
    }

    private static void ValidateSnapshot(ProcessLocalTenantUsageSnapshot snapshot)
    {
        if (!string.Equals(
                snapshot.ContractVersion,
                TenantMeteringContract.Version,
                StringComparison.Ordinal)
            || !string.Equals(
                snapshot.EvidenceClass,
                TenantMeteringContract.ProcessLocalEvidenceClass,
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Unsupported process-local metering snapshot contract.",
                nameof(snapshot));
        }
        if (snapshot.WindowStartedAtUtc == default
            || snapshot.CapturedAtUtc < snapshot.WindowStartedAtUtc
            || snapshot.Readings is null)
        {
            throw new ArgumentException("Invalid process-local metering window.", nameof(snapshot));
        }

        var seenReadings = new HashSet<(
            MeteringTenantId TenantId,
            TenantMeteringDimension Dimension)>();
        foreach (var reading in snapshot.Readings)
        {
            ArgumentNullException.ThrowIfNull(reading, nameof(snapshot));
            if (reading.TenantId.Value == Guid.Empty
                || !TenantMeteringContract.IsUsableDimension(reading.Dimension)
                || reading.Units <= 0
                || !seenReadings.Add((reading.TenantId, reading.Dimension)))
            {
                throw new ArgumentException(
                    "Process-local metering readings must be unique, scoped, typed, and positive.",
                    nameof(snapshot));
            }
        }
    }

    private static void ValidateInvoiceLine(
        ProcessLocalTenantUsageSnapshot snapshot,
        InvoiceUsageLine line)
    {
        if (string.IsNullOrWhiteSpace(line.InvoiceLineReference)
            || !TenantMeteringContract.IsUsableDimension(line.Dimension)
            || line.WindowStartedAtUtc != snapshot.WindowStartedAtUtc
            || line.WindowEndedAtUtc != snapshot.CapturedAtUtc
            || line.BilledUnits < 0
            || line.Amount < 0
            || !IsCurrencyCode(line.CurrencyCode))
        {
            throw new ArgumentException(
                "Invoice usage lines must match the process-local window and use typed non-negative values.",
                nameof(line));
        }
    }

    private static bool IsCurrencyCode(string? currencyCode) =>
        currencyCode?.Length == 3
        && currencyCode.All(character => character is >= 'A' and <= 'Z');
}

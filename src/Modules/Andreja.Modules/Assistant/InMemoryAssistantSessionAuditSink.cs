using Andreja.Platform.Contracts.Assistant;

namespace Andreja.Modules.Assistant;

public sealed class InMemoryAssistantSessionAuditSink(
    int capacity) : IAssistantSessionAuditSink
{
    private readonly object sync = new();
    private readonly List<AssistantSessionAuditEntry> entries = [];
    private readonly HashSet<Guid> entryIds = [];
    private readonly int capacity = capacity > 0
        ? capacity
        : throw new ArgumentOutOfRangeException(
            nameof(capacity),
            "The audit capacity must be positive.");
    private int reservedEntries;

    public InMemoryAssistantSessionAuditSink()
        : this(10_000)
    {
    }

    public IReadOnlyList<AssistantSessionAuditEntry> Entries
    {
        get
        {
            lock (sync)
            {
                return entries.ToArray();
            }
        }
    }

    public ValueTask<IAssistantSessionAuditReservation> ReserveAsync(
        int entryCount,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (entryCount <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(entryCount),
                "At least one audit entry is required.");
        }

        lock (sync)
        {
            if (entries.Count + reservedEntries + entryCount > capacity)
            {
                throw new InvalidOperationException(
                    "The assistant session audit capacity has been reached.");
            }

            reservedEntries += entryCount;
            IAssistantSessionAuditReservation reservation =
                new Reservation(this, entryCount);
            return ValueTask.FromResult(reservation);
        }
    }

    public async ValueTask AppendAsync(
        AssistantSessionAuditEntry entry,
        CancellationToken cancellationToken)
    {
        var reservation = await ReserveAsync(1, cancellationToken)
            .ConfigureAwait(false);
        await using (reservation.ConfigureAwait(false))
        {
            await reservation.AppendAsync(entry, cancellationToken).ConfigureAwait(false);
        }
    }

    public ValueTask<IReadOnlyList<AssistantSessionAuditEntry>> DrainAsync(
        int maximumEntries,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (maximumEntries <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumEntries),
                "At least one exported audit entry is required.");
        }

        lock (sync)
        {
            var count = Math.Min(maximumEntries, entries.Count);
            var drained = entries.GetRange(0, count).ToArray();
            if (count > 0)
            {
                foreach (var entry in drained)
                {
                    entryIds.Remove(entry.AuditId);
                }

                entries.RemoveRange(0, count);
            }

            IReadOnlyList<AssistantSessionAuditEntry> result = drained;
            return ValueTask.FromResult(result);
        }
    }

    private void Append(
        Reservation reservation,
        AssistantSessionAuditEntry entry,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        cancellationToken.ThrowIfCancellationRequested();
        if (entry.AuditId == Guid.Empty)
        {
            throw new ArgumentException("An audit ID is required.", nameof(entry));
        }

        lock (sync)
        {
            if (reservation.Remaining == 0)
            {
                throw new InvalidOperationException(
                    "The assistant session audit reservation is exhausted.");
            }

            if (!entryIds.Add(entry.AuditId))
            {
                throw new InvalidOperationException(
                    "The assistant session audit entry already exists.");
            }

            reservation.Consume();
            reservedEntries--;
            entries.Add(entry);
        }
    }

    private void Release(Reservation reservation)
    {
        lock (sync)
        {
            reservedEntries -= reservation.Remaining;
            reservation.Release();
        }
    }

    private sealed class Reservation(
        InMemoryAssistantSessionAuditSink sink,
        int remaining) : IAssistantSessionAuditReservation
    {
        public int Remaining { get; private set; } = remaining;

        public ValueTask AppendAsync(
            AssistantSessionAuditEntry entry,
            CancellationToken cancellationToken)
        {
            sink.Append(this, entry, cancellationToken);
            return ValueTask.CompletedTask;
        }

        public void Consume() => Remaining--;

        public void Release() => Remaining = 0;

        public ValueTask DisposeAsync()
        {
            sink.Release(this);
            return ValueTask.CompletedTask;
        }
    }
}

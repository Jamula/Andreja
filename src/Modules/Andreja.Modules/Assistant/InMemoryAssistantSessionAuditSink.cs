using Andreja.Platform.Contracts.Assistant;

namespace Andreja.Modules.Assistant;

public sealed class InMemoryAssistantSessionAuditSink : IAssistantSessionAuditSink
{
    private readonly object sync = new();
    private readonly List<AssistantSessionAuditEntry> entries = [];
    private readonly HashSet<Guid> entryIds = [];
    private readonly int capacity;

    public InMemoryAssistantSessionAuditSink()
        : this(10_000)
    {
    }

    internal InMemoryAssistantSessionAuditSink(int capacity) =>
        this.capacity = capacity > 0
            ? capacity
            : throw new ArgumentOutOfRangeException(
                nameof(capacity),
                "The audit capacity must be positive.");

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

    public ValueTask AppendAsync(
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
            if (entries.Count >= capacity)
            {
                throw new InvalidOperationException(
                    "The assistant session audit capacity has been reached.");
            }

            if (!entryIds.Add(entry.AuditId))
            {
                throw new InvalidOperationException(
                    "The assistant session audit entry already exists.");
            }

            entries.Add(entry);
        }

        return ValueTask.CompletedTask;
    }
}

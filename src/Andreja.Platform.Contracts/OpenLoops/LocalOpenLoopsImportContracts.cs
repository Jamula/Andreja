namespace Andreja.Platform.Contracts.OpenLoops;

public sealed record LocalOpenLoopsImportRequest(
    string FileName,
    string? ContentType,
    ReadOnlyMemory<byte> Content);

public sealed record LocalOpenLoopsImportItem(
    string Title,
    string? Details,
    DateTimeOffset? DueAt,
    IReadOnlyList<string> Tags,
    string? RecurrenceRule,
    string SourceKind,
    string SourceReference,
    RecurringTaskSchedule? Recurrence = null);

public interface ILocalOpenLoopsImportParser
{
    ValueTask<IReadOnlyList<LocalOpenLoopsImportItem>> ParseAsync(
        LocalOpenLoopsImportRequest request,
        CancellationToken cancellationToken);
}

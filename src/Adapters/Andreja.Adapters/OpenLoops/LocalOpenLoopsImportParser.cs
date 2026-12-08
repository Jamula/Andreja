using Andreja.Platform.Contracts.OpenLoops;
using Ical.Net;
using MimeKit;
using NodaTime;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using IcalCalendar = Ical.Net.Calendar;

namespace Andreja.Adapters.OpenLoops;

public sealed partial class LocalOpenLoopsImportParser
    : ILocalOpenLoopsImportParser
{
    private const int MaximumContentBytes = 1024 * 1024;
    private const int MaximumItems = 100;
    private const int MaximumTitleLength = 200;
    private const int MaximumDetailsLength = 3600;

    public async ValueTask<IReadOnlyList<LocalOpenLoopsImportItem>> ParseAsync(
        LocalOpenLoopsImportRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(request.FileName)
            || !string.Equals(
                Path.GetFileName(request.FileName),
                request.FileName,
                StringComparison.Ordinal)
            || request.Content.IsEmpty
            || request.Content.Length > MaximumContentBytes)
        {
            throw new InvalidDataException(
                "The local import must use a file name and contain 1 byte to 1 MiB.");
        }

        var sourceReference = Convert.ToHexString(
            SHA256.HashData(request.Content.Span));
        var extension = Path.GetExtension(request.FileName)
            .ToLowerInvariant();
        var items = extension switch
        {
            ".md" or ".markdown" => ParseMarkdown(
                request.Content.Span,
                sourceReference),
            ".ics" => ParseCalendar(
                request.Content,
                sourceReference),
            ".eml" => await ParseEmailAsync(
                request.Content,
                sourceReference,
                cancellationToken).ConfigureAwait(false),
            _ => throw new InvalidDataException(
                "Only .md, .markdown, .ics, and .eml local imports are supported."),
        };

        return items.Count is >= 1 and <= MaximumItems
            ? items
            : throw new InvalidDataException(
                $"The local import must contain between 1 and {MaximumItems} proposals.");
    }

    private static List<LocalOpenLoopsImportItem> ParseMarkdown(
        ReadOnlySpan<byte> content,
        string sourceReference)
    {
        var text = StrictUtf8(content);
        var entries = new List<LocalOpenLoopsImportItem>();
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].Trim();
            if (line.StartsWith("- [ ] ", StringComparison.Ordinal))
            {
                line = line[6..].Trim();
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                line = line[2..].Trim();
            }
            else
            {
                continue;
            }

            entries.Add(Item(
                StripMarkdown(line),
                null,
                null,
                ["markdown"],
                null,
                "markdown",
                $"{sourceReference}:{index + 1}"));
        }

        return entries;
    }

    private static List<LocalOpenLoopsImportItem> ParseCalendar(
        ReadOnlyMemory<byte> content,
        string sourceReference)
    {
        using var stream = new MemoryStream(
            content.ToArray(),
            writable: false);
        IcalCalendar calendar;
        try
        {
            calendar = IcalCalendar.Load(stream)
                ?? throw new InvalidDataException(
                    "The local iCalendar file did not contain a calendar.");
        }
        catch (Exception exception) when (
            exception is IOException
                or FormatException
                or ArgumentOutOfRangeException
                or InvalidOperationException)
        {
            throw new InvalidDataException("The local iCalendar file is invalid.", exception);
        }

        var entries = new List<LocalOpenLoopsImportItem>();
        foreach (var calendarEvent in calendar.Events.Take(MaximumItems))
        {
            var title = Normalize(calendarEvent.Summary, MaximumTitleLength);
            if (title is null)
            {
                throw new InvalidDataException("An iCalendar event is missing a summary.");
            }

            var details = string.Join(
                "\n",
                new[]
                {
                    Normalize(calendarEvent.Description, MaximumDetailsLength),
                    Normalize(calendarEvent.Location, 512),
                }.OfType<string>());
            var recurrence = calendarEvent.RecurrenceRule?.ToString();
            entries.Add(Item(
                title,
                string.IsNullOrEmpty(details) ? null : details,
                ConvertCalendarStart(calendarEvent.DtStart),
                calendarEvent.Categories
                    .Where(category => !string.IsNullOrWhiteSpace(category))
                    .Select(category => category.Trim())
                    .Append("calendar")
                    .ToArray(),
                recurrence,
                "ical",
                $"{sourceReference}:{calendarEvent.Uid ?? entries.Count.ToString(CultureInfo.InvariantCulture)}"));
        }

        if (calendar.Events.Count > MaximumItems)
        {
            throw new InvalidDataException(
                $"The iCalendar contains more than {MaximumItems} events.");
        }

        return entries;
    }

    private static async ValueTask<IReadOnlyList<LocalOpenLoopsImportItem>> ParseEmailAsync(
        ReadOnlyMemory<byte> content,
        string sourceReference,
        CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(
            content.ToArray(),
            writable: false);
        MimeMessage message;
        try
        {
            message = await MimeMessage.LoadAsync(
                stream,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is IOException or FormatException or ParseException)
        {
            throw new InvalidDataException("The local email file is invalid.", exception);
        }

        using (message)
        {
            if (message.Attachments.Any())
            {
                throw new InvalidDataException(
                    "Email attachments are not imported; save an attachment explicitly.");
            }

            var title = Normalize(message.Subject, MaximumTitleLength);
            var details = Normalize(message.TextBody, MaximumDetailsLength);
            if (title is null && details is null)
            {
                throw new InvalidDataException(
                    "The email needs a subject or plain-text body.");
            }

            return
            [
                Item(
                    title ?? "Imported email",
                    details,
                    message.Date == DateTimeOffset.MinValue ? null : message.Date,
                    ["email"],
                    null,
                    "email",
                    sourceReference),
            ];
        }
    }

    private static DateTimeOffset? ConvertCalendarStart(
        Ical.Net.DataTypes.CalDateTime? start)
    {
        if (start is null || start.Value == default)
        {
            return null;
        }

        if (start.IsUtc)
        {
            return new(start.AsUtc, TimeSpan.Zero);
        }

        if (string.IsNullOrWhiteSpace(start.TzId)
            || DateTimeZoneProviders.Tzdb.GetZoneOrNull(start.TzId) is not { } zone)
        {
            throw new InvalidDataException(
                "An iCalendar start time must be UTC or name a known IANA timezone.");
        }

        try
        {
            return zone.AtStrictly(LocalDateTime.FromDateTime(start.Value))
                .ToDateTimeOffset();
        }
        catch (Exception exception) when (
            exception is SkippedTimeException or AmbiguousTimeException)
        {
            throw new InvalidDataException(
                "An iCalendar start time is ambiguous or nonexistent.",
                exception);
        }
    }

    private static LocalOpenLoopsImportItem Item(
        string title,
        string? details,
        DateTimeOffset? dueAt,
        IReadOnlyList<string> tags,
        string? recurrenceRule,
        string sourceKind,
        string sourceReference) =>
        new(
            Normalize(title, MaximumTitleLength)
                ?? throw new InvalidDataException("An imported item needs a title."),
            Normalize(details, MaximumDetailsLength),
            dueAt,
            tags
                .Where(tag => !string.IsNullOrWhiteSpace(tag))
                .Select(tag => tag.Trim().ToLowerInvariant())
                .Distinct(StringComparer.Ordinal)
                .Take(12)
                .ToArray(),
            recurrenceRule,
            sourceKind,
            sourceReference);

    private static string StrictUtf8(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return new UTF8Encoding(
                encoderShouldEmitUTF8Identifier: false,
                throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException(
                "Text and Markdown imports must be valid UTF-8.",
                exception);
        }
    }

    private static string StripMarkdown(string value) =>
        InlineHtmlPattern().Replace(value, " ").Trim();

    private static string? Normalize(string? value, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = UnsafeControlPattern().Replace(value, " ").Trim();
        return normalized.Length <= maximumLength
            ? normalized
            : throw new InvalidDataException(
                $"Imported text exceeds {maximumLength} characters.");
    }

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex InlineHtmlPattern();

    [GeneratedRegex(@"[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F]")]
    private static partial Regex UnsafeControlPattern();
}

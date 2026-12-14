using Andreja.Api.Contracts.OpenLoops;
using Andreja.Modules.Identity;
using Andreja.Modules.ManualSkills;
using Andreja.Modules.OpenLoops;
using Andreja.Platform.Contracts.Proposals;
using Andreja.Platform.Contracts.Skills;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Extensions.Options;
using Andreja.Platform.Contracts.Assistant;
using System.Text.Json;

namespace Andreja.AppHost.OpenLoops;

public static class OpenLoopsEndpoints
{
    public static IEndpointRouteBuilder MapOpenLoopsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(OpenLoopsApi.AntiforgeryRoute, (
            HttpContext httpContext,
            IAntiforgery antiforgery) =>
        {
            _ = TaskRequestContext.Require(httpContext);
            var tokens = antiforgery.GetAndStoreTokens(httpContext);
            return Results.Ok(new AntiforgeryTokenDto(
                tokens.RequestToken
                    ?? throw new InvalidOperationException("An antiforgery token was not created.")));
        }).RequireAuthorization("andreja-user");

        var group = endpoints.MapGroup(OpenLoopsApi.RoutePrefix)
            .RequireAuthorization("andreja-user");

        group.MapGet("/assistant/provider", async (
            IAssistantProvider provider,
            IOptions<OpenLoopsOptions> options,
            CancellationToken cancellationToken) =>
            Results.Ok(await DescribeAssistantProviderAsync(
                provider,
                options.Value,
                cancellationToken)));

        group.MapPost("/assistant/audit/drain", async (
            AssistantAuditDrainRequest request,
            HttpContext httpContext,
            IAssistantSessionAuditSink auditSink,
            CancellationToken cancellationToken) =>
        {
            if (request.MaximumEntries is < 1 or > 1000)
            {
                return Results.BadRequest(new ApiErrorDto(
                    "invalid-audit-limit",
                    "The audit export limit must be between 1 and 1,000 entries."));
            }

            var context = TaskRequestContext.Require(httpContext);
            var entries = await auditSink.DrainAsync(
                context.TenantId.Value,
                context.AppUserId.Value,
                context.PrincipalId.Value,
                request.MaximumEntries,
                cancellationToken);
            return Results.Ok(entries.Select(ToDto));
        }).AddEndpointFilter<AntiforgeryValidationFilter>();

        group.MapGet("/tasks", async (
            HttpContext httpContext,
            OpenLoopsTaskApplication application,
            string? timeZoneId,
            CancellationToken cancellationToken) =>
        {
            var context = TaskRequestContext.Require(httpContext);
            var tasks = await application.ListAsync(context, cancellationToken);
            return Results.Ok(tasks.Select(task => ToDto(task, timeZoneId)));
        });

        group.MapPost("/assistant/proposals", async (
            AssistantTaskRequest request,
            HttpContext httpContext,
            OpenLoopsAssistantService assistant,
            CancellationToken cancellationToken) =>
        {
            var validation = ValidateAssistantRequest(request);
            if (validation is not null)
            {
                return Results.BadRequest(validation);
            }

            var result = await assistant.ProposeTaskAsync(
                TaskRequestContext.Require(httpContext),
                request.Message,
                MapHistory(request.History),
                cancellationToken);
            return result.ErrorCode is null
                ? Results.Ok(new AssistantTaskResponse(
                    result.Proposal is null ? null : ToDto(result.Proposal),
                    result.Message,
                    null))
                : SafeFailure(result.ErrorCode);
        }).AddEndpointFilter<AntiforgeryValidationFilter>();

        group.MapPost("/assistant/proposals/stream", async (
            AssistantTaskRequest request,
            HttpContext httpContext,
            OpenLoopsAssistantService assistant,
            CancellationToken cancellationToken) =>
        {
            var validation = ValidateAssistantRequest(request);
            if (validation is not null)
            {
                return Results.BadRequest(validation);
            }

            httpContext.Response.ContentType = "text/event-stream";
            httpContext.Response.Headers.CacheControl = "no-cache";
            httpContext.Response.Headers["X-Accel-Buffering"] = "no";
            await foreach (var update in assistant.ProposeTaskStreamingAsync(
                TaskRequestContext.Require(httpContext),
                request.Message,
                MapHistory(request.History),
                cancellationToken).ConfigureAwait(false))
            {
                var dto = new AssistantTaskStreamDto(
                    update.ContentDelta,
                    update.Proposal is null ? null : ToDto(update.Proposal),
                    update.IsFinal,
                    update.ErrorCode);
                await httpContext.Response.WriteAsync(
                    $"data: {System.Text.Json.JsonSerializer.Serialize(dto, System.Text.Json.JsonSerializerOptions.Web)}\n\n",
                    cancellationToken).ConfigureAwait(false);
                await httpContext.Response.Body.FlushAsync(
                    cancellationToken).ConfigureAwait(false);
            }

            return Results.Empty;
        }).AddEndpointFilter<AntiforgeryValidationFilter>();

        group.MapPost("/skills/{skillId}/proposals", async (
            string skillId,
            ManualSkillProposalRequest request,
            HttpContext httpContext,
            ManualSkillProposalService service,
            CancellationToken cancellationToken) =>
        {
            if (request?.Arguments is null)
            {
                return Results.BadRequest(new ApiErrorDto(
                    "invalid-request",
                    "Manual skill arguments are required."));
            }

            var result = await service.ProposeAsync(
                TaskRequestContext.Require(httpContext),
                skillId,
                request.Arguments,
                cancellationToken);
            if (result.Status == SkillResultStatus.Proposed
                && result.Proposal is not null
                && result.Output is JsonElement review)
            {
                return Results.Ok(new ManualSkillProposalResponse(
                    ToDto(result.Proposal),
                    review));
            }

            return result.Failure?.Code switch
            {
                "skill-not-declared" => Results.NotFound(new ApiErrorDto(
                    "skill-not-declared",
                    "The requested manual skill is not registered.")),
                _ when result.Status == SkillResultStatus.Invalid => Results.BadRequest(
                    new ApiErrorDto(
                        result.Failure?.Code ?? "invalid-request",
                        result.Failure?.Message ?? "The manual skill request is invalid.")),
                _ when result.Status == SkillResultStatus.Denied => Results.Json(
                    new ApiErrorDto(
                        result.Failure?.Code ?? "manual-skill-denied",
                        result.Failure?.Message
                        ?? "The manual skill request is not authorized."),
                    statusCode: StatusCodes.Status403Forbidden),
                _ when result.Status == SkillResultStatus.Failed => Results.Json(
                    new ApiErrorDto(
                        result.Failure?.Code ?? "manual-skill-failed",
                        result.Failure?.Message
                        ?? "The manual skill request could not be completed."),
                    statusCode: StatusCodes.Status503ServiceUnavailable),
                _ when result.Status == SkillResultStatus.Cancelled => Results.Json(
                    new ApiErrorDto(
                        result.Failure?.Code ?? "cancelled",
                        result.Failure?.Message
                        ?? "The manual skill request was cancelled."),
                    statusCode: StatusCodes.Status408RequestTimeout),
                _ => Results.Json(
                    new ApiErrorDto(
                        "manual-skill-failed",
                        "The manual skill request could not be completed."),
                    statusCode: StatusCodes.Status500InternalServerError),
            };
        }).AddEndpointFilter<AntiforgeryValidationFilter>();

        group.MapDelete("/skills/manual-proposals/{proposalId:guid}", async (
            Guid proposalId,
            HttpContext httpContext,
            OpenLoopsTaskApplication application,
            CancellationToken cancellationToken) =>
        {
            var deleted = await application.DeleteManualProposalAsync(
                TaskRequestContext.Require(httpContext),
                proposalId,
                cancellationToken);
            return deleted
                ? Results.NoContent()
                : Results.NotFound(new ApiErrorDto(
                    "manual-proposal-not-found",
                    "The unconfirmed manual proposal was not found or cannot be deleted."));
        }).AddEndpointFilter<AntiforgeryValidationFilter>();

        group.MapPost("/imports/local", async (
            HttpContext httpContext,
            OpenLoopsTaskApplication application,
            CancellationToken cancellationToken) =>
        {
            if (!httpContext.Request.HasFormContentType
                || httpContext.Request.ContentLength > 2 * 1024 * 1024)
            {
                return Results.BadRequest(new ApiErrorDto(
                    "invalid-import",
                    "Submit one .md, .markdown, .ics, or .eml file up to 1 MiB."));
            }

            var form = await httpContext.Request.ReadFormAsync(cancellationToken);
            if (form.Files.Count != 1
                || form.Files[0].Length is <= 0 or > 1024 * 1024)
            {
                return Results.BadRequest(new ApiErrorDto(
                    "invalid-import",
                    "Submit exactly one local file up to 1 MiB."));
            }

            var file = form.Files[0];
            await using var content = new MemoryStream();
            await file.CopyToAsync(content, cancellationToken);
            try
            {
                var proposals = await application.ImportLocalAsync(
                    TaskRequestContext.Require(httpContext),
                    new(
                        file.FileName,
                        file.ContentType,
                        content.ToArray()),
                    cancellationToken);
                return Results.Ok(new LocalImportResponse(
                    proposals.Select(ToDto).ToArray(),
                    "Imported proposals require individual confirmation. Nothing was saved."));
            }
            catch (InvalidDataException exception)
            {
                return Results.BadRequest(new ApiErrorDto(
                    "invalid-import",
                    exception.Message));
            }
        }).AddEndpointFilter<AntiforgeryValidationFilter>();

        group.MapPost("/tasks/manual", async (
            ManualTaskRequest request,
            HttpContext httpContext,
            OpenLoopsTaskApplication application,
            CancellationToken cancellationToken) =>
        {
            var validation = ValidateTaskInput(
                request.TaskId,
                request.IdempotencyKey,
                request.Title,
                request.Tags,
                request.RecurrenceRule,
                request.DueAt);
            if (validation is not null)
            {
                return Results.BadRequest(validation);
            }

            try
            {
                var result = await application.CreateManualAsync(
                    TaskRequestContext.Require(httpContext),
                    request.TaskId,
                    new(
                        request.Title,
                        request.Details,
                        request.DueAt,
                        request.Tags,
                        request.RecurrenceRule),
                    request.IdempotencyKey,
                    cancellationToken);
                return MutationResult(result);
            }
            catch (Exception exception) when (IsTaskInputException(exception))
            {
                return Results.BadRequest(InvalidTaskInput());
            }
        }).AddEndpointFilter<AntiforgeryValidationFilter>();

        group.MapPut("/tasks/{taskId:guid}", async (
            Guid taskId,
            UpdateTaskRequest request,
            HttpContext httpContext,
            OpenLoopsTaskApplication application,
            CancellationToken cancellationToken) =>
        {
            var validation = ValidateTaskInput(
                taskId,
                request.IdempotencyKey,
                request.Title,
                request.Tags,
                request.RecurrenceRule,
                request.DueAt);
            if (validation is not null || request.ExpectedVersion < 1)
            {
                return Results.BadRequest(validation
                    ?? new ApiErrorDto("invalid-request", "A valid version is required."));
            }

            try
            {
                var result = await application.UpdateAsync(
                    TaskRequestContext.Require(httpContext),
                    taskId,
                    request.ExpectedVersion,
                    new(
                        request.Title,
                        request.Details,
                        request.DueAt,
                        request.Tags,
                        request.RecurrenceRule),
                    request.IdempotencyKey,
                    cancellationToken);
                return MutationResult(result);
            }
            catch (Exception exception) when (IsTaskInputException(exception))
            {
                return Results.BadRequest(InvalidTaskInput());
            }
        }).AddEndpointFilter<AntiforgeryValidationFilter>();

        group.MapGet("/proposals/{proposalId:guid}", async (
            Guid proposalId,
            HttpContext httpContext,
            OpenLoopsTaskApplication application,
            CancellationToken cancellationToken) =>
        {
            var proposal = await application.GetProposalAsync(
                TaskRequestContext.Require(httpContext),
                proposalId,
                cancellationToken);
            return proposal is null ? Results.NotFound() : Results.Ok(ToDto(proposal));
        });

        group.MapPost("/proposals/{proposalId:guid}/confirm", async (
            Guid proposalId,
            ConfirmProposalRequest request,
            HttpContext httpContext,
            OpenLoopsTaskApplication application,
            CancellationToken cancellationToken) =>
        {
            var validation = ValidateMutation(request.ExpectedVersion, request.IdempotencyKey);
            if (validation is not null)
            {
                return Results.BadRequest(validation);
            }

            var result = await application.ConfirmAsync(
                TaskRequestContext.Require(httpContext),
                proposalId,
                request.ExpectedVersion,
                request.IdempotencyKey,
                cancellationToken);
            var response = new ProposalOutcomeDto(
                result.Outcome.ToString(),
                result.Task is null ? null : ToDto(result.Task),
                result.Proposal is null ? null : ToDto(result.Proposal));
            return result.Outcome switch
            {
                ProposalTransitionOutcome.Applied
                    or ProposalTransitionOutcome.IdempotentReplay => Results.Ok(response),
                ProposalTransitionOutcome.NotFound => Results.NotFound(),
                ProposalTransitionOutcome.Expired => Results.Conflict(response),
                ProposalTransitionOutcome.Denied => Results.Forbid(),
                _ => Results.Conflict(response),
            };
        }).AddEndpointFilter<AntiforgeryValidationFilter>();

        group.MapPost("/tasks/{taskId:guid}/complete", async (
            Guid taskId,
            CompleteTaskRequest request,
            HttpContext httpContext,
            OpenLoopsTaskApplication application,
            CancellationToken cancellationToken) =>
        {
            var validation = ValidateMutation(request.ExpectedVersion, request.IdempotencyKey);
            if (validation is not null)
            {
                return Results.BadRequest(validation);
            }

            try
            {
                var result = await application.CompleteAsync(
                    TaskRequestContext.Require(httpContext),
                    taskId,
                    request.ExpectedVersion,
                    request.IdempotencyKey,
                    cancellationToken);
                return MutationResult(result);
            }
            catch (Exception exception) when (IsTaskInputException(exception))
            {
                return Results.BadRequest(InvalidTaskInput());
            }
        }).AddEndpointFilter<AntiforgeryValidationFilter>();

        group.MapPost("/tasks/{taskId:guid}/reopen", async (
            Guid taskId,
            CompleteTaskRequest request,
            HttpContext httpContext,
            OpenLoopsTaskApplication application,
            CancellationToken cancellationToken) =>
        {
            var validation = ValidateMutation(request.ExpectedVersion, request.IdempotencyKey);
            if (validation is not null)
            {
                return Results.BadRequest(validation);
            }

            var result = await application.ReopenAsync(
                TaskRequestContext.Require(httpContext),
                taskId,
                request.ExpectedVersion,
                request.IdempotencyKey,
                cancellationToken);
            return MutationResult(result);
        }).AddEndpointFilter<AntiforgeryValidationFilter>();

        group.MapPost("/tasks/{taskId:guid}/wait", async (
            Guid taskId,
            CompleteTaskRequest request,
            HttpContext httpContext,
            OpenLoopsTaskApplication application,
            CancellationToken cancellationToken) =>
        {
            var validation = ValidateMutation(request.ExpectedVersion, request.IdempotencyKey);
            if (validation is not null)
            {
                return Results.BadRequest(validation);
            }

            var result = await application.WaitAsync(
                TaskRequestContext.Require(httpContext),
                taskId,
                request.ExpectedVersion,
                request.IdempotencyKey,
                cancellationToken);
            return MutationResult(result);
        }).AddEndpointFilter<AntiforgeryValidationFilter>();

        group.MapDelete("/tasks/{taskId:guid}", async (
            Guid taskId,
            long version,
            string idempotencyKey,
            HttpContext httpContext,
            OpenLoopsTaskApplication application,
            CancellationToken cancellationToken) =>
        {
            var validation = ValidateMutation(version, idempotencyKey);
            if (validation is not null)
            {
                return Results.BadRequest(validation);
            }

            var result = await application.DeleteAsync(
                TaskRequestContext.Require(httpContext),
                taskId,
                version,
                idempotencyKey,
                cancellationToken);
            return MutationResult(result);
        }).AddEndpointFilter<AntiforgeryValidationFilter>();

        group.MapGet("/export", async (
            HttpContext httpContext,
            OpenLoopsTaskApplication application,
            CancellationToken cancellationToken) =>
        {
            var export = await application.ExportAsync(
                TaskRequestContext.Require(httpContext),
                cancellationToken);
            return Results.Ok(new TaskExportDto(
                export.SchemaVersion,
                export.CreatedAtUtc,
                export.Tasks.Select(task => ToDto(task)).ToArray(),
                export.Exclusions));
        });

        return endpoints;
    }

    public sealed class AntiforgeryValidationFilter(IAntiforgery antiforgery) : IEndpointFilter
    {
        public async ValueTask<object?> InvokeAsync(
            EndpointFilterInvocationContext context,
            EndpointFilterDelegate next)
        {
            try
            {
                await antiforgery.ValidateRequestAsync(context.HttpContext);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.BadRequest(new ApiErrorDto(
                    "invalid-antiforgery-token",
                    "The request verification token is missing or expired."));
            }

            return await next(context);
        }
    }

    public static TaskDto ToDto(
        OpenLoopTask task,
        string? timeZoneId = null) =>
        new(
            task.Id,
            task.Version,
            task.Title,
            task.DisplayDetails,
            task.DueAt,
            task.Status switch
            {
                OpenLoopTaskStatus.Open => TaskStatusDto.Open,
                OpenLoopTaskStatus.WaitingFor => TaskStatusDto.WaitingFor,
                _ => TaskStatusDto.Completed,
            },
            task.SourceKind,
            task.SourceReference,
            task.CreatedAt,
            task.CompletedAt,
            task.Tags,
            task.RecurrenceRule,
            task.GetHorizon(
                DateTimeOffset.UtcNow,
                ResolveTimeZone(timeZoneId)) switch
            {
                OpenLoopTaskHorizon.Today => TaskHorizonDto.Today,
                OpenLoopTaskHorizon.Upcoming => TaskHorizonDto.Upcoming,
                OpenLoopTaskHorizon.WaitingFor => TaskHorizonDto.WaitingFor,
                OpenLoopTaskHorizon.Completed => TaskHorizonDto.Completed,
                _ => TaskHorizonDto.Inbox,
            });

    private static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId)
            || timeZoneId.Length > 128)
        {
            return TimeZoneInfo.Utc;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Utc;
        }
        catch (InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    public static TaskProposalDto ToDto(Proposal proposal) =>
        new(
            proposal.ProposalId,
            proposal.Version,
            proposal.State.ToString(),
            proposal.Operation.Operation,
            proposal.Operation.ResourceReference,
            proposal.Diff.BeforeCanonical,
            proposal.Diff.AfterCanonical,
            proposal.Operation.PayloadDigest,
            proposal.Source.Kind,
            proposal.Source.Reference,
            proposal.ExpiresAt,
            new(
                proposal.Purpose,
                OpenLoopsPolicy.ProposeCapability,
                true,
                "Creating a task changes your saved Open Loops data and requires confirmation."));

    private static IResult MutationResult(TaskMutationResult result)
    {
        var response = new TaskMutationOutcomeDto(
            result.Outcome.ToString(),
            result.Task is null ? null : ToDto(result.Task));
        return result.Outcome switch
        {
            TaskMutationOutcome.Applied or TaskMutationOutcome.IdempotentReplay =>
                Results.Ok(response),
            TaskMutationOutcome.NotFound => Results.NotFound(),
            TaskMutationOutcome.Denied => Results.Forbid(),
            _ => Results.Conflict(response),
        };
    }

    private static ApiErrorDto? ValidateAssistantRequest(AssistantTaskRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Message)
            || request.Message.Trim().Length > 500)
        {
            return new(
                "invalid-request",
                "Enter a task request between 1 and 500 characters.");
        }

        if (request.History is null
            || request.History.Count > 20
            || request.History.Any(turn =>
                string.IsNullOrWhiteSpace(turn.Role)
                || turn.Role is not ("user" or "assistant")
                || string.IsNullOrWhiteSpace(turn.Content)
                || turn.Content.Length > 2000))
        {
            return new(
                "invalid-request",
                "History must contain at most 20 user or assistant turns of 2,000 characters.");
        }

        return null;
    }

    private static AssistantMessage[] MapHistory(
        IReadOnlyList<AssistantTurnDto> history) =>
        history.Select(turn => new AssistantMessage(
            turn.Role switch
            {
                "user" => AssistantMessageRole.User,
                "assistant" => AssistantMessageRole.Assistant,
                _ => throw new ArgumentException(
                    "History role must be user or assistant.",
                    nameof(history)),
            },
            turn.Content)).ToArray();

    internal static async ValueTask<AssistantProviderDto> DescribeAssistantProviderAsync(
        IAssistantProvider provider,
        OpenLoopsOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(options);

        var capabilities = await provider
            .GetCapabilitiesAsync(cancellationToken)
            .ConfigureAwait(false);
        var deterministic = options.AssistantProvider == "deterministic";
        var extensionsAi = options.AssistantProvider == "microsoft-extensions-ai";
        var compatible = options.OpenAiCompatible;
        var configuredEndpointText = extensionsAi
            ? options.ExtensionsAi.Endpoint
            : compatible.Endpoint;
        var configuredEndpoint = Uri.TryCreate(
                configuredEndpointText,
                UriKind.Absolute,
                out var endpoint)
            ? endpoint
            : null;
        var ready = deterministic
            || extensionsAi
                && configuredEndpoint is not null
                && !string.IsNullOrWhiteSpace(options.ExtensionsAi.Model)
                && (configuredEndpoint.IsLoopback
                    || HasInitialExternalBudget(options.ExtensionsAi)
                        && HasExternalDisclosures(options.ExtensionsAi))
            || !extensionsAi
                && configuredEndpoint is not null
                && File.Exists(compatible.CredentialFile)
                && (configuredEndpoint.IsLoopback
                    || HasInitialExternalBudget(compatible));
        var disclosure = deterministic
            ? "Local deterministic test provider; no content leaves this process."
            : extensionsAi
                ? $"{options.ExtensionsAi.ProviderDisclosure} Retention: {options.ExtensionsAi.RetentionDisclosure}"
                : $"{compatible.ProviderDisclosure} Retention: {compatible.RetentionDisclosure}";
        return new(
            capabilities.Provider,
            capabilities.Model,
            options.AssistantProvider,
            ready,
            disclosure);
    }

    private static AssistantAuditEntryDto ToDto(
        AssistantSessionAuditEntry entry) =>
        new(
            entry.AuditId,
            entry.SessionId,
            entry.RequestId,
            entry.Event.ToString(),
            entry.RequestMode?.ToString(),
            entry.Status?.ToString(),
            entry.InputUnits,
            entry.OutputUnits,
            entry.ToolCount,
            entry.OccurredAt);

    private static ApiErrorDto? ValidateMutation(long version, string? idempotencyKey) =>
        version < 1 || string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length is < 8 or > 128
            ? new("invalid-request", "Version and a valid idempotency key are required.")
            : null;

    private static ApiErrorDto? ValidateTaskInput(
        Guid taskId,
        string? idempotencyKey,
        string? title,
        string[] tags,
        string? recurrenceRule,
        DateTimeOffset? dueAt)
    {
        if (taskId == Guid.Empty
            || string.IsNullOrWhiteSpace(idempotencyKey)
            || idempotencyKey.Length is < 8 or > 128
            || string.IsNullOrWhiteSpace(title)
            || title.Trim().Length > 200
            || tags.Length > 12
            || tags.Any(tag =>
                string.IsNullOrWhiteSpace(tag)
                || tag.Trim().TrimStart('#').Length is < 1 or > 32
                || tag.Trim().TrimStart('#').Any(character =>
                    !char.IsAsciiLetterOrDigit(character)
                    && character is not ('-' or '_')))
            || recurrenceRule?.Length > 512
            || !string.IsNullOrWhiteSpace(recurrenceRule) && dueAt is null)
        {
            return new(
                "invalid-request",
                "Task ID, title, idempotency key, tags, and recurrence must be valid. "
                + "Tags use 1-32 ASCII letters, digits, hyphens, or underscores.");
        }

        return null;
    }

    private static bool IsTaskInputException(Exception exception) =>
        exception is ArgumentException or FormatException or InvalidOperationException;

    private static ApiErrorDto InvalidTaskInput() =>
        new("invalid-request", "The task details or recurrence rule are invalid.");

    private static IResult SafeFailure(string code)
    {
        var status = code switch
        {
            "cancelled" => StatusCodes.Status408RequestTimeout,
            "not-authorized" => StatusCodes.Status403Forbidden,
            "invalid-task" => StatusCodes.Status400BadRequest,
            "provider-temporarily-unavailable" => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status502BadGateway,
        };
        var message = status switch
        {
            StatusCodes.Status408RequestTimeout => "The request was cancelled.",
            StatusCodes.Status403Forbidden => "The task proposal is not authorized.",
            StatusCodes.Status400BadRequest => "The task proposal is invalid.",
            StatusCodes.Status503ServiceUnavailable => "The assistant provider is temporarily unavailable.",
            _ => "The assistant could not create a proposal.",
        };
        return Results.Json(new ApiErrorDto(code, message), statusCode: status);
    }

    private static bool HasInitialExternalBudget(
        OpenAiCompatibleProviderOptions options)
    {
        try
        {
            return options.ApprovedExternalTotalUnits >= checked(
                options.MaximumInputUnits + options.MaximumOutputUnits);
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static bool HasInitialExternalBudget(
        ExtensionsAiProviderOptions options)
    {
        try
        {
            return options.ApprovedExternalTotalUnits >= checked(
                options.MaximumInputUnits + options.MaximumOutputUnits);
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static bool HasExternalDisclosures(
        ExtensionsAiProviderOptions options) =>
        !string.IsNullOrWhiteSpace(options.ProviderDisclosure)
        && !string.IsNullOrWhiteSpace(options.RetentionDisclosure)
        && !OpenLoopsServiceCollectionExtensions.IsLoopbackOnlyDisclosure(
            options.ProviderDisclosure,
            options.RetentionDisclosure);
}

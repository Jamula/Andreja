using Andreja.Modules.Identity;
using Andreja.Platform.Contracts.Assistant;
using Andreja.Platform.Contracts.Sharing;
using Andreja.Platform.Contracts.Skills;

namespace Andreja.Modules.OpenLoops;

public sealed class OpenLoopsAssistantService(
    IAssistantProvider assistantProvider,
    ISkillHost skillHost)
{
    private const int MaximumStreamingContentLength = 40_000;

    public async IAsyncEnumerable<AssistantTaskStreamResult> ProposeTaskStreamingAsync(
        TenantPrincipalContext context,
        string message,
        IReadOnlyList<AssistantMessage> history,
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken)
    {
        OpenLoopsPolicy.Require(context);
        ValidateRequest(message, history);

        var manifest = await skillHost.ResolveManifestAsync(
            OpenLoopsSkill.Manifest.SkillId,
            OpenLoopsSkill.Manifest.Version,
            cancellationToken).ConfigureAwait(false);
        if (manifest is null)
        {
            yield return new(null, null, true, "skill-unavailable");
            yield break;
        }

        var session = await assistantProvider.CreateSessionAsync(
            new(
                Guid.CreateVersion7(),
                new(
                    context.TenantId.Value,
                    context.AppUserId.Value,
                    context.PrincipalId.Value,
                    OpenLoopsPolicy.Purpose),
                manifest.Tools),
            cancellationToken).ConfigureAwait(false);
        AssistantStreamUpdate? final = null;
        await using (session.ConfigureAwait(false))
        {
            var contentLength = 0;
            await foreach (var update in session.CompleteStreamingAsync(
                new(
                    Guid.CreateVersion7(),
                    message.Trim(),
                    [OpenLoopsSkill.ProposeTaskTool],
                    history),
                cancellationToken).ConfigureAwait(false))
            {
                if (!string.IsNullOrEmpty(update.ContentDelta))
                {
                    if (update.ContentDelta.Length
                        > MaximumStreamingContentLength - contentLength)
                    {
                        await session.CancelAsync(CancellationToken.None).ConfigureAwait(false);
                        yield return new(null, null, true, "provider-response-too-large");
                        yield break;
                    }

                    contentLength += update.ContentDelta.Length;
                }

                if (update.IsFinal)
                {
                    if (!string.IsNullOrEmpty(update.ContentDelta))
                    {
                        yield return new(update.ContentDelta, null, false, null);
                    }

                    final = update;
                }
                else
                {
                    yield return new(update.ContentDelta, null, false, null);
                }
            }
        }

        if (final?.FinalStatus == AssistantResponseStatus.Cancelled)
        {
            yield return new(null, null, true, "cancelled");
            yield break;
        }

        if (final?.FinalStatus == AssistantResponseStatus.Failed
            || final is null)
        {
            yield return new(
                null,
                null,
                true,
                final?.Failure?.IsTransient == true
                    ? "provider-temporarily-unavailable"
                    : "provider-failed");
            yield break;
        }

        var call = final.ToolCalls.FirstOrDefault(tool =>
            string.Equals(
                tool.ToolName,
                OpenLoopsSkill.ProposeTaskTool,
                StringComparison.Ordinal));
        if (call is null || final.ToolCalls.Count != 1)
        {
            yield return new(null, null, true, "provider-did-not-propose-task");
            yield break;
        }

        var invocation = new SkillInvocation(
            manifest.SkillId,
            manifest.Version,
            call.ToolName,
            context.TenantId.Value,
            context.AppUserId.Value,
            context.PrincipalId.Value,
            OpenLoopsPolicy.Purpose,
            OpenLoopsPolicy.ProposeOperation,
            OpenLoopsPolicy.TaskDataClass,
            DisclosureLevel.Summary,
            OpenLoopsPolicy.ResourceReference,
            call.Arguments,
            Modules.Skills.InMemorySkillHost.ComputeManifestDigest(manifest));
        var skillResult = await skillHost.InvokeAsync(
            invocation,
            new(
                context.TenantId.Value,
                context.AppUserId.Value,
                context.PrincipalId.Value,
                OpenLoopsPolicy.Purpose,
                OpenLoopsSkill.CreateAuthorization(context)),
            cancellationToken).ConfigureAwait(false);
        yield return skillResult.Status switch
        {
            SkillResultStatus.Proposed when skillResult.Proposal is not null =>
                new(null, skillResult.Proposal, true, null),
            SkillResultStatus.Cancelled => new(null, null, true, "cancelled"),
            SkillResultStatus.Denied => new(null, null, true, "not-authorized"),
            SkillResultStatus.Invalid => new(null, null, true, "invalid-task"),
            _ => new(null, null, true, "skill-failed"),
        };
    }

    public async Task<AssistantTaskResult> ProposeTaskAsync(
        TenantPrincipalContext context,
        string message,
        CancellationToken cancellationToken = default)
        => await ProposeTaskAsync(
            context,
            message,
            [],
            cancellationToken).ConfigureAwait(false);

    public async Task<AssistantTaskResult> ProposeTaskAsync(
        TenantPrincipalContext context,
        string message,
        IReadOnlyList<AssistantMessage> history,
        CancellationToken cancellationToken)
    {
        OpenLoopsPolicy.Require(context);
        ValidateRequest(message, history);

        try
        {
            var manifest = await skillHost.ResolveManifestAsync(
                OpenLoopsSkill.Manifest.SkillId,
                OpenLoopsSkill.Manifest.Version,
                cancellationToken).ConfigureAwait(false);
            if (manifest is null)
            {
                return new(null, null, "skill-unavailable");
            }

            var sessionId = Guid.CreateVersion7();
            var session = await assistantProvider.CreateSessionAsync(
                new(
                    sessionId,
                    new(
                        context.TenantId.Value,
                        context.AppUserId.Value,
                        context.PrincipalId.Value,
                        OpenLoopsPolicy.Purpose),
                    manifest.Tools),
                cancellationToken).ConfigureAwait(false);
            AssistantResponse response;
            await using (session.ConfigureAwait(false))
            {
                response = await session.CompleteAsync(
                    new(
                        Guid.CreateVersion7(),
                        message.Trim(),
                        [OpenLoopsSkill.ProposeTaskTool],
                        history),
                    cancellationToken).ConfigureAwait(false);
            }

            if (response.Status == AssistantResponseStatus.Cancelled)
            {
                return new(null, null, "cancelled");
            }

            if (response.Status == AssistantResponseStatus.Failed)
            {
                return new(
                    null,
                    null,
                    response.Failure?.IsTransient == true
                        ? "provider-temporarily-unavailable"
                        : "provider-failed");
            }

            var call = response.ToolCalls.FirstOrDefault(tool =>
                string.Equals(tool.ToolName, OpenLoopsSkill.ProposeTaskTool, StringComparison.Ordinal));
            if (call is null || response.ToolCalls.Count != 1)
            {
                return new(null, response.Content, "provider-did-not-propose-task");
            }

            var invocation = new SkillInvocation(
                manifest.SkillId,
                manifest.Version,
                call.ToolName,
                context.TenantId.Value,
                context.AppUserId.Value,
                context.PrincipalId.Value,
                OpenLoopsPolicy.Purpose,
                OpenLoopsPolicy.ProposeOperation,
                OpenLoopsPolicy.TaskDataClass,
                DisclosureLevel.Summary,
                OpenLoopsPolicy.ResourceReference,
                call.Arguments,
                Modules.Skills.InMemorySkillHost.ComputeManifestDigest(manifest));
            var authorization = OpenLoopsSkill.CreateAuthorization(context);
            var skillResult = await skillHost.InvokeAsync(
                invocation,
                new(
                    context.TenantId.Value,
                    context.AppUserId.Value,
                    context.PrincipalId.Value,
                    OpenLoopsPolicy.Purpose,
                    authorization),
                cancellationToken).ConfigureAwait(false);

            return skillResult.Status switch
            {
                SkillResultStatus.Proposed when skillResult.Proposal is not null =>
                    new(skillResult.Proposal, response.Content, null),
                SkillResultStatus.Cancelled => new(null, null, "cancelled"),
                SkillResultStatus.Denied => new(null, null, "not-authorized"),
                SkillResultStatus.Invalid => new(null, null, "invalid-task"),
                _ => new(null, null, "skill-failed"),
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(null, null, "cancelled");
        }
    }

    private static void ValidateRequest(
        string message,
        IReadOnlyList<AssistantMessage>? history)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        if (message.Trim().Length > 500)
        {
            throw new ArgumentOutOfRangeException(
                nameof(message),
                "Maximum length is 500.");
        }

        if (history is not null
            && (history.Count > 20
                || history.Any(turn =>
                    turn.Role is not (AssistantMessageRole.User
                        or AssistantMessageRole.Assistant)
                    || string.IsNullOrWhiteSpace(turn.Content)
                    || turn.Content.Length > 2000)))
        {
            throw new ArgumentException(
                "History must contain at most 20 user or assistant turns of 2,000 characters.",
                nameof(history));
        }
    }
}

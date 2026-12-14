namespace Andreja.Platform.Contracts.Assistant;

public static class AssistantExecutionContextContract
{
    public static void RequireBoundContext(AssistantSessionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Context is not { } context
            || context.TenantId == Guid.Empty
            || context.AppUserId == Guid.Empty
            || context.PrincipalId == Guid.Empty
            || string.IsNullOrWhiteSpace(context.Purpose)
            || context.Purpose.Length > 128
            || context.Purpose.Any(char.IsControl))
        {
            throw new ArgumentException(
                "A complete tenant, user, principal, and purpose context is required.",
                nameof(request));
        }
    }
}

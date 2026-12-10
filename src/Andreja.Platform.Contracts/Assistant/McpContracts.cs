using Andreja.Platform.Contracts.Execution;
using Andreja.Platform.Contracts.Sharing;
using System.Text.Json;

namespace Andreja.Platform.Contracts.Assistant;

public sealed record McpToolDescriptor(
    string Name,
    string? Description,
    JsonElement InputSchema,
    bool ReadOnly,
    bool Destructive,
    bool OpenWorld);

public sealed record McpToolProposalRequest(
    string ServerId,
    string ToolName,
    IReadOnlyDictionary<string, JsonElement> Arguments,
    Guid TenantId,
    Guid AppUserId,
    Guid PrincipalId,
    string Purpose,
    string DataClass,
    IReadOnlyList<string> RequiredCapabilities,
    string Operation,
    DisclosureLevel RequestedDisclosure,
    DisclosureLevel DeclaredDisclosureCeiling,
    string ResourceReference,
    ExecutionAuthorizationContext Authorization);

public sealed record McpToolProposalResult(
    bool Accepted,
    string? DenialCode,
    Proposals.Proposal? Proposal);

public interface IMcpToolGateway
{
    ValueTask<IReadOnlyList<McpToolDescriptor>> ListToolsAsync(
        string serverId,
        CancellationToken cancellationToken);

    ValueTask<McpToolProposalResult> ProposeAsync(
        McpToolProposalRequest request,
        CancellationToken cancellationToken);
}

public interface IMcpToolCatalog
{
    ValueTask<IReadOnlyList<McpToolDescriptor>> ListToolsAsync(
        string serverId,
        CancellationToken cancellationToken);
}

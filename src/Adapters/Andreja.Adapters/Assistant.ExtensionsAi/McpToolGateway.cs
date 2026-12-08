using Andreja.Platform.Contracts.Assistant;
using Andreja.Platform.Contracts.Execution;
using Andreja.Platform.Contracts.Proposals;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using Andreja.Platform.Contracts.Sharing;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Andreja.Adapters.Assistant.ExtensionsAi;

public sealed class McpClientToolCatalog(
    IReadOnlyDictionary<string, McpClient> clients) : IMcpToolCatalog
{
    private readonly IReadOnlyDictionary<string, McpClient> clients =
        clients ?? throw new ArgumentNullException(nameof(clients));

    public async ValueTask<IReadOnlyList<McpToolDescriptor>> ListToolsAsync(
        string serverId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverId);
        cancellationToken.ThrowIfCancellationRequested();
        if (!clients.TryGetValue(serverId, out var client))
        {
            throw new KeyNotFoundException($"MCP server '{serverId}' is not allowlisted.");
        }

        var tools = await client.ListToolsAsync(
            (RequestOptions?)null,
            cancellationToken).ConfigureAwait(false);
        return tools.Select(tool => ToDescriptor(tool.ProtocolTool)).ToArray();
    }

    internal static McpToolDescriptor ToDescriptor(
        ModelContextProtocol.Protocol.Tool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        var annotations = tool.Annotations;
        return new(
            tool.Name,
            tool.Description,
            tool.InputSchema,
            annotations?.ReadOnlyHint ?? false,
            annotations?.DestructiveHint ?? true,
            annotations?.OpenWorldHint ?? true);
    }
}

public sealed class McpToolGateway(
    IMcpToolCatalog catalog,
    IExecutionAuthorizationEvaluator authorization,
    IProposalStore proposals,
    TimeProvider timeProvider,
    IReadOnlyDictionary<string, McpToolPolicy>? trustedPolicies = null) : IMcpToolGateway
{
    private readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web);

    public async ValueTask<IReadOnlyList<McpToolDescriptor>> ListToolsAsync(
        string serverId,
        CancellationToken cancellationToken)
    {
        var tools = await catalog.ListToolsAsync(
            serverId,
            cancellationToken).ConfigureAwait(false);
        return tools.Select(ValidateTool).ToArray();
    }

    public async ValueTask<McpToolProposalResult> ProposeAsync(
        McpToolProposalRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ServerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ToolName);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Purpose);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.DataClass);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ResourceReference);
        ArgumentNullException.ThrowIfNull(request.Arguments);
        ArgumentNullException.ThrowIfNull(request.RequiredCapabilities);
        cancellationToken.ThrowIfCancellationRequested();

        var tools = await ListToolsAsync(
            request.ServerId,
            cancellationToken).ConfigureAwait(false);
        var tool = tools.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, request.ToolName, StringComparison.Ordinal));
        if (tool is null)
        {
            return new(false, "mcp-tool-not-found", null);
        }

        var validation = McpToolSchema.Validate(tool, request.Arguments);
        if (validation is not null)
        {
            return new(false, validation, null);
        }

        var policyKey = PolicyKey(request.ServerId, request.ToolName);
        if (trustedPolicies is null
            || !trustedPolicies.TryGetValue(policyKey, out var trustedPolicy)
            || !trustedPolicy.Matches(request, tool))
        {
            return new(false, "mcp-tool-policy-not-allowed", null);
        }

        var decision = await authorization.EvaluateAsync(
            new(
                "mcp-tool",
                request.ServerId,
                "1",
                request.TenantId,
                request.AppUserId,
                request.PrincipalId,
                trustedPolicy.Purpose,
                trustedPolicy.RequiredCapabilities,
                trustedPolicy.Operation,
                trustedPolicy.DataClass,
                request.RequestedDisclosure,
                request.DeclaredDisclosureCeiling,
                request.ResourceReference,
                request.Authorization),
            cancellationToken).ConfigureAwait(false);
        if (!decision.Allowed)
        {
            return new(false, decision.Code, null);
        }

        var canonical = CanonicalPayload(request, tool, decision.EffectiveDisclosure);
        var now = CanonicalTimestamp(timeProvider.GetUtcNow());
        var proposal = new Proposal(
            Guid.CreateVersion7(),
            1,
            request.TenantId,
            request.PrincipalId,
            request.Purpose,
            new("mcp", $"{request.ServerId}/{request.ToolName}", request.PrincipalId),
            new(
                "mcp.call-tool",
                request.ResourceReference,
                canonical,
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))),
            new("{}", canonical),
            now,
            now.AddMinutes(10),
            ProposalState.Pending);
        if (!await proposals.TryCreateAsync(
                proposal,
                cancellationToken).ConfigureAwait(false))
        {
            return new(false, "proposal-conflict", null);
        }

        return new(true, null, proposal);
    }

    private static McpToolDescriptor ValidateTool(McpToolDescriptor tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (string.IsNullOrWhiteSpace(tool.Name)
            || tool.Name.Length > 256
            || tool.Description?.Length > 4000
            || McpToolSchema.ValidateSchema(tool.InputSchema) is not null)
        {
            throw new InvalidDataException("The MCP server returned an invalid tool definition.");
        }

        return tool;
    }

    private string CanonicalPayload(
        McpToolProposalRequest request,
        McpToolDescriptor tool,
        Andreja.Platform.Contracts.Sharing.DisclosureLevel? disclosure) =>
        JsonSerializer.Serialize(
            new
            {
                serverId = request.ServerId,
                toolName = request.ToolName,
                tool = new
                {
                    tool.ReadOnly,
                    tool.Destructive,
                    tool.OpenWorld,
                    inputSchema = tool.InputSchema,
                },
                arguments = new SortedDictionary<string, JsonElement>(
                    request.Arguments.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value,
                        StringComparer.Ordinal),
                    StringComparer.Ordinal),
                requestedDisclosure = request.RequestedDisclosure,
                effectiveDisclosure = disclosure,
            },
            json);

    private static DateTimeOffset CanonicalTimestamp(DateTimeOffset value) =>
        new(value.UtcTicks / TimeSpan.TicksPerMicrosecond
            * TimeSpan.TicksPerMicrosecond, TimeSpan.Zero);

    internal static string PolicyKey(string serverId, string toolName) =>
        $"{serverId}\0{toolName}";
}

public sealed record McpToolPolicy(
    string ServerId,
    string ToolName,
    string Purpose,
    string DataClass,
    IReadOnlyList<string> RequiredCapabilities,
    string Operation,
    string ResourceReferencePrefix,
    DisclosureLevel RequestedDisclosure,
    DisclosureLevel DeclaredDisclosureCeiling,
    bool ReadOnly,
    bool Destructive,
    bool OpenWorld)
{
    public bool Matches(
        McpToolProposalRequest request,
        McpToolDescriptor tool)
    {
        return string.Equals(ServerId, request.ServerId, StringComparison.Ordinal)
            && string.Equals(ToolName, request.ToolName, StringComparison.Ordinal)
            && string.Equals(Purpose, request.Purpose, StringComparison.Ordinal)
            && string.Equals(DataClass, request.DataClass, StringComparison.Ordinal)
            && string.Equals(Operation, request.Operation, StringComparison.Ordinal)
            && ResourceReferenceMatches(request.ResourceReference)
            && RequestedDisclosure == request.RequestedDisclosure
            && DeclaredDisclosureCeiling == request.DeclaredDisclosureCeiling
            && ReadOnly == tool.ReadOnly
            && Destructive == tool.Destructive
            && OpenWorld == tool.OpenWorld
            && new HashSet<string>(
                    RequiredCapabilities,
                    StringComparer.Ordinal)
                .SetEquals(request.RequiredCapabilities);
    }

    private bool ResourceReferenceMatches(string reference) =>
        string.IsNullOrEmpty(ResourceReferencePrefix)
        || reference.StartsWith(
            ResourceReferencePrefix,
            StringComparison.Ordinal);
}

internal static class McpToolSchema
{
    internal static string? Validate(
        McpToolDescriptor tool,
        IReadOnlyDictionary<string, JsonElement> arguments)
    {
        var schemaError = ValidateSchema(tool.InputSchema);
        if (schemaError is not null)
        {
            return schemaError;
        }

        if (arguments.Count > 128)
        {
            return "mcp-arguments-too-large";
        }

        var properties = tool.InputSchema.GetProperty("properties");
        var required = tool.InputSchema.TryGetProperty("required", out var requiredElement)
            ? requiredElement.EnumerateArray().Select(value => value.GetString()).ToArray()
            : [];
        if (required.Any(name =>
                string.IsNullOrWhiteSpace(name)
                || !arguments.TryGetValue(name, out _)))
        {
            return "mcp-arguments-required";
        }

        foreach (var (name, value) in arguments)
        {
            if (ContainsCredentialField(name, value))
            {
                return "mcp-arguments-credential-not-allowed";
            }

            if (!properties.TryGetProperty(name, out var property))
            {
                return "mcp-arguments-unknown";
            }

            if (!ValueMatchesSchema(value, property))
            {
                return "mcp-arguments-schema";
            }
        }

        return null;
    }

    internal static string? ValidateSchema(JsonElement schema)
    {
        if (schema.ValueKind != JsonValueKind.Object
            || !schema.TryGetProperty("type", out var type)
            || type.ValueKind != JsonValueKind.String
            || !string.Equals(type.GetString(), "object", StringComparison.Ordinal)
            || !schema.TryGetProperty("properties", out var properties)
            || properties.ValueKind != JsonValueKind.Object)
        {
            return "mcp-schema-invalid";
        }

        if (schema.TryGetProperty("required", out var required)
            && (required.ValueKind != JsonValueKind.Array
                || required.EnumerateArray().Any(item =>
                    item.ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(item.GetString()))))
        {
            return "mcp-schema-invalid";
        }

        foreach (var property in properties.EnumerateObject())
        {
            if (!IsSupportedSchema(property.Value))
            {
                return "mcp-schema-invalid";
            }
        }

        return null;
    }

    private static bool IsSupportedType(string? type) =>
        type is "string" or "number" or "integer" or "boolean" or "object" or "array"
            or "null";

    private static bool ContainsCredentialField(
        string name,
        JsonElement value)
    {
        if (IsCredentialField(name))
        {
            return true;
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in value.EnumerateObject())
            {
                if (ContainsCredentialField(property.Name, property.Value))
                {
                    return true;
                }
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                if (ContainsCredentialField(string.Empty, item))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsCredentialField(string name) =>
        name.Contains("authorization", StringComparison.OrdinalIgnoreCase)
        || name.Contains("credential", StringComparison.OrdinalIgnoreCase)
        || name.Contains("password", StringComparison.OrdinalIgnoreCase)
        || name.Contains("secret", StringComparison.OrdinalIgnoreCase)
        || name.Contains("token", StringComparison.OrdinalIgnoreCase)
        || name.Contains("api_key", StringComparison.OrdinalIgnoreCase)
        || name.Contains("apikey", StringComparison.OrdinalIgnoreCase);

    private static bool IsSupportedSchema(JsonElement schema)
    {
        if (schema.ValueKind != JsonValueKind.Object
            || !schema.TryGetProperty("type", out var typeElement)
            || typeElement.ValueKind != JsonValueKind.String
            || !IsSupportedType(typeElement.GetString()))
        {
            return false;
        }

        foreach (var property in schema.EnumerateObject())
        {
            if (property.Name is not (
                    "type"
                    or "properties"
                    or "required"
                    or "items"
                    or "additionalProperties"
                    or "enum"
                    or "minimum"
                    or "maximum"
                    or "exclusiveMinimum"
                    or "exclusiveMaximum"
                    or "minLength"
                    or "maxLength"
                    or "minItems"
                    or "maxItems"))
            {
                return false;
            }
        }

        var type = typeElement.GetString();
        if (type == "object"
            && schema.TryGetProperty("properties", out var properties))
        {
            if (properties.ValueKind != JsonValueKind.Object
                || properties.EnumerateObject().Any(property =>
                    !IsSupportedSchema(property.Value)))
            {
                return false;
            }

            if (schema.TryGetProperty("required", out var required))
            {
                if (required.ValueKind != JsonValueKind.Array
                    || required.EnumerateArray().Any(item =>
                        item.ValueKind != JsonValueKind.String
                        || !properties.TryGetProperty(
                            item.GetString() ?? string.Empty,
                            out _)))
                {
                    return false;
                }
            }

            if (schema.TryGetProperty("additionalProperties", out var additional)
                && additional.ValueKind is not (
                    JsonValueKind.True
                    or JsonValueKind.False)
                && !IsSupportedSchema(additional))
            {
                return false;
            }
        }

        if (type == "array"
            && schema.TryGetProperty("items", out var items)
            && !IsSupportedSchema(items))
        {
            return false;
        }

        if (schema.TryGetProperty("enum", out var enumValues)
            && (enumValues.ValueKind != JsonValueKind.Array
                || !enumValues.EnumerateArray().Any()))
        {
            return false;
        }

        return true;
    }

    private static bool ValueMatchesSchema(
        JsonElement value,
        JsonElement schema)
    {
        if (!schema.TryGetProperty("type", out var typeElement)
            || !ValueMatchesType(value, typeElement.GetString()))
        {
            return false;
        }

        if (schema.TryGetProperty("enum", out var enumValues)
            && !enumValues.EnumerateArray().Any(candidate =>
                string.Equals(
                    candidate.GetRawText(),
                    value.GetRawText(),
                    StringComparison.Ordinal)))
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            var properties = schema.TryGetProperty("properties", out var propertyMap)
                ? propertyMap
                : default;
            var required = schema.TryGetProperty("required", out var requiredElement)
                ? requiredElement.EnumerateArray()
                    .Select(item => item.GetString())
                    .OfType<string>()
                    .ToHashSet(StringComparer.Ordinal)
                : [];
            if (required.Any(name => !value.TryGetProperty(name, out _)))
            {
                return false;
            }

            var allowAdditional = !schema.TryGetProperty(
                    "additionalProperties",
                    out var additional)
                || additional.ValueKind != JsonValueKind.False;
            foreach (var property in value.EnumerateObject())
            {
                if (properties.ValueKind == JsonValueKind.Object
                    && properties.TryGetProperty(property.Name, out var propertySchema))
                {
                    if (!ValueMatchesSchema(property.Value, propertySchema))
                    {
                        return false;
                    }
                }
                else if (!allowAdditional)
                {
                    return false;
                }
            }

            return true;
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            var count = value.GetArrayLength();
            if (schema.TryGetProperty("minItems", out var minItems)
                && count < minItems.GetInt32()
                || schema.TryGetProperty("maxItems", out var maxItems)
                && count > maxItems.GetInt32())
            {
                return false;
            }

            return !schema.TryGetProperty("items", out var items)
                || value.EnumerateArray().All(item => ValueMatchesSchema(item, items));
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString() ?? string.Empty;
            return (!schema.TryGetProperty("minLength", out var minimum)
                    || text.Length >= minimum.GetInt32())
                && (!schema.TryGetProperty("maxLength", out var maximum)
                    || text.Length <= maximum.GetInt32());
        }

        if (value.ValueKind == JsonValueKind.Number
            && value.TryGetDecimal(out var number))
        {
            return (!schema.TryGetProperty("minimum", out var minimum)
                    || number >= minimum.GetDecimal())
                && (!schema.TryGetProperty("maximum", out var maximum)
                    || number <= maximum.GetDecimal())
                && (!schema.TryGetProperty("exclusiveMinimum", out var exclusiveMinimum)
                    || number > exclusiveMinimum.GetDecimal())
                && (!schema.TryGetProperty("exclusiveMaximum", out var exclusiveMaximum)
                    || number < exclusiveMaximum.GetDecimal());
        }

        return true;
    }

    private static bool ValueMatchesType(JsonElement value, string? type) =>
        type switch
        {
            "string" => value.ValueKind == JsonValueKind.String,
            "number" => value.ValueKind == JsonValueKind.Number,
            "integer" => value.ValueKind == JsonValueKind.Number
                && value.TryGetInt64(out _),
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "object" => value.ValueKind == JsonValueKind.Object,
            "array" => value.ValueKind == JsonValueKind.Array,
            "null" => value.ValueKind == JsonValueKind.Null,
            _ => false,
        };
}

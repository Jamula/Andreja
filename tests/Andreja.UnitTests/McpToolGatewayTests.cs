using Andreja.Adapters.Assistant.ExtensionsAi;
using Andreja.Modules.Execution;
using Andreja.Platform.Contracts.Assistant;
using Andreja.Platform.Contracts.Execution;
using Andreja.Platform.Contracts.Proposals;
using Andreja.Platform.Contracts.Sharing;
using ModelContextProtocol.Protocol;
using System.Text.Json;

namespace Andreja.UnitTests;

[TestClass]
public sealed class McpToolGatewayTests
{
    private static readonly string[] RequiredCapabilities =
        [ExecutionContractFixture.Capability];
    private static readonly string[] RequiredFields = ["title"];
    private static readonly string[] NestedPriorityRequired = ["priority"];
    private static readonly string[] NestedPayloadRequired = ["title", "payload"];

    [TestMethod]
    public void OfficialMcpAnnotationsUseConservativeSecurityDefaults()
    {
        var unspecified = new Tool
        {
            Name = "inspect",
            Description = "Inspect data.",
            InputSchema = JsonSerializer.SerializeToElement(new
            {
                type = "object",
                properties = new { },
            }),
        };
        var annotated = new Tool
        {
            Name = "lookup",
            Description = "Lookup data.",
            InputSchema = unspecified.InputSchema,
            Annotations = new()
            {
                ReadOnlyHint = true,
                DestructiveHint = false,
                OpenWorldHint = false,
            },
        };

        var conservative = McpClientToolCatalog.ToDescriptor(unspecified);
        var explicitDescriptor = McpClientToolCatalog.ToDescriptor(annotated);

        Assert.IsFalse(conservative.ReadOnly);
        Assert.IsTrue(conservative.Destructive);
        Assert.IsTrue(conservative.OpenWorld);
        Assert.IsTrue(explicitDescriptor.ReadOnly);
        Assert.IsFalse(explicitDescriptor.Destructive);
        Assert.IsFalse(explicitDescriptor.OpenWorld);
    }

    [TestMethod]
    public async Task AuthorizedToolCallCreatesOnlyAPendingProposal()
    {
        var catalog = new RecordingCatalog([ValidTool()]);
        var proposals = new RecordingProposalStore();
        var audit = new RecordingAuditSink();
        var gateway = new McpToolGateway(
            catalog,
            new ExecutionAuthorizationEvaluator(audit),
            proposals,
            TimeProvider.System,
            TrustedPolicies());

        var result = await gateway.ProposeAsync(
            Request("propose"),
            CancellationToken.None);

        Assert.IsTrue(result.Accepted);
        Assert.IsNotNull(result.Proposal);
        Assert.AreEqual(ProposalState.Pending, result.Proposal.State);
        Assert.AreEqual("mcp.call-tool", result.Proposal.Operation.Operation);
        Assert.AreEqual(1, catalog.ListCalls);
        Assert.HasCount(1, proposals.Created);
        Assert.HasCount(1, audit.Entries);
        StringAssert.Contains(
            result.Proposal.Operation.CanonicalPayload,
            "Review task");
        StringAssert.Contains(
            result.Proposal.Operation.CanonicalPayload,
            "\"destructive\":true");
    }

    [TestMethod]
    public async Task DeniedAuthorizationNeverCreatesAProposal()
    {
        var proposals = new RecordingProposalStore();
        var gateway = new McpToolGateway(
            new RecordingCatalog([ValidTool()]),
            new ExecutionAuthorizationEvaluator(new RecordingAuditSink()),
            proposals,
            TimeProvider.System,
            TrustedPolicies(operation: "not-authorized"));

        var result = await gateway.ProposeAsync(
            Request("propose", "not-authorized"),
            CancellationToken.None);

        Assert.IsFalse(result.Accepted);
        Assert.AreEqual("operation-denied", result.DenialCode);
        Assert.IsEmpty(proposals.Created);
    }

    [TestMethod]
    public async Task MalformedSchemaAndUnknownArgumentsFailBeforeAuthorization()
    {
        var authorization = new RecordingEvaluator();
        var proposals = new RecordingProposalStore();
        var malformed = ValidTool() with
        {
            InputSchema = JsonSerializer.SerializeToElement(new
            {
                type = "array",
            }),
        };
        var gateway = new McpToolGateway(
            new RecordingCatalog([malformed]),
            authorization,
            proposals,
            TimeProvider.System,
            TrustedPolicies());

        await Assert.ThrowsExactlyAsync<InvalidDataException>(async () =>
            await gateway.ProposeAsync(Request("propose"), CancellationToken.None));
        Assert.AreEqual(0, authorization.Calls);
        Assert.IsEmpty(proposals.Created);

        var validGateway = new McpToolGateway(
            new RecordingCatalog([ValidTool()]),
            authorization,
            proposals,
            TimeProvider.System,
            TrustedPolicies());
        var result = await validGateway.ProposeAsync(
            Request("propose") with
            {
                Arguments = new Dictionary<string, JsonElement>
                {
                    ["title"] = JsonSerializer.SerializeToElement("Review task"),
                    ["unknown"] = JsonSerializer.SerializeToElement(true),
                },
            },
            CancellationToken.None);
        Assert.IsFalse(result.Accepted);
        Assert.AreEqual("mcp-arguments-unknown", result.DenialCode);
        Assert.AreEqual(0, authorization.Calls);

        var credentialResult = await validGateway.ProposeAsync(
            Request("propose") with
            {
                Arguments = new Dictionary<string, JsonElement>
                {
                    ["title"] = JsonSerializer.SerializeToElement("Review task"),
                    ["access_token"] = JsonSerializer.SerializeToElement("not-allowed"),
                },
            },
            CancellationToken.None);
        Assert.IsFalse(credentialResult.Accepted);
        Assert.AreEqual(
            "mcp-arguments-credential-not-allowed",
            credentialResult.DenialCode);

        var nestedCredential = await validGateway.ProposeAsync(
            Request("propose") with
            {
                Arguments = new Dictionary<string, JsonElement>
                {
                    ["title"] = JsonSerializer.SerializeToElement("Review task"),
                    ["payload"] = JsonSerializer.SerializeToElement(new
                    {
                        nested = new[] { new { api_key = "not-allowed" } },
                    }),
                },
            },
            CancellationToken.None);
        Assert.AreEqual(
            "mcp-arguments-credential-not-allowed",
            nestedCredential.DenialCode);
    }

    [TestMethod]
    public async Task TrustedToolPolicyRejectsCallerSuppliedRequirementChanges()
    {
        var gateway = new McpToolGateway(
            new RecordingCatalog([ValidTool()]),
            new RecordingEvaluator(),
            new RecordingProposalStore(),
            TimeProvider.System,
            TrustedPolicies());

        var result = await gateway.ProposeAsync(
            Request("propose") with
            {
                Operation = "destructive-unreviewed",
                DataClass = "credentials",
            },
            CancellationToken.None);

        Assert.IsFalse(result.Accepted);
        Assert.AreEqual("mcp-tool-policy-not-allowed", result.DenialCode);
    }

    [TestMethod]
    public async Task NestedSchemaConstraintsRejectInvalidArguments()
    {
        var tool = ValidTool() with
        {
            InputSchema = JsonSerializer.SerializeToElement(new
            {
                type = "object",
                properties = new
                {
                    title = new { type = "string", minLength = 3 },
                    payload = new
                    {
                        type = "object",
                        properties = new
                        {
                            priority = new
                            {
                                type = "integer",
                                minimum = 1,
                                maximum = 5,
                            },
                        },
                        required = NestedPriorityRequired,
                        additionalProperties = false,
                    },
                },
                required = NestedPayloadRequired,
                additionalProperties = false,
            }),
        };
        var evaluator = new RecordingEvaluator();
        var gateway = new McpToolGateway(
            new RecordingCatalog([tool]),
            evaluator,
            new RecordingProposalStore(),
            TimeProvider.System,
            TrustedPolicies());

        var result = await gateway.ProposeAsync(
            Request("propose") with
            {
                Arguments = new Dictionary<string, JsonElement>
                {
                    ["title"] = JsonSerializer.SerializeToElement("ab"),
                    ["payload"] = JsonSerializer.SerializeToElement(new
                    {
                        priority = 10,
                    }),
                },
            },
            CancellationToken.None);

        Assert.IsFalse(result.Accepted);
        Assert.AreEqual("mcp-arguments-schema", result.DenialCode);
        Assert.AreEqual(0, evaluator.Calls);
    }

    [TestMethod]
    public async Task ProposalSelectsRequestedToolBeforeValidatingOtherDefinitions()
    {
        var malformed = ValidTool() with
        {
            Name = "unsupported",
            InputSchema = JsonSerializer.SerializeToElement(new
            {
                type = "array",
            }),
        };
        var gateway = new McpToolGateway(
            new RecordingCatalog([malformed, ValidTool()]),
            new RecordingEvaluator(),
            new RecordingProposalStore(),
            TimeProvider.System,
            TrustedPolicies());

        var result = await gateway.ProposeAsync(
            Request("propose"),
            CancellationToken.None);

        Assert.IsTrue(result.Accepted);
        Assert.IsNotNull(result.Proposal);
    }

    [TestMethod]
    public async Task ToolSchemaRejectsNestedCredentialFields()
    {
        var tool = ValidTool() with
        {
            InputSchema = JsonSerializer.SerializeToElement(new
            {
                type = "object",
                properties = new
                {
                    payload = new
                    {
                        type = "object",
                        properties = new
                        {
                            access_token = new { type = "string" },
                        },
                    },
                },
                additionalProperties = false,
            }),
        };
        var gateway = new McpToolGateway(
            new RecordingCatalog([tool]),
            new RecordingEvaluator(),
            new RecordingProposalStore(),
            TimeProvider.System,
            TrustedPolicies());

        await Assert.ThrowsExactlyAsync<InvalidDataException>(() =>
            gateway.ProposeAsync(
                Request("propose") with
                {
                    Arguments = new Dictionary<string, JsonElement>
                    {
                        ["payload"] = JsonSerializer.SerializeToElement(new
                        {
                            access_token = "not-allowed",
                        }),
                    },
                },
                CancellationToken.None).AsTask());
    }

    private static Dictionary<string, McpToolPolicy> TrustedPolicies(
        string operation = ExecutionContractFixture.Operation) =>
        new Dictionary<string, McpToolPolicy>(StringComparer.Ordinal)
        {
            [McpToolGateway.PolicyKey("local.review", "propose")] = new(
                "local.review",
                "propose",
                ExecutionContractFixture.Purpose,
                ExecutionContractFixture.DataClass,
                RequiredCapabilities,
                operation,
                ExecutionContractFixture.Resource,
                DisclosureLevel.Summary,
                DisclosureLevel.Summary,
                ReadOnly: false,
                Destructive: true,
                OpenWorld: true),
        };

    private static McpToolDescriptor ValidTool() =>
        new(
            "propose",
            "Propose an operation.",
            JsonSerializer.SerializeToElement(new
            {
                type = "object",
                properties = new
                {
                    title = new { type = "string" },
                },
                required = RequiredFields,
                additionalProperties = false,
            }),
            ReadOnly: false,
            Destructive: true,
            OpenWorld: true);

    private static McpToolProposalRequest Request(
        string toolName,
        string? operation = null) =>
        new(
            "local.review",
            toolName,
            new Dictionary<string, JsonElement>
            {
                ["title"] = JsonSerializer.SerializeToElement("Review task"),
            },
            ExecutionContractFixture.TenantId,
            ExecutionContractFixture.AppUserId,
            ExecutionContractFixture.PrincipalId,
            ExecutionContractFixture.Purpose,
            ExecutionContractFixture.DataClass,
            RequiredCapabilities,
            operation ?? ExecutionContractFixture.Operation,
            DisclosureLevel.Summary,
            DisclosureLevel.Summary,
            ExecutionContractFixture.Resource,
            ExecutionContractFixture.Authorization());

    private sealed class RecordingCatalog(
        IReadOnlyList<McpToolDescriptor> tools) : IMcpToolCatalog
    {
        public int ListCalls { get; private set; }

        public ValueTask<IReadOnlyList<McpToolDescriptor>> ListToolsAsync(
            string serverId,
            CancellationToken cancellationToken)
        {
            ListCalls++;
            return ValueTask.FromResult(tools);
        }
    }

    private sealed class RecordingEvaluator : IExecutionAuthorizationEvaluator
    {
        public int Calls { get; private set; }

        public ValueTask<ExecutionAuthorizationDecision> EvaluateAsync(
            ExecutionAuthorizationRequest request,
            CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.FromResult(
                new ExecutionAuthorizationDecision(
                    true,
                    "authorized",
                    DisclosureLevel.Summary));
        }
    }

    private sealed class RecordingProposalStore : IProposalStore
    {
        public List<Proposal> Created { get; } = [];

        public ValueTask<bool> TryCreateAsync(
            Proposal proposal,
            CancellationToken cancellationToken)
        {
            Created.Add(proposal);
            return ValueTask.FromResult(true);
        }

        public ValueTask<Proposal?> GetAsync(
            Guid tenantId,
            Guid proposalId,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<Proposal?>(
                Created.SingleOrDefault(proposal => proposal.ProposalId == proposalId));

        public ValueTask<ProposalTransitionResult> TryTransitionAsync(
            ProposalTransitionRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask PurgeTaskContentAsync(
            Guid tenantId,
            Guid actorId,
            string resourceReference,
            CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public ValueTask<bool> PurgeUnconfirmedManualProposalAsync(
            Guid tenantId,
            Guid actorId,
            Guid proposalId,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(false);
    }

    private sealed class RecordingAuditSink : IExecutionAuditSink
    {
        public List<ExecutionAuditEntry> Entries { get; } = [];

        public ValueTask AppendAsync(
            ExecutionAuditEntry entry,
            CancellationToken cancellationToken)
        {
            Entries.Add(entry);
            return ValueTask.CompletedTask;
        }
    }
}

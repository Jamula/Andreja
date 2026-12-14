using System.Security.Cryptography;
using System.Text;

namespace Andreja.Platform.Contracts.Proposals;

public static class ProposalRedaction
{
    public const string CanonicalPayload = "{\"redacted\":true}";

    public static string PayloadDigest { get; } =
        Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalPayload)));

    public static Proposal Apply(Proposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        return proposal with
        {
            Operation = proposal.Operation with
            {
                CanonicalPayload = CanonicalPayload,
                PayloadDigest = PayloadDigest,
            },
            Diff = new("{}", CanonicalPayload),
        };
    }

    public static Proposal CancelAndApply(Proposal proposal)
    {
        var redacted = Apply(proposal);
        return redacted with
        {
            Version = proposal.Version + 1,
            State = ProposalState.Cancelled,
        };
    }

    public static bool IsRedacted(Proposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        return string.Equals(
                proposal.Operation.Operation,
                "open-loops.create-task",
                StringComparison.Ordinal)
            && string.Equals(
                proposal.Operation.CanonicalPayload,
                CanonicalPayload,
                StringComparison.Ordinal);
    }
}

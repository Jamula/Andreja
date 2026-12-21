namespace Andreja.Modules.Proposals;

public sealed class ProposalPersistenceException : InvalidOperationException
{
    public ProposalPersistenceException(string message)
        : base(message)
    {
    }

    public ProposalPersistenceException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

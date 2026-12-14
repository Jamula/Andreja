namespace Andreja.Modules.Metering;

public sealed class TenantUsagePublicationException(
    string? message,
    Exception? innerException) : InvalidOperationException(
        message ?? CommittedMessage,
        innerException)
{
    public const string CommittedMessage =
        "The process-local usage reading was committed, but aggregate publication failed. "
        + "Do not retry the same logical usage event.";

    public TenantUsagePublicationException()
        : this(CommittedMessage, null)
    {
    }

    public TenantUsagePublicationException(string? message)
        : this(message ?? CommittedMessage, null)
    {
    }

    public TenantUsagePublicationException(Exception innerException)
        : this(CommittedMessage, innerException)
    {
    }
}

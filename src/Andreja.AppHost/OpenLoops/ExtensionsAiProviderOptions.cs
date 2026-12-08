using System.ComponentModel.DataAnnotations;

namespace Andreja.AppHost.OpenLoops;

public sealed class ExtensionsAiProviderOptions
{
    public string Endpoint { get; init; } = "http://127.0.0.1:11434/v1";

    public string Model { get; init; } = string.Empty;

    [Range(1, 300)]
    public int TimeoutSeconds { get; init; } = 30;

    [Required]
    public string ProviderDisclosure { get; init; } =
        "An operator-registered IChatClient receives the submitted task request.";

    [Required]
    public string RetentionDisclosure { get; init; } =
        "For the local profile, content remains on the operator-controlled host.";

    [Range(1, long.MaxValue)]
    public long MaximumInputUnits { get; init; } = 10_000;

    [Range(1, long.MaxValue)]
    public long MaximumOutputUnits { get; init; } = 2_000;

    [Range(0, long.MaxValue)]
    public long ApprovedExternalTotalUnits { get; init; }
}

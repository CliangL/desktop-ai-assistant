namespace DesktopAiAssistant.Models;

public sealed record AiModelInfo
{
    public required string Id { get; init; }

    public string? OwnedBy { get; init; }

    public long? Created { get; init; }

    public bool SupportsVision { get; init; }
}

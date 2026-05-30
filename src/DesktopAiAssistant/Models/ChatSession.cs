namespace DesktopAiAssistant.Models;

public sealed record ChatSession
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public string Title { get; init; } = "新会话";

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;

    public string? LastMessagePreview { get; init; }

    public int MessageCount { get; init; }
}

namespace DesktopAiAssistant.Models;

public sealed record ChatMessage
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public string SessionId { get; init; } = string.Empty;

    public ChatMessageRole Role { get; init; } = ChatMessageRole.User;

    public string Content { get; init; } = string.Empty;

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    public IReadOnlyList<ChatAttachment> Attachments { get; init; } = Array.Empty<ChatAttachment>();
}

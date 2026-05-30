namespace DesktopAiAssistant.Models;

public sealed record ChatAttachment
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public string MessageId { get; init; } = string.Empty;

    public string FileName { get; init; } = string.Empty;

    public string LocalPath { get; init; } = string.Empty;

    public string? ContentType { get; init; }

    public long SizeBytes { get; init; }

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

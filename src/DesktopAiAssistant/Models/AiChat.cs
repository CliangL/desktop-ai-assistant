using System.Collections.Generic;

namespace DesktopAiAssistant.Models;

public enum AiChatRole
{
    System,
    User,
    Assistant,
    Tool
}

public sealed record AiChatMessage
{
    public AiChatRole Role { get; init; } = AiChatRole.User;

    public string? Text { get; init; }

    public IReadOnlyList<AttachmentContent> Attachments { get; init; } = Array.Empty<AttachmentContent>();
}

public sealed record AiChatRequest
{
    public required string Model { get; init; }

    public IReadOnlyList<AiChatMessage> Messages { get; init; } = Array.Empty<AiChatMessage>();

    public double? Temperature { get; init; }

    public double? TopP { get; init; }

    public int? MaxTokens { get; init; }

    public bool Stream { get; init; } = true;

    public string? User { get; init; }

    public IDictionary<string, object?> ExtraParameters { get; init; } = new Dictionary<string, object?>();
}

public sealed record AiChatStreamDelta
{
    public string? Content { get; init; }

    public string? ReasoningContent { get; init; }

    public bool IsDone { get; init; }

    public string? FinishReason { get; init; }

    public string? RawJson { get; init; }
}

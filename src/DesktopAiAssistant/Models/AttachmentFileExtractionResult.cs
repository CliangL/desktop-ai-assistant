namespace DesktopAiAssistant.Models;

public sealed record AttachmentFileExtractionResult
{
    public required AttachmentContent Content { get; init; }

    public bool IsSuccess { get; init; } = true;

    public string? ErrorMessage { get; init; }

    public static AttachmentFileExtractionResult Success(AttachmentContent content)
        => new()
        {
            Content = content,
            IsSuccess = true
        };

    public static AttachmentFileExtractionResult Failure(string fileName, string message, string? mimeType = null)
        => new()
        {
            Content = AttachmentContent.FromText(fileName, string.Empty, mimeType, message),
            IsSuccess = false,
            ErrorMessage = message
        };
}

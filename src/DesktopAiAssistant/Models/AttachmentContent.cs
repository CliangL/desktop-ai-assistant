namespace DesktopAiAssistant.Models;

public enum AttachmentContentKind
{
    Text,
    Image
}

public sealed record AttachmentContent
{
    public required AttachmentContentKind Kind { get; init; }

    public required string FileName { get; init; }

    public string? MimeType { get; init; }

    public string? Text { get; init; }

    public string? DataUrl { get; init; }

    public string? Message { get; init; }

    public static AttachmentContent FromText(string fileName, string text, string? mimeType = null, string? message = null)
        => new()
        {
            Kind = AttachmentContentKind.Text,
            FileName = fileName,
            MimeType = mimeType,
            Text = text,
            Message = message
        };

    public static AttachmentContent FromImage(string fileName, string dataUrl, string mimeType)
        => new()
        {
            Kind = AttachmentContentKind.Image,
            FileName = fileName,
            MimeType = mimeType,
            DataUrl = dataUrl
        };
}

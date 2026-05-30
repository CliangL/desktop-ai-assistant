namespace DesktopAiAssistant.ViewModels;

public sealed class ChatMessageViewModel
{
    public required string Role { get; init; }

    public required string Content { get; set; }

    public string TimeText { get; init; } = DateTime.Now.ToString("HH:mm");

    public bool IsAssistant => Role.Equals("assistant", StringComparison.OrdinalIgnoreCase);
}

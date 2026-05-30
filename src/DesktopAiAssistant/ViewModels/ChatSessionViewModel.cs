using DesktopAiAssistant.Models;

namespace DesktopAiAssistant.ViewModels;

public sealed class ChatSessionViewModel
{
    public ChatSessionViewModel(ChatSession session)
    {
        Session = session;
    }

    public ChatSession Session { get; }

    public string Id => Session.Id;

    public string Title => Session.Title;

    public string Preview => string.IsNullOrWhiteSpace(Session.LastMessagePreview)
        ? $"{Session.MessageCount} messages"
        : Session.LastMessagePreview;

    public override string ToString()
    {
        return Title;
    }
}

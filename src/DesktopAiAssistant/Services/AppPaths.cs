using System.IO;

namespace DesktopAiAssistant.Services;

public static class AppPaths
{
    public const string ApplicationFolderName = "DesktopAiAssistant";

    public static string AppDataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        ApplicationFolderName);

    public static string DatabasePath { get; } = Path.Combine(AppDataDirectory, "desktop-ai-assistant.db");

    public static string AttachmentsDirectory { get; } = Path.Combine(AppDataDirectory, "attachments");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(AppDataDirectory);
        Directory.CreateDirectory(AttachmentsDirectory);
    }
}

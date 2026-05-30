using Microsoft.Win32;

namespace DesktopAiAssistant.Services;

public sealed class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string DefaultValueName = "DesktopAiAssistant";

    private readonly string _valueName;

    public StartupService()
        : this(DefaultValueName)
    {
    }

    public StartupService(string valueName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(valueName);
        _valueName = valueName;
    }

    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(_valueName) is string value && !string.IsNullOrWhiteSpace(value);
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            Enable();
        }
        else
        {
            Disable();
        }
    }

    public void Enable()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
            ?? throw new InvalidOperationException("Could not open the current user's Run registry key.");

        key.SetValue(_valueName, QuotePath(Environment.ProcessPath ?? GetFallbackExecutablePath()), RegistryValueKind.String);
    }

    public void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(_valueName, throwOnMissingValue: false);
    }

    private static string GetFallbackExecutablePath()
    {
        var executableName = AppDomain.CurrentDomain.FriendlyName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? AppDomain.CurrentDomain.FriendlyName
            : AppDomain.CurrentDomain.FriendlyName + ".exe";

        return Path.Combine(AppContext.BaseDirectory, executableName);
    }

    private static string QuotePath(string path)
    {
        return path.StartsWith('"') && path.EndsWith('"')
            ? path
            : $"\"{path}\"";
    }
}

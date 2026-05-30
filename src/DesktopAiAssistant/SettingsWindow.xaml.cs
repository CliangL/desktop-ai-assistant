using System.Windows;
using DesktopAiAssistant.Models;
using DesktopAiAssistant.Services;

namespace DesktopAiAssistant;

public partial class SettingsWindow : Window
{
    private readonly StartupService _startupService = new();
    private readonly bool _isEnglish;

    public SettingsWindow(AppSettings settings, bool isEnglish)
    {
        Settings = settings;
        _isEnglish = isEnglish;
        InitializeComponent();
        ApplyLanguage();
        LoadSettings(settings);
    }

    public AppSettings Settings { get; private set; }

    private void LoadSettings(AppSettings settings)
    {
        OpenAiKeyBox.Password = settings.OpenAiApiKey ?? string.Empty;
        DeepSeekKeyBox.Password = settings.DeepSeekApiKey ?? string.Empty;
        QwenKeyBox.Password = settings.QwenApiKey ?? string.Empty;
        CustomBaseUrlBox.Text = settings.CustomBaseUrl ?? string.Empty;
        CustomKeyBox.Password = settings.CustomApiKey ?? string.Empty;
        SearchServiceUrlBox.Text = settings.SearchServiceUrl;
        WebSearchBox.IsChecked = settings.WebSearchEnabled;
        StartupBox.IsChecked = _startupService.IsEnabled();
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        Settings = Settings with
        {
            OpenAiApiKey = ToNull(OpenAiKeyBox.Password),
            DeepSeekApiKey = ToNull(DeepSeekKeyBox.Password),
            QwenApiKey = ToNull(QwenKeyBox.Password),
            CustomBaseUrl = ToNull(CustomBaseUrlBox.Text),
            CustomApiKey = ToNull(CustomKeyBox.Password),
            SearchServiceUrl = string.IsNullOrWhiteSpace(SearchServiceUrlBox.Text)
                ? new AppSettings().SearchServiceUrl
                : SearchServiceUrlBox.Text.Trim(),
            WebSearchEnabled = WebSearchBox.IsChecked == true
        };

        _startupService.SetEnabled(StartupBox.IsChecked == true);
        DialogResult = true;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void ApplyLanguage()
    {
        if (!_isEnglish)
        {
            return;
        }

        Title = "Settings";
        HeaderText.Text = "Model and app settings";
        HintText.Text = "API keys stay on this PC and are encrypted with Windows user protection.";
        QwenLabel.Text = "Qwen / Alibaba Bailian API Key";
        CustomBaseUrlLabel.Text = "Custom OpenAI-compatible Base URL";
        CustomKeyLabel.Text = "Custom API Key";
        SearchServiceLabel.Text = "Web search service URL";
        WebSearchBox.Content = "Enable web search by default";
        StartupBox.Content = "Start with Windows";
        CancelButton.Content = "Cancel";
        SaveButton.Content = "Save";
    }

    private static string? ToNull(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}

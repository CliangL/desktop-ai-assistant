using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DesktopAiAssistant.Models;

namespace DesktopAiAssistant.Services;

public sealed class SettingsService
{
    private const string LanguageKey = "language";
    private const string WindowWidthKey = "window_width";
    private const string WindowHeightKey = "window_height";
    private const string ThemeKey = "theme";
    private const string FloatingBallLeftKey = "floating_ball_left";
    private const string FloatingBallTopKey = "floating_ball_top";
    private const string SearchServiceUrlKey = "search_service_url";
    private const string SelectedProviderKey = "selected_provider";
    private const string SelectedModelKey = "selected_model";
    private const string CustomBaseUrlKey = "custom_base_url";
    private const string WebSearchEnabledKey = "web_search_enabled";
    private const string OpenAiApiKeyKey = "api_key_openai";
    private const string DeepSeekApiKeyKey = "api_key_deepseek";
    private const string QwenApiKeyKey = "api_key_qwen";
    private const string CustomApiKeyKey = "api_key_custom";

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DesktopAiAssistant.ApiKey.v1");

    private readonly LocalDatabase _database;

    public SettingsService()
        : this(new LocalDatabase())
    {
    }

    public SettingsService(LocalDatabase database)
    {
        _database = database;
    }

    public async Task<AppSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        var values = await _database.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        var defaults = new AppSettings();

        return new AppSettings
        {
            Language = GetString(values, LanguageKey, defaults.Language),
            WindowWidth = GetDouble(values, WindowWidthKey, defaults.WindowWidth),
            WindowHeight = GetDouble(values, WindowHeightKey, defaults.WindowHeight),
            Theme = GetString(values, ThemeKey, defaults.Theme),
            FloatingBallLeft = GetDouble(values, FloatingBallLeftKey, defaults.FloatingBallLeft),
            FloatingBallTop = GetDouble(values, FloatingBallTopKey, defaults.FloatingBallTop),
            SearchServiceUrl = GetString(values, SearchServiceUrlKey, defaults.SearchServiceUrl),
            SelectedProvider = GetString(values, SelectedProviderKey, defaults.SelectedProvider),
            SelectedModel = GetNullableString(values, SelectedModelKey),
            CustomBaseUrl = GetNullableString(values, CustomBaseUrlKey),
            WebSearchEnabled = GetBool(values, WebSearchEnabledKey, defaults.WebSearchEnabled),
            OpenAiApiKey = UnprotectApiKey(GetNullableString(values, OpenAiApiKeyKey)),
            DeepSeekApiKey = UnprotectApiKey(GetNullableString(values, DeepSeekApiKeyKey)),
            QwenApiKey = UnprotectApiKey(GetNullableString(values, QwenApiKeyKey)),
            CustomApiKey = UnprotectApiKey(GetNullableString(values, CustomApiKeyKey)),
            UpdatedAt = DateTimeOffset.UtcNow
        };
    }

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await SetManyAsync(
            [
                KeyValuePair.Create<string, string?>(LanguageKey, NormalizeLanguage(settings.Language)),
                KeyValuePair.Create<string, string?>(WindowWidthKey, FormatDouble(settings.WindowWidth)),
                KeyValuePair.Create<string, string?>(WindowHeightKey, FormatDouble(settings.WindowHeight)),
                KeyValuePair.Create<string, string?>(ThemeKey, NormalizeTheme(settings.Theme)),
                KeyValuePair.Create<string, string?>(FloatingBallLeftKey, FormatDouble(settings.FloatingBallLeft)),
                KeyValuePair.Create<string, string?>(FloatingBallTopKey, FormatDouble(settings.FloatingBallTop)),
                KeyValuePair.Create<string, string?>(SearchServiceUrlKey, NormalizeSearchServiceUrl(settings.SearchServiceUrl)),
                KeyValuePair.Create<string, string?>(SelectedProviderKey, settings.SelectedProvider),
                KeyValuePair.Create<string, string?>(SelectedModelKey, settings.SelectedModel),
                KeyValuePair.Create<string, string?>(CustomBaseUrlKey, settings.CustomBaseUrl),
                KeyValuePair.Create<string, string?>(WebSearchEnabledKey, settings.WebSearchEnabled ? "true" : "false")
            ],
            cancellationToken).ConfigureAwait(false);

        await SaveSecretAsync(OpenAiApiKeyKey, settings.OpenAiApiKey, cancellationToken).ConfigureAwait(false);
        await SaveSecretAsync(DeepSeekApiKeyKey, settings.DeepSeekApiKey, cancellationToken).ConfigureAwait(false);
        await SaveSecretAsync(QwenApiKeyKey, settings.QwenApiKey, cancellationToken).ConfigureAwait(false);
        await SaveSecretAsync(CustomApiKeyKey, settings.CustomApiKey, cancellationToken).ConfigureAwait(false);
    }

    public Task SaveLanguageAsync(string language, CancellationToken cancellationToken = default)
    {
        return _database.SetSettingAsync(LanguageKey, NormalizeLanguage(language), cancellationToken);
    }

    public Task SaveWindowSizeAsync(double width, double height, CancellationToken cancellationToken = default)
    {
        return SetManyAsync(
            [
                KeyValuePair.Create<string, string?>(WindowWidthKey, FormatDouble(width)),
                KeyValuePair.Create<string, string?>(WindowHeightKey, FormatDouble(height))
            ],
            cancellationToken);
    }

    public Task SaveThemeAsync(string theme, CancellationToken cancellationToken = default)
    {
        return _database.SetSettingAsync(ThemeKey, NormalizeTheme(theme), cancellationToken);
    }

    public Task SaveFloatingBallPositionAsync(double left, double top, CancellationToken cancellationToken = default)
    {
        return SetManyAsync(
            [
                KeyValuePair.Create<string, string?>(FloatingBallLeftKey, FormatDouble(left)),
                KeyValuePair.Create<string, string?>(FloatingBallTopKey, FormatDouble(top))
            ],
            cancellationToken);
    }

    public Task SaveSelectedProviderAsync(string provider, CancellationToken cancellationToken = default)
    {
        return _database.SetSettingAsync(SelectedProviderKey, provider, cancellationToken);
    }

    public Task SaveSelectedModelAsync(string? model, CancellationToken cancellationToken = default)
    {
        return _database.SetSettingAsync(SelectedModelKey, model, cancellationToken);
    }

    private async Task SetManyAsync(IEnumerable<KeyValuePair<string, string?>> values, CancellationToken cancellationToken)
    {
        foreach (var pair in values)
        {
            await _database.SetSettingAsync(pair.Key, pair.Value, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task SaveSecretAsync(string key, string? value, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            await _database.DeleteSettingAsync(key, cancellationToken).ConfigureAwait(false);
            return;
        }

        await _database.SetSettingAsync(key, ProtectApiKey(value), cancellationToken).ConfigureAwait(false);
    }

    private static string NormalizeLanguage(string? language)
        => string.IsNullOrWhiteSpace(language) ? new AppSettings().Language : language.Trim();

    private static string NormalizeTheme(string? theme)
        => string.Equals(theme?.Trim(), "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";

    private static string NormalizeSearchServiceUrl(string? url)
        => string.IsNullOrWhiteSpace(url) ? new AppSettings().SearchServiceUrl : url.Trim().TrimEnd('/');

    private static string GetString(IReadOnlyDictionary<string, string?> values, string key, string fallback)
        => values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;

    private static string? GetNullableString(IReadOnlyDictionary<string, string?> values, string key)
        => values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static double GetDouble(IReadOnlyDictionary<string, string?> values, string key, double fallback)
        => values.TryGetValue(key, out var value) &&
           double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static bool GetBool(IReadOnlyDictionary<string, string?> values, string key, bool fallback)
        => values.TryGetValue(key, out var value) && bool.TryParse(value, out var parsed)
            ? parsed
            : fallback;

    private static string FormatDouble(double value)
        => value.ToString("R", CultureInfo.InvariantCulture);

    private static string ProtectApiKey(string apiKey)
    {
        var plaintext = Encoding.UTF8.GetBytes(apiKey);
        var encrypted = ProtectedData.Protect(plaintext, Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(encrypted);
    }

    private static string? UnprotectApiKey(string? encryptedApiKey)
    {
        if (string.IsNullOrWhiteSpace(encryptedApiKey))
        {
            return null;
        }

        try
        {
            var encrypted = Convert.FromBase64String(encryptedApiKey);
            var plaintext = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plaintext);
        }
        catch (FormatException)
        {
            return null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}

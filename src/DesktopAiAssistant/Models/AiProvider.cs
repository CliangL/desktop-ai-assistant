using System;

namespace DesktopAiAssistant.Models;

public enum AiProviderKind
{
    OpenAI,
    DeepSeek,
    Qwen,
    Custom
}

public sealed record AiProviderOptions
{
    public AiProviderKind Kind { get; init; } = AiProviderKind.OpenAI;

    public string ApiKey { get; init; } = string.Empty;

    public string? BaseUrl { get; init; }

    public string? OrganizationId { get; init; }

    public string? ProjectId { get; init; }

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);

    public Uri GetBaseUri() => AiProviderDefaults.GetBaseUri(Kind, BaseUrl);
}

public static class AiProviderDefaults
{
    public static readonly Uri OpenAIBaseUri = new("https://api.openai.com/v1/");
    public static readonly Uri DeepSeekBaseUri = new("https://api.deepseek.com/v1/");
    public static readonly Uri QwenBaseUri = new("https://dashscope.aliyuncs.com/compatible-mode/v1/");

    public static Uri GetBaseUri(AiProviderKind kind, string? overrideBaseUrl = null)
    {
        var raw = string.IsNullOrWhiteSpace(overrideBaseUrl)
            ? kind switch
            {
                AiProviderKind.DeepSeek => DeepSeekBaseUri.ToString(),
                AiProviderKind.Qwen => QwenBaseUri.ToString(),
                _ => OpenAIBaseUri.ToString()
            }
            : overrideBaseUrl.Trim();

        if (!raw.EndsWith("/", StringComparison.Ordinal))
        {
            raw += "/";
        }

        return new Uri(raw, UriKind.Absolute);
    }
}

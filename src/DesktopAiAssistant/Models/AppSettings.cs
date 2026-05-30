namespace DesktopAiAssistant.Models;

public sealed record AppSettings
{
    public string Language { get; init; } = "zh-CN";

    public double WindowWidth { get; init; } = 420;

    public double WindowHeight { get; init; } = 540;

    public string Theme { get; init; } = "dark";

    public double FloatingBallLeft { get; init; } = 24;

    public double FloatingBallTop { get; init; } = 160;

    public string SearchServiceUrl { get; init; } = "http://localhost:5101";

    public string SelectedProvider { get; init; } = "OpenAI";

    public string? SelectedModel { get; init; }

    public string? CustomBaseUrl { get; init; }

    public bool WebSearchEnabled { get; init; } = true;

    public string? OpenAiApiKey { get; init; }

    public string? DeepSeekApiKey { get; init; }

    public string? QwenApiKey { get; init; }

    public string? CustomApiKey { get; init; }

    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;
}

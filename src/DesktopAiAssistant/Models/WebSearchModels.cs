namespace DesktopAiAssistant.Models;

public sealed record WebSearchRequest
{
    public required string Query { get; init; }

    public int MaxResults { get; init; } = 5;
}

public sealed record WebSearchResponse
{
    public string Query { get; init; } = string.Empty;

    public IReadOnlyList<WebSearchResult> Results { get; init; } = Array.Empty<WebSearchResult>();

    public DateTimeOffset SearchedAt { get; init; }
}

public sealed record WebSearchResult
{
    public string Title { get; init; } = string.Empty;

    public string Url { get; init; } = string.Empty;

    public string Content { get; init; } = string.Empty;

    public double? Score { get; init; }
}

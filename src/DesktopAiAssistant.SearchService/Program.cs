using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.Configure<TavilyOptions>(builder.Configuration.GetSection("Tavily"));
builder.Services.AddSingleton<FixedWindowRateLimiter>();
builder.Services.AddHttpClient<TavilySearchClient>((serviceProvider, client) =>
{
    var options = serviceProvider.GetRequiredService<IOptions<TavilyOptions>>().Value;
    client.BaseAddress = new Uri(options.Endpoint);
    client.Timeout = TimeSpan.FromSeconds(30);

    if (!string.IsNullOrWhiteSpace(options.ApiKey))
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
    }
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapGet("/health", () => Results.Ok(new HealthResponse("ok", DateTimeOffset.UtcNow)))
    .WithName("Health");

app.MapPost("/api/search", async (
    [FromBody] SearchRequest request,
    HttpContext httpContext,
    IOptions<TavilyOptions> options,
    FixedWindowRateLimiter rateLimiter,
    TavilySearchClient tavilySearchClient,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(options.Value.ApiKey))
    {
        return Results.Problem(
            title: "Tavily API key is not configured.",
            detail: "Set configuration key 'Tavily:ApiKey' before calling /api/search.",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    var query = request.Query?.Trim();
    if (string.IsNullOrWhiteSpace(query))
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["query"] = ["Query is required."]
        });
    }

    if (!rateLimiter.TryAcquire(GetRateLimitKey(httpContext), out var retryAfter))
    {
        httpContext.Response.Headers["Retry-After"] = Math.Ceiling(retryAfter.TotalSeconds).ToString("0");
        return Results.Problem(
            title: "Too many search requests.",
            detail: "Please wait before sending another search request.",
            statusCode: StatusCodes.Status429TooManyRequests);
    }

    var maxResults = Math.Clamp(request.MaxResults ?? 5, 1, 10);

    try
    {
        var response = await tavilySearchClient.SearchAsync(query, maxResults, cancellationToken);

        return Results.Ok(new SearchResponse(
            query,
            response.Results.Select(result => new SearchResult(
                result.Title ?? string.Empty,
                result.Url ?? string.Empty,
                result.Content ?? string.Empty,
                result.Score)).ToArray(),
            DateTimeOffset.UtcNow));
    }
    catch (TavilySearchException ex)
    {
        return Results.Problem(
            title: "Tavily search request failed.",
            detail: ex.Message,
            statusCode: ex.StatusCode);
    }
})
.WithName("Search");

app.Run();

static string GetRateLimitKey(HttpContext httpContext)
{
    var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString();
    if (!string.IsNullOrWhiteSpace(remoteIp))
    {
        return remoteIp;
    }

    var host = httpContext.Request.Host.Value;
    return string.IsNullOrWhiteSpace(host) ? "unknown" : host;
}

sealed class TavilySearchClient(HttpClient httpClient)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public async Task<TavilySearchApiResponse> SearchAsync(
        string query,
        int maxResults,
        CancellationToken cancellationToken)
    {
        var request = new TavilySearchApiRequest(query, maxResults);
        using var response = await httpClient.PostAsJsonAsync(string.Empty, request, JsonOptions, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new TavilySearchException(
                response.StatusCode,
                string.IsNullOrWhiteSpace(error)
                    ? $"Tavily returned HTTP {(int)response.StatusCode}."
                    : error);
        }

        var searchResponse = await response.Content.ReadFromJsonAsync<TavilySearchApiResponse>(
            JsonOptions,
            cancellationToken);

        return searchResponse ?? new TavilySearchApiResponse([]);
    }
}

sealed class FixedWindowRateLimiter
{
    private readonly ConcurrentDictionary<string, RateLimitWindow> _windows = new();
    private readonly TimeSpan _window = TimeSpan.FromMinutes(1);
    private const int PermitLimit = 30;

    public bool TryAcquire(string key, out TimeSpan retryAfter)
    {
        var now = DateTimeOffset.UtcNow;
        var window = _windows.AddOrUpdate(
            key,
            _ => new RateLimitWindow(now, 1),
            (_, current) =>
            {
                if (now - current.StartedAt >= _window)
                {
                    return new RateLimitWindow(now, 1);
                }

                return current with { Count = current.Count + 1 };
            });

        if (window.Count <= PermitLimit)
        {
            retryAfter = TimeSpan.Zero;
            return true;
        }

        retryAfter = _window - (now - window.StartedAt);
        if (retryAfter < TimeSpan.Zero)
        {
            retryAfter = TimeSpan.Zero;
        }

        return false;
    }

    private sealed record RateLimitWindow(DateTimeOffset StartedAt, int Count);
}

sealed class TavilySearchException(HttpStatusCode statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => StatusCodes.Status502BadGateway,
        HttpStatusCode.TooManyRequests => StatusCodes.Status429TooManyRequests,
        _ => StatusCodes.Status502BadGateway
    };
}

sealed record TavilyOptions
{
    public string ApiKey { get; init; } = string.Empty;
    public string Endpoint { get; init; } = "https://api.tavily.com/search";
}

sealed record SearchRequest(string? Query, int? MaxResults);

sealed record SearchResponse(string Query, IReadOnlyCollection<SearchResult> Results, DateTimeOffset SearchedAt);

sealed record SearchResult(string Title, string Url, string Content, double? Score);

sealed record HealthResponse(string Status, DateTimeOffset CheckedAt);

sealed record TavilySearchApiRequest(
    [property: JsonPropertyName("query")] string Query,
    [property: JsonPropertyName("max_results")] int MaxResults);

sealed record TavilySearchApiResponse(
    [property: JsonPropertyName("results")] IReadOnlyCollection<TavilySearchApiResult> Results);

sealed record TavilySearchApiResult(
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("url")] string? Url,
    [property: JsonPropertyName("content")] string? Content,
    [property: JsonPropertyName("score")] double? Score);

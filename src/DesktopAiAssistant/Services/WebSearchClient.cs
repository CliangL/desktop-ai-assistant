using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DesktopAiAssistant.Models;

namespace DesktopAiAssistant.Services;

public sealed class WebSearchClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _httpClient;

    public WebSearchClient(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
    }

    public async Task<WebSearchResponse> SearchAsync(
        string serviceUrl,
        string query,
        int maxResults = 5,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(query);

        var endpoint = new Uri(new Uri(serviceUrl.TrimEnd('/') + "/"), "api/search");
        using var response = await _httpClient.PostAsJsonAsync(
            endpoint,
            new WebSearchRequest { Query = query, MaxResults = maxResults },
            JsonOptions,
            cancellationToken).ConfigureAwait(false);

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Search service failed with {(int)response.StatusCode}: {body}");
        }

        return JsonSerializer.Deserialize<WebSearchResponse>(body, JsonOptions)
            ?? new WebSearchResponse { Query = query };
    }

    public static string BuildSearchContext(WebSearchResponse response)
    {
        if (response.Results.Count == 0)
        {
            return "No web search results were found.";
        }

        var builder = new StringBuilder();
        builder.AppendLine("Use these current web search results when answering. Cite source links in the final answer.");
        for (var index = 0; index < response.Results.Count; index++)
        {
            var result = response.Results[index];
            builder.AppendLine();
            builder.AppendLine($"[{index + 1}] {result.Title}");
            builder.AppendLine(result.Url);
            builder.AppendLine(result.Content);
        }

        return builder.ToString();
    }

    public static string BuildSourcesText(WebSearchResponse response)
    {
        if (response.Results.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        builder.AppendLine();
        builder.AppendLine();
        builder.AppendLine("来源：");
        for (var index = 0; index < response.Results.Count; index++)
        {
            var result = response.Results[index];
            builder.AppendLine($"{index + 1}. {result.Title} - {result.Url}");
        }

        return builder.ToString();
    }
}

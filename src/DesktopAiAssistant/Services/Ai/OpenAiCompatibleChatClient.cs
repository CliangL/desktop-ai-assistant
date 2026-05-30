using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DesktopAiAssistant.Models;

namespace DesktopAiAssistant.Services.Ai;

public sealed class OpenAiCompatibleChatClient : IAiChatClient, IDisposable
{
    public const int MaxImageAttachments = 10;

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _httpClient;
    private readonly bool _disposeHttpClient;
    private readonly AiProviderOptions _options;

    public OpenAiCompatibleChatClient(AiProviderOptions options, HttpClient? httpClient = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _httpClient = httpClient ?? new HttpClient();
        _disposeHttpClient = httpClient is null;
        _httpClient.BaseAddress = options.GetBaseUri();
        _httpClient.Timeout = options.Timeout;
    }

    public async Task<IReadOnlyList<AiModelInfo>> GetModelsAsync(CancellationToken cancellationToken = default)
    {
        using var request = CreateRequest(HttpMethod.Get, "models");
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        EnsureSuccess(response, responseBody);

        var models = JsonSerializer.Deserialize<ModelsResponse>(responseBody, SerializerOptions);
        if (models?.Data is not { Count: > 0 })
        {
            return Array.Empty<AiModelInfo>();
        }

        return models.Data
            .Where(model => !string.IsNullOrWhiteSpace(model.Id))
            .Select(model => AiModelCapabilityDetector.WithInferredCapabilities(model.Id!, model.OwnedBy, model.Created))
            .OrderBy(model => model.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async IAsyncEnumerable<AiChatStreamDelta> StreamChatCompletionsAsync(
        AiChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRequest(request);

        var payload = BuildChatPayload(request, stream: true);
        using var httpRequest = CreateRequest(HttpMethod.Post, "chat/completions");
        httpRequest.Content = new StringContent(JsonSerializer.Serialize(payload, SerializerOptions), Encoding.UTF8, "application/json");

        using var response = await _httpClient.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            EnsureSuccess(response, errorBody);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                yield break;
            }

            if (string.IsNullOrWhiteSpace(line) || line.StartsWith(':'))
            {
                continue;
            }

            if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var data = line[5..].Trim();
            if (data.Equals("[DONE]", StringComparison.OrdinalIgnoreCase))
            {
                yield return new AiChatStreamDelta { IsDone = true };
                yield break;
            }

            var delta = ParseStreamDelta(data);
            if (delta is not null)
            {
                yield return delta;
            }
        }
    }

    public void Dispose()
    {
        if (_disposeHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string path)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new InvalidOperationException("AI provider API key is required.");
        }

        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        if (!string.IsNullOrWhiteSpace(_options.OrganizationId))
        {
            request.Headers.TryAddWithoutValidation("OpenAI-Organization", _options.OrganizationId);
        }

        if (!string.IsNullOrWhiteSpace(_options.ProjectId))
        {
            request.Headers.TryAddWithoutValidation("OpenAI-Project", _options.ProjectId);
        }

        return request;
    }

    private static void ValidateRequest(AiChatRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Model))
        {
            throw new ArgumentException("Model is required.", nameof(request));
        }

        var imageCount = request.Messages
            .SelectMany(message => message.Attachments)
            .Count(attachment => attachment.Kind == AttachmentContentKind.Image);

        if (imageCount > MaxImageAttachments)
        {
            throw new ArgumentException($"A maximum of {MaxImageAttachments} images can be sent in one chat request.", nameof(request));
        }
    }

    private static Dictionary<string, object?> BuildChatPayload(AiChatRequest request, bool stream)
    {
        var payload = new Dictionary<string, object?>
        {
            ["model"] = request.Model,
            ["messages"] = request.Messages.Select(BuildMessagePayload).ToArray(),
            ["stream"] = stream
        };

        if (request.Temperature is not null)
        {
            payload["temperature"] = request.Temperature;
        }

        if (request.TopP is not null)
        {
            payload["top_p"] = request.TopP;
        }

        if (request.MaxTokens is not null)
        {
            payload["max_tokens"] = request.MaxTokens;
        }

        if (!string.IsNullOrWhiteSpace(request.User))
        {
            payload["user"] = request.User;
        }

        foreach (var parameter in request.ExtraParameters)
        {
            payload[parameter.Key] = parameter.Value;
        }

        return payload;
    }

    private static Dictionary<string, object?> BuildMessagePayload(AiChatMessage message)
    {
        var payload = new Dictionary<string, object?>
        {
            ["role"] = ToWireRole(message.Role)
        };

        var hasAttachments = message.Attachments.Count > 0;
        if (!hasAttachments)
        {
            payload["content"] = message.Text ?? string.Empty;
            return payload;
        }

        var content = new List<Dictionary<string, object?>>();
        if (!string.IsNullOrWhiteSpace(message.Text))
        {
            content.Add(new Dictionary<string, object?>
            {
                ["type"] = "text",
                ["text"] = message.Text
            });
        }

        foreach (var attachment in message.Attachments)
        {
            if (attachment.Kind == AttachmentContentKind.Image && !string.IsNullOrWhiteSpace(attachment.DataUrl))
            {
                content.Add(new Dictionary<string, object?>
                {
                    ["type"] = "image_url",
                    ["image_url"] = new Dictionary<string, object?>
                    {
                        ["url"] = attachment.DataUrl
                    }
                });
            }
            else if (!string.IsNullOrWhiteSpace(attachment.Text))
            {
                content.Add(new Dictionary<string, object?>
                {
                    ["type"] = "text",
                    ["text"] = BuildAttachmentText(attachment)
                });
            }
        }

        payload["content"] = content;
        return payload;
    }

    private static string BuildAttachmentText(AttachmentContent attachment)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"[Attachment: {attachment.FileName}]");

        if (!string.IsNullOrWhiteSpace(attachment.Message))
        {
            builder.AppendLine(attachment.Message);
        }

        builder.Append(attachment.Text);
        return builder.ToString();
    }

    private static string ToWireRole(AiChatRole role)
        => role switch
        {
            AiChatRole.System => "system",
            AiChatRole.Assistant => "assistant",
            AiChatRole.Tool => "tool",
            _ => "user"
        };

    private static AiChatStreamDelta? ParseStreamDelta(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
            {
                return new AiChatStreamDelta { RawJson = json };
            }

            var choice = choices[0];
            string? finishReason = null;
            if (choice.TryGetProperty("finish_reason", out var finishReasonElement) &&
                finishReasonElement.ValueKind == JsonValueKind.String)
            {
                finishReason = finishReasonElement.GetString();
            }

            string? content = null;
            string? reasoningContent = null;
            if (choice.TryGetProperty("delta", out var delta))
            {
                content = ReadString(delta, "content");
                reasoningContent = ReadString(delta, "reasoning_content") ?? ReadString(delta, "reasoning");
            }
            else if (choice.TryGetProperty("message", out var message))
            {
                content = ReadString(message, "content");
                reasoningContent = ReadString(message, "reasoning_content") ?? ReadString(message, "reasoning");
            }

            return new AiChatStreamDelta
            {
                Content = content,
                ReasoningContent = reasoningContent,
                FinishReason = finishReason,
                IsDone = !string.IsNullOrWhiteSpace(finishReason),
                RawJson = json
            };
        }
        catch (JsonException)
        {
            return new AiChatStreamDelta { RawJson = json };
        }
    }

    private static string? ReadString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return null;
        }

        return property.ValueKind switch
        {
            JsonValueKind.String => property.GetString(),
            JsonValueKind.Null => null,
            _ => property.GetRawText()
        };
    }

    private static void EnsureSuccess(HttpResponseMessage response, string responseBody)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var message = TryReadErrorMessage(responseBody);
        throw new HttpRequestException(
            $"AI provider request failed with {(int)response.StatusCode} {response.ReasonPhrase}: {message}",
            null,
            response.StatusCode);
    }

    private static string TryReadErrorMessage(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return "empty response body";
        }

        try
        {
            using var document = JsonDocument.Parse(responseBody);
            if (document.RootElement.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.Object)
                {
                    return ReadString(error, "message") ?? error.GetRawText();
                }

                if (error.ValueKind == JsonValueKind.String)
                {
                    return error.GetString() ?? responseBody;
                }
            }
        }
        catch (JsonException)
        {
            // Return the provider body below.
        }

        return responseBody;
    }

    private sealed record ModelsResponse
    {
        public List<ModelItem> Data { get; init; } = [];
    }

    private sealed record ModelItem
    {
        public string? Id { get; init; }

        [JsonPropertyName("owned_by")]
        public string? OwnedBy { get; init; }

        public long? Created { get; init; }
    }
}

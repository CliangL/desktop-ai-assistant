using System;
using System.Linq;
using DesktopAiAssistant.Models;

namespace DesktopAiAssistant.Services.Ai;

public static class AiModelCapabilityDetector
{
    private static readonly string[] VisionMarkers =
    [
        "vision",
        "vl",
        "qvq",
        "omni",
        "gpt-4o",
        "gpt-4.1",
        "o3",
        "o4",
        "gemini",
        "claude-3",
        "pixtral",
        "llava",
        "minicpm-v",
        "glm-4v",
        "qwen-vl",
        "qwen2-vl",
        "qwen2.5-vl",
        "qwen3-vl"
    ];

    private static readonly string[] TextOnlyMarkers =
    [
        "embedding",
        "rerank",
        "moderation",
        "tts",
        "whisper",
        "audio",
        "bge",
        "text-embedding"
    ];

    public static bool SupportsVision(string modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return false;
        }

        var normalized = modelId.Trim().ToLowerInvariant();
        if (TextOnlyMarkers.Any(normalized.Contains))
        {
            return false;
        }

        return VisionMarkers.Any(normalized.Contains);
    }

    public static AiModelInfo WithInferredCapabilities(string id, string? ownedBy = null, long? created = null)
        => new()
        {
            Id = id,
            OwnedBy = ownedBy,
            Created = created,
            SupportsVision = SupportsVision(id)
        };
}

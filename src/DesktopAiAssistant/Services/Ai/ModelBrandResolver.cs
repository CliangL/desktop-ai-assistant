using DesktopAiAssistant.Models;

namespace DesktopAiAssistant.Services.Ai;

public sealed record ModelBrandInfo(string Name, string Glyph, string AccentColor);

public static class ModelBrandResolver
{
    public static ModelBrandInfo Resolve(AiProviderKind provider, string? modelId)
    {
        var model = (modelId ?? string.Empty).ToLowerInvariant();

        if (provider == AiProviderKind.DeepSeek || model.Contains("deepseek"))
        {
            return new ModelBrandInfo("DeepSeek", "DS", "#4F8BFF");
        }

        if (provider == AiProviderKind.Qwen || model.Contains("qwen") || model.Contains("dashscope"))
        {
            return new ModelBrandInfo("Qwen", "Q", "#8B5CF6");
        }

        if (model.Contains("claude"))
        {
            return new ModelBrandInfo("Claude", "C", "#D97706");
        }

        if (model.Contains("gemini"))
        {
            return new ModelBrandInfo("Gemini", "G", "#38BDF8");
        }

        if (model.Contains("kimi") || model.Contains("moonshot"))
        {
            return new ModelBrandInfo("Moonshot", "月", "#60A5FA");
        }

        if (model.Contains("doubao") || model.Contains("豆包"))
        {
            return new ModelBrandInfo("Doubao", "豆", "#F97316");
        }

        if (model.Contains("glm") || model.Contains("zhipu"))
        {
            return new ModelBrandInfo("Zhipu GLM", "GLM", "#22C55E");
        }

        if (model.Contains("openrouter"))
        {
            return new ModelBrandInfo("OpenRouter", "OR", "#A3E635");
        }

        if (provider == AiProviderKind.Custom)
        {
            return new ModelBrandInfo("Custom", "AI", "#94A3B8");
        }

        return new ModelBrandInfo("OpenAI", "◎", "#10A37F");
    }
}

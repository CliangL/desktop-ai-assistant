using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DesktopAiAssistant.Models;

namespace DesktopAiAssistant.Services.Ai;

public interface IAiChatClient
{
    Task<IReadOnlyList<AiModelInfo>> GetModelsAsync(CancellationToken cancellationToken = default);

    IAsyncEnumerable<AiChatStreamDelta> StreamChatCompletionsAsync(
        AiChatRequest request,
        CancellationToken cancellationToken = default);
}

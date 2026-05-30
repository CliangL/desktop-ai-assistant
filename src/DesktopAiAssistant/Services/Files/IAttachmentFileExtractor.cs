using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DesktopAiAssistant.Models;

namespace DesktopAiAssistant.Services.Files;

public interface IAttachmentFileExtractor
{
    Task<AttachmentFileExtractionResult> ExtractAsync(
        string filePath,
        CancellationToken cancellationToken = default);

    Task<AttachmentFileExtractionResult> ExtractAsync(
        Stream stream,
        string fileName,
        CancellationToken cancellationToken = default);
}

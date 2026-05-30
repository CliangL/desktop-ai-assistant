using System.IO;
using System.Linq;
using System.Text;
using DesktopAiAssistant.Models;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using NPOI.XWPF.UserModel;

namespace DesktopAiAssistant.Services.Files;

public sealed class AttachmentFileExtractor : IAttachmentFileExtractor
{
    private const string LegacyDocFailureMessage = "无法解析 .doc 文件，请将文件另存为 .docx 后重试。";
    private const string PdfNoTextMessage = "未能从 PDF 中提取到可复制文本；如果这是扫描版 PDF，请先使用 OCR。";

    public async Task<AttachmentFileExtractionResult> ExtractAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        await using var stream = File.OpenRead(filePath);
        return await ExtractAsync(stream, Path.GetFileName(filePath), cancellationToken).ConfigureAwait(false);
    }

    public async Task<AttachmentFileExtractionResult> ExtractAsync(
        Stream stream,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        var mimeType = FileTypeHelper.GetMimeType(fileName);
        var extension = FileTypeHelper.GetExtension(fileName);

        try
        {
            if (FileTypeHelper.IsImage(fileName))
            {
                var dataUrl = await ToDataUrlAsync(stream, mimeType, cancellationToken).ConfigureAwait(false);
                return AttachmentFileExtractionResult.Success(AttachmentContent.FromImage(fileName, dataUrl, mimeType));
            }

            var text = extension.ToLowerInvariant() switch
            {
                ".pdf" => await ExtractPdfAsync(stream, cancellationToken).ConfigureAwait(false),
                ".docx" => ExtractDocx(stream),
                ".doc" => throw new NotSupportedException(LegacyDocFailureMessage),
                ".xlsx" => ExtractWorkbook(new XSSFWorkbook(stream)),
                ".xls" => ExtractWorkbook(new HSSFWorkbook(stream)),
                ".csv" => await ExtractCsvAsync(stream, cancellationToken).ConfigureAwait(false),
                ".txt" => await ReadTextAsync(stream, cancellationToken).ConfigureAwait(false),
                _ => throw new NotSupportedException($"不支持的附件类型：{extension}")
            };

            if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(text))
            {
                return AttachmentFileExtractionResult.Failure(fileName, PdfNoTextMessage, mimeType);
            }

            return AttachmentFileExtractionResult.Success(AttachmentContent.FromText(fileName, text, mimeType));
        }
        catch (Exception ex) when (extension.Equals(".doc", StringComparison.OrdinalIgnoreCase) &&
                                   ex is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            return AttachmentFileExtractionResult.Failure(fileName, LegacyDocFailureMessage, mimeType);
        }
        catch (NotSupportedException ex)
        {
            return AttachmentFileExtractionResult.Failure(fileName, ex.Message, mimeType);
        }
    }

    private static async Task<string> ToDataUrlAsync(Stream stream, string mimeType, CancellationToken cancellationToken)
    {
        await using var memory = new MemoryStream();
        await stream.CopyToAsync(memory, cancellationToken).ConfigureAwait(false);
        return $"data:{mimeType};base64,{Convert.ToBase64String(memory.ToArray())}";
    }

    private static async Task<string> ExtractPdfAsync(Stream stream, CancellationToken cancellationToken)
    {
        await using var memory = new MemoryStream();
        await stream.CopyToAsync(memory, cancellationToken).ConfigureAwait(false);
        return PdfTextExtractor.ExtractText(memory.ToArray());
    }

    private static string ExtractDocx(Stream stream)
    {
        using var document = new XWPFDocument(stream);
        var builder = new StringBuilder();

        foreach (var paragraph in document.Paragraphs)
        {
            if (!string.IsNullOrWhiteSpace(paragraph.Text))
            {
                builder.AppendLine(paragraph.Text);
            }
        }

        foreach (var table in document.Tables)
        {
            foreach (var row in table.Rows)
            {
                var cells = row.GetTableCells()
                    .Select(cell => NormalizeCellText(cell.GetText()))
                    .Where(text => !string.IsNullOrWhiteSpace(text));

                builder.AppendLine(string.Join('\t', cells));
            }
        }

        return builder.ToString().Trim();
    }

    private static string ExtractWorkbook(IWorkbook workbook)
    {
        using (workbook)
        {
            var builder = new StringBuilder();
            var formatter = new DataFormatter();

            for (var sheetIndex = 0; sheetIndex < workbook.NumberOfSheets; sheetIndex++)
            {
                var sheet = workbook.GetSheetAt(sheetIndex);
                if (sheet is null)
                {
                    continue;
                }

                builder.AppendLine($"# Sheet: {sheet.SheetName}");
                for (var rowIndex = sheet.FirstRowNum; rowIndex <= sheet.LastRowNum; rowIndex++)
                {
                    var row = sheet.GetRow(rowIndex);
                    if (row is null)
                    {
                        continue;
                    }

                    var values = new List<string>();
                    for (var cellIndex = row.FirstCellNum; cellIndex < row.LastCellNum; cellIndex++)
                    {
                        if (cellIndex < 0)
                        {
                            continue;
                        }

                        var cell = row.GetCell(cellIndex);
                        values.Add(cell is null ? string.Empty : formatter.FormatCellValue(cell));
                    }

                    if (values.Any(value => !string.IsNullOrWhiteSpace(value)))
                    {
                        builder.AppendLine(string.Join('\t', values));
                    }
                }

                builder.AppendLine();
            }

            return builder.ToString().Trim();
        }
    }

    private static async Task<string> ExtractCsvAsync(Stream stream, CancellationToken cancellationToken)
    {
        var text = await ReadTextAsync(stream, cancellationToken).ConfigureAwait(false);
        return CsvTextNormalizer.Normalize(text);
    }

    private static async Task<string> ReadTextAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return (await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false)).Trim();
    }

    private static string NormalizeCellText(string text)
        => text.Replace('\r', ' ').Replace('\n', ' ').Trim();
}

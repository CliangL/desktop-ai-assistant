using System;
using System.Collections.Generic;
using System.IO;

namespace DesktopAiAssistant.Services.Files;

internal static class FileTypeHelper
{
    private static readonly IReadOnlyDictionary<string, string> MimeTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".doc"] = "application/msword",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".xls"] = "application/vnd.ms-excel",
        [".csv"] = "text/csv",
        [".txt"] = "text/plain",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".bmp"] = "image/bmp"
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".gif",
        ".webp",
        ".bmp"
    };

    public static string GetExtension(string fileName)
        => Path.GetExtension(fileName) ?? string.Empty;

    public static string GetMimeType(string fileName)
        => MimeTypes.TryGetValue(GetExtension(fileName), out var mimeType)
            ? mimeType
            : "application/octet-stream";

    public static bool IsImage(string fileName)
        => ImageExtensions.Contains(GetExtension(fileName));
}

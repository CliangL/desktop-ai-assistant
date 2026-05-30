using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace DesktopAiAssistant.Services.Files;

internal static class PdfTextExtractor
{
    private static readonly Encoding Latin1 = Encoding.Latin1;

    public static string ExtractText(byte[] pdfBytes)
    {
        if (pdfBytes.Length == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();

        foreach (var streamBytes in ReadContentStreams(pdfBytes))
        {
            var text = ExtractTextFromContentStream(streamBytes);
            if (!string.IsNullOrWhiteSpace(text))
            {
                builder.AppendLine(text);
            }
        }

        if (builder.Length == 0)
        {
            var fallback = ExtractTextFromContentStream(pdfBytes);
            if (!string.IsNullOrWhiteSpace(fallback))
            {
                builder.AppendLine(fallback);
            }
        }

        return NormalizeWhitespace(builder.ToString());
    }

    private static IEnumerable<byte[]> ReadContentStreams(byte[] pdfBytes)
    {
        var index = 0;
        while (index < pdfBytes.Length)
        {
            var streamMarker = FindAscii(pdfBytes, "stream", index);
            if (streamMarker < 0)
            {
                yield break;
            }

            var streamStart = streamMarker + "stream".Length;
            if (streamStart < pdfBytes.Length && pdfBytes[streamStart] == '\r')
            {
                streamStart++;
            }

            if (streamStart < pdfBytes.Length && pdfBytes[streamStart] == '\n')
            {
                streamStart++;
            }

            var streamEnd = FindAscii(pdfBytes, "endstream", streamStart);
            if (streamEnd < 0)
            {
                yield break;
            }

            var length = streamEnd - streamStart;
            while (length > 0 && (pdfBytes[streamStart + length - 1] == '\r' || pdfBytes[streamStart + length - 1] == '\n'))
            {
                length--;
            }

            if (length > 0)
            {
                var rawStream = new byte[length];
                Buffer.BlockCopy(pdfBytes, streamStart, rawStream, 0, length);

                var dictionaryStart = Math.Max(0, streamMarker - 4096);
                var dictionary = Latin1.GetString(pdfBytes, dictionaryStart, streamMarker - dictionaryStart);
                var decoded = DecodeStream(rawStream, dictionary);
                if (decoded.Length > 0)
                {
                    yield return decoded;
                }
            }

            index = streamEnd + "endstream".Length;
        }
    }

    private static byte[] DecodeStream(byte[] rawStream, string dictionary)
    {
        if (dictionary.Contains("/FlateDecode", StringComparison.Ordinal) ||
            dictionary.Contains("/Fl", StringComparison.Ordinal))
        {
            var inflated = TryInflate(rawStream);
            return inflated.Length > 0 ? inflated : rawStream;
        }

        return rawStream;
    }

    private static byte[] TryInflate(byte[] rawStream)
    {
        var zlib = TryReadCompressed(rawStream, static input => new ZLibStream(input, CompressionMode.Decompress));
        if (zlib.Length > 0)
        {
            return zlib;
        }

        return TryReadCompressed(rawStream, static input => new DeflateStream(input, CompressionMode.Decompress));
    }

    private static byte[] TryReadCompressed(byte[] rawStream, Func<Stream, Stream> createStream)
    {
        try
        {
            using var input = new MemoryStream(rawStream);
            using var compressed = createStream(input);
            using var output = new MemoryStream();
            compressed.CopyTo(output);
            return output.ToArray();
        }
        catch (InvalidDataException)
        {
            return [];
        }
    }

    private static string ExtractTextFromContentStream(byte[] contentBytes)
    {
        var content = Latin1.GetString(contentBytes);
        var builder = new StringBuilder();
        var tokens = Tokenize(content);

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token == "Tj" || token == "'")
            {
                AppendPreviousTextToken(tokens, i, builder);
            }
            else if (token == "TJ")
            {
                AppendPreviousArrayText(tokens, i, builder);
            }
            else if (token == "\"")
            {
                AppendPreviousTextToken(tokens, i, builder);
            }
            else if (token is "Td" or "TD" or "T*" or "ET")
            {
                AppendSoftLineBreak(builder);
            }
        }

        return builder.ToString();
    }

    private static List<string> Tokenize(string content)
    {
        var tokens = new List<string>();

        for (var i = 0; i < content.Length; i++)
        {
            var current = content[i];
            if (char.IsWhiteSpace(current))
            {
                continue;
            }

            if (current == '%')
            {
                while (i < content.Length && content[i] is not '\r' and not '\n')
                {
                    i++;
                }

                continue;
            }

            if (current == '(')
            {
                tokens.Add(ReadLiteralString(content, ref i));
                continue;
            }

            if (current == '<' && i + 1 < content.Length && content[i + 1] != '<')
            {
                tokens.Add(ReadHexString(content, ref i));
                continue;
            }

            if (current is '[' or ']')
            {
                tokens.Add(current.ToString());
                continue;
            }

            var start = i;
            while (i < content.Length &&
                   !char.IsWhiteSpace(content[i]) &&
                   content[i] is not '[' and not ']' and not '(' and not '<')
            {
                i++;
            }

            tokens.Add(content[start..i]);
            i--;
        }

        return tokens;
    }

    private static string ReadLiteralString(string content, ref int index)
    {
        var bytes = new List<byte>();
        var depth = 0;

        for (; index < content.Length; index++)
        {
            var current = content[index];
            if (current == '(')
            {
                if (depth > 0)
                {
                    bytes.Add((byte)current);
                }

                depth++;
                continue;
            }

            if (current == ')')
            {
                depth--;
                if (depth == 0)
                {
                    break;
                }

                bytes.Add((byte)current);
                continue;
            }

            if (current == '\\' && index + 1 < content.Length)
            {
                AppendEscapedByte(content, ref index, bytes);
                continue;
            }

            bytes.Add((byte)current);
        }

        return DecodePdfString(bytes.ToArray());
    }

    private static void AppendEscapedByte(string content, ref int index, List<byte> bytes)
    {
        var escaped = content[++index];
        switch (escaped)
        {
            case 'n':
                bytes.Add((byte)'\n');
                break;
            case 'r':
                bytes.Add((byte)'\r');
                break;
            case 't':
                bytes.Add((byte)'\t');
                break;
            case 'b':
                bytes.Add((byte)'\b');
                break;
            case 'f':
                bytes.Add((byte)'\f');
                break;
            case '\r':
                if (index + 1 < content.Length && content[index + 1] == '\n')
                {
                    index++;
                }

                break;
            case '\n':
                break;
            default:
                if (escaped is >= '0' and <= '7')
                {
                    var octal = escaped.ToString();
                    for (var count = 0; count < 2 && index + 1 < content.Length && content[index + 1] is >= '0' and <= '7'; count++)
                    {
                        octal += content[++index];
                    }

                    bytes.Add(Convert.ToByte(octal, 8));
                }
                else
                {
                    bytes.Add((byte)escaped);
                }

                break;
        }
    }

    private static string ReadHexString(string content, ref int index)
    {
        index++;
        var hex = new StringBuilder();

        while (index < content.Length && content[index] != '>')
        {
            if (!char.IsWhiteSpace(content[index]))
            {
                hex.Append(content[index]);
            }

            index++;
        }

        if (hex.Length % 2 == 1)
        {
            hex.Append('0');
        }

        var bytes = new byte[hex.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            if (!byte.TryParse(hex.ToString(i * 2, 2), System.Globalization.NumberStyles.HexNumber, null, out bytes[i]))
            {
                return string.Empty;
            }
        }

        return DecodePdfString(bytes);
    }

    private static string DecodePdfString(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (LooksLikeUtf16BigEndian(bytes))
        {
            return Encoding.BigEndianUnicode.GetString(bytes);
        }

        return Latin1.GetString(bytes);
    }

    private static bool LooksLikeUtf16BigEndian(byte[] bytes)
        => bytes.Length >= 4 && bytes.Length % 2 == 0 && bytes.Where((_, index) => index % 2 == 0).Count(value => value == 0) > bytes.Length / 4;

    private static void AppendPreviousTextToken(IReadOnlyList<string> tokens, int operatorIndex, StringBuilder builder)
    {
        if (operatorIndex == 0)
        {
            return;
        }

        AppendText(builder, tokens[operatorIndex - 1]);
    }

    private static void AppendPreviousArrayText(IReadOnlyList<string> tokens, int operatorIndex, StringBuilder builder)
    {
        var depth = 0;
        var start = -1;

        for (var i = operatorIndex - 1; i >= 0; i--)
        {
            if (tokens[i] == "]")
            {
                depth++;
            }
            else if (tokens[i] == "[")
            {
                depth--;
                if (depth == 0)
                {
                    start = i;
                    break;
                }
            }
        }

        if (start < 0)
        {
            return;
        }

        for (var i = start + 1; i < operatorIndex; i++)
        {
            if (tokens[i] is "[" or "]" || double.TryParse(tokens[i], out _))
            {
                continue;
            }

            AppendText(builder, tokens[i]);
        }
    }

    private static void AppendText(StringBuilder builder, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        if (builder.Length > 0 && !char.IsWhiteSpace(builder[^1]) && !StartsWithPunctuation(text))
        {
            builder.Append(' ');
        }

        builder.Append(text);
    }

    private static bool StartsWithPunctuation(string text)
        => text.Length > 0 && char.IsPunctuation(text[0]);

    private static void AppendSoftLineBreak(StringBuilder builder)
    {
        if (builder.Length > 0 && builder[^1] != '\n')
        {
            builder.AppendLine();
        }
    }

    private static string NormalizeWhitespace(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var lines = text
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n')
            .Select(line => string.Join(' ', line.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim())
            .Where(line => line.Length > 0);

        return string.Join(Environment.NewLine, lines);
    }

    private static int FindAscii(byte[] bytes, string value, int startIndex)
    {
        var valueBytes = Encoding.ASCII.GetBytes(value);
        for (var i = startIndex; i <= bytes.Length - valueBytes.Length; i++)
        {
            var matched = true;
            for (var j = 0; j < valueBytes.Length; j++)
            {
                if (bytes[i + j] != valueBytes[j])
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
            {
                return i;
            }
        }

        return -1;
    }
}

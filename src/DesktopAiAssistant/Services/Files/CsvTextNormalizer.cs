using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DesktopAiAssistant.Services.Files;

internal static class CsvTextNormalizer
{
    public static string Normalize(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return string.Empty;
        }

        var rows = ParseRows(csv);
        var builder = new StringBuilder();

        foreach (var row in rows)
        {
            if (row.Count == 0 || row.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            builder.AppendLine(string.Join('\t', row.Select(cell => cell.Trim())));
        }

        return builder.ToString().Trim();
    }

    private static List<List<string>> ParseRows(string csv)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < csv.Length; i++)
        {
            var current = csv[i];
            if (current == '"')
            {
                if (inQuotes && i + 1 < csv.Length && csv[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }

                continue;
            }

            if (!inQuotes && current == ',')
            {
                row.Add(cell.ToString());
                cell.Clear();
                continue;
            }

            if (!inQuotes && (current == '\r' || current == '\n'))
            {
                row.Add(cell.ToString());
                cell.Clear();
                rows.Add(row);
                row = [];

                if (current == '\r' && i + 1 < csv.Length && csv[i + 1] == '\n')
                {
                    i++;
                }

                continue;
            }

            cell.Append(current);
        }

        row.Add(cell.ToString());
        rows.Add(row);
        return rows;
    }
}

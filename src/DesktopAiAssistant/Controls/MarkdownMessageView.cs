using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace DesktopAiAssistant.Controls;

public sealed class MarkdownMessageView : StackPanel
{
    public static readonly DependencyProperty MarkdownProperty =
        DependencyProperty.Register(
            nameof(Markdown),
            typeof(string),
            typeof(MarkdownMessageView),
            new PropertyMetadata(string.Empty, OnRenderPropertyChanged));

    public static readonly DependencyProperty IsAssistantProperty =
        DependencyProperty.Register(
            nameof(IsAssistant),
            typeof(bool),
            typeof(MarkdownMessageView),
            new PropertyMetadata(true, OnRenderPropertyChanged));

    public static readonly DependencyProperty IsDarkThemeProperty =
        DependencyProperty.Register(
            nameof(IsDarkTheme),
            typeof(bool),
            typeof(MarkdownMessageView),
            new PropertyMetadata(true, OnRenderPropertyChanged));

    public string Markdown
    {
        get => (string)GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    public bool IsAssistant
    {
        get => (bool)GetValue(IsAssistantProperty);
        set => SetValue(IsAssistantProperty, value);
    }

    public bool IsDarkTheme
    {
        get => (bool)GetValue(IsDarkThemeProperty);
        set => SetValue(IsDarkThemeProperty, value);
    }

    public MarkdownMessageView()
    {
        Orientation = Orientation.Vertical;
        Render();
    }

    private static void OnRenderPropertyChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e)
    {
        ((MarkdownMessageView)dependencyObject).Render();
    }

    private void Render()
    {
        Children.Clear();
        var markdown = Markdown ?? string.Empty;
        var lines = markdown.ReplaceLineEndings("\n").Split('\n');

        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                var codeLines = new List<string>();
                index++;
                while (index < lines.Length && !lines[index].TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    codeLines.Add(lines[index]);
                    index++;
                }

                AddCodeBlock(string.Join(Environment.NewLine, codeLines));
                continue;
            }

            if (IsTableStart(lines, index))
            {
                var tableLines = new List<string> { lines[index] };
                index += 2;
                while (index < lines.Length && LooksLikeTableRow(lines[index]))
                {
                    tableLines.Add(lines[index]);
                    index++;
                }

                index--;
                AddTable(tableLines);
                continue;
            }

            var trimmed = line.Trim();
            if (trimmed.StartsWith("### ", StringComparison.Ordinal))
            {
                AddText(trimmed[4..], 12.4, FontWeights.SemiBold, bottom: 5);
                continue;
            }

            if (trimmed.StartsWith("## ", StringComparison.Ordinal))
            {
                AddText(trimmed[3..], 12.8, FontWeights.SemiBold, bottom: 5);
                continue;
            }

            if (trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                AddText(trimmed[2..], 13.2, FontWeights.SemiBold, bottom: 6);
                continue;
            }

            if (trimmed is "---" or "----" or "***")
            {
                Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(0, 5, 0, 6),
                    Background = Brush(IsDarkTheme ? "#2B2D31" : "#D9DEE8")
                });
                continue;
            }

            var listMatch = Regex.Match(trimmed, @"^(\d+[.)]|[-*+])\s+(.+)$");
            if (listMatch.Success)
            {
                var marker = listMatch.Groups[1].Value;
                AddText($"{(marker is "-" or "*" or "+" ? "•" : marker)} {listMatch.Groups[2].Value}", 12.2, FontWeights.Normal, left: 3, bottom: 3);
                continue;
            }

            AddText(trimmed, 12.25, FontWeights.Normal, bottom: 4);
        }

        if (Children.Count == 0)
        {
            AddText(string.Empty, 12.25, FontWeights.Normal, bottom: 0);
        }
    }

    private void AddText(string text, double fontSize, FontWeight weight, double left = 0, double bottom = 4)
    {
        var block = new TextBlock
        {
            FontSize = fontSize,
            FontWeight = weight,
            Foreground = Brush(IsDarkTheme ? "#F4F4F5" : "#1F2937"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = fontSize + 4,
            Margin = new Thickness(left, 0, 0, bottom)
        };

        AddFormattedInlines(block, text);
        Children.Add(block);
    }

    private void AddCodeBlock(string code)
    {
        Children.Add(new Border
        {
            Padding = new Thickness(9, 7, 9, 7),
            Margin = new Thickness(0, 4, 0, 6),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = Brush(IsDarkTheme ? "#34363C" : "#D8DEE9"),
            Background = Brush(IsDarkTheme ? "#101113" : "#F5F7FA"),
            Child = new TextBlock
            {
                Text = code,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.4,
                Foreground = Brush(IsDarkTheme ? "#E5E7EB" : "#111827"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 15.5
            }
        });
    }

    private void AddTable(IReadOnlyList<string> rows)
    {
        var parsedRows = rows.Select(ParseTableRow).Where(row => row.Count > 0).ToArray();
        if (parsedRows.Length == 0)
        {
            return;
        }

        var columnCount = Math.Min(parsedRows.Max(row => row.Count), 4);
        var grid = new Grid { Margin = new Thickness(0, 5, 0, 7) };
        for (var column = 0; column < columnCount; column++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        for (var rowIndex = 0; rowIndex < parsedRows.Length; rowIndex++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var column = 0; column < columnCount; column++)
            {
                var cell = column < parsedRows[rowIndex].Count ? parsedRows[rowIndex][column] : string.Empty;
                var border = new Border
                {
                    Padding = new Thickness(7, 5, 7, 5),
                    BorderThickness = new Thickness(0.7),
                    BorderBrush = Brush(IsDarkTheme ? "#36383F" : "#D5DBE6"),
                    Background = rowIndex == 0
                        ? Brush(IsDarkTheme ? "#23252A" : "#EEF2F7")
                        : Brush(IsDarkTheme ? "#17181B" : "#FFFFFF"),
                    Child = new TextBlock
                    {
                        Text = cell,
                        FontSize = 11.3,
                        FontWeight = rowIndex == 0 ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = Brush(IsDarkTheme ? "#F3F4F6" : "#1F2937"),
                        TextWrapping = TextWrapping.Wrap,
                        LineHeight = 15
                    }
                };

                Grid.SetRow(border, rowIndex);
                Grid.SetColumn(border, column);
                grid.Children.Add(border);
            }
        }

        Children.Add(grid);
    }

    private static bool IsTableStart(IReadOnlyList<string> lines, int index)
    {
        return index + 1 < lines.Count &&
               LooksLikeTableRow(lines[index]) &&
               Regex.IsMatch(lines[index + 1].Trim(), @"^\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)+\|?$");
    }

    private static bool LooksLikeTableRow(string line)
    {
        return line.Count(character => character == '|') >= 2;
    }

    private static List<string> ParseTableRow(string line)
    {
        return line.Trim()
            .Trim('|')
            .Split('|')
            .Select(cell => cell.Trim())
            .ToList();
    }

    private void AddFormattedInlines(TextBlock block, string text)
    {
        foreach (var part in Regex.Split(text, @"(\*\*.*?\*\*|`.*?`)"))
        {
            if (string.IsNullOrEmpty(part))
            {
                continue;
            }

            if (part.StartsWith("**", StringComparison.Ordinal) && part.EndsWith("**", StringComparison.Ordinal) && part.Length > 4)
            {
                block.Inlines.Add(new Bold(new Run(part[2..^2])));
            }
            else if (part.StartsWith('`') && part.EndsWith('`') && part.Length > 2)
            {
                block.Inlines.Add(new Run(part[1..^1])
                {
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = Math.Max(10.8, block.FontSize - 0.8),
                    Foreground = Brush(IsDarkTheme ? "#A7F3D0" : "#047857")
                });
            }
            else
            {
                block.Inlines.Add(new Run(part));
            }
        }
    }

    private static Brush Brush(string color)
    {
        return (Brush)new BrushConverter().ConvertFromString(color)!;
    }
}

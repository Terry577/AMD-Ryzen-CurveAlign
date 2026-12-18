// SPDX-License-Identifier: GPL-3.0-only
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace CurveAlign.App.Presentation;

public static partial class MarkdownDocumentRenderer
{
    private static readonly Brush Text = Brush("#17243A");
    private static readonly Brush Muted = Brush("#66758D");
    private static readonly Brush Primary = Brush("#2563EB");
    private static readonly Brush CodeBackground = Brush("#F1F5FA");

    public static FlowDocument Render(string markdown)
    {
        var document = new FlowDocument
        {
            PagePadding = new Thickness(26, 20, 28, 28),
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"),
            FontSize = 13,
            Foreground = Text,
            LineHeight = 21,
        };
        var paragraphText = new StringBuilder();
        System.Windows.Documents.List? currentList = null;
        Paragraph? currentListParagraph = null;
        Paragraph? codeParagraph = null;
        var inCode = false;

        void FlushParagraph()
        {
            if (paragraphText.Length == 0)
                return;
            var paragraph = Paragraph(paragraphText.ToString().Trim(), 0, 0, 0, 11);
            document.Blocks.Add(paragraph);
            paragraphText.Clear();
        }

        foreach (var rawLine in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = rawLine.TrimEnd();
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                FlushParagraph();
                currentList = null;
                currentListParagraph = null;
                if (!inCode)
                {
                    codeParagraph = new Paragraph
                    {
                        Margin = new Thickness(0, 5, 0, 13),
                        Padding = new Thickness(12, 9, 12, 9),
                        Background = CodeBackground,
                        FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                        FontSize = 12,
                        LineHeight = 18,
                    };
                    document.Blocks.Add(codeParagraph);
                }
                inCode = !inCode;
                continue;
            }
            if (inCode)
            {
                codeParagraph!.Inlines.Add(new Run(line));
                codeParagraph.Inlines.Add(new LineBreak());
                continue;
            }
            if (string.IsNullOrWhiteSpace(line))
            {
                FlushParagraph();
                currentList = null;
                currentListParagraph = null;
                continue;
            }

            var heading = Heading().Match(line);
            if (heading.Success)
            {
                FlushParagraph();
                currentList = null;
                var level = heading.Groups["marks"].Value.Length;
                var title = new Paragraph
                {
                    Margin = level == 1
                        ? new Thickness(0, 0, 0, 16)
                        : new Thickness(0, level == 2 ? 18 : 12, 0, 8),
                    FontSize = level switch
                    {
                        1 => 25,
                        2 => 19,
                        _ => 15,
                    },
                    FontWeight = level == 1 ? FontWeights.Bold : FontWeights.SemiBold,
                    Foreground = level == 1 ? Text : Primary,
                    LineHeight = level == 1 ? 34 : 26,
                };
                AddInlineMarkdown(title.Inlines, heading.Groups["text"].Value);
                document.Blocks.Add(title);
                continue;
            }

            var bullet = Bullet().Match(line);
            if (bullet.Success)
            {
                FlushParagraph();
                if (currentList is null)
                {
                    currentList = new System.Windows.Documents.List
                    {
                        MarkerStyle = TextMarkerStyle.Disc,
                        MarkerOffset = 8,
                        Margin = new Thickness(22, 1, 0, 10),
                        Padding = new Thickness(0),
                    };
                    document.Blocks.Add(currentList);
                }
                currentListParagraph = Paragraph(bullet.Groups["text"].Value, 0, 0, 0, 4);
                currentList.ListItems.Add(new ListItem(currentListParagraph));
                continue;
            }

            var ordered = Ordered().Match(line);
            if (ordered.Success)
            {
                FlushParagraph();
                if (currentList is null || currentList.MarkerStyle != TextMarkerStyle.Decimal)
                {
                    currentList = new System.Windows.Documents.List
                    {
                        MarkerStyle = TextMarkerStyle.Decimal,
                        MarkerOffset = 8,
                        Margin = new Thickness(24, 1, 0, 10),
                    };
                    document.Blocks.Add(currentList);
                }
                currentListParagraph = Paragraph(ordered.Groups["text"].Value, 0, 0, 0, 4);
                currentList.ListItems.Add(new ListItem(currentListParagraph));
                continue;
            }

            if (currentList is not null &&
                currentListParagraph is not null &&
                line.Length != line.TrimStart().Length)
            {
                currentListParagraph.Inlines.Add(new Run(" "));
                AddInlineMarkdown(currentListParagraph.Inlines, line.Trim());
                continue;
            }
            currentList = null;
            currentListParagraph = null;
            if (line.StartsWith('>'))
            {
                FlushParagraph();
                var quote = Paragraph(line.TrimStart('>', ' '), 14, 10, 14, 12);
                quote.Background = Brush("#F2F6FF");
                quote.Foreground = Muted;
                quote.BorderBrush = Brush("#C8D8FF");
                quote.BorderThickness = new Thickness(3, 0, 0, 0);
                document.Blocks.Add(quote);
                continue;
            }
            if (line is "---" or "***")
            {
                FlushParagraph();
                document.Blocks.Add(new BlockUIContainer(new Border
                {
                    Height = 1,
                    Margin = new Thickness(0, 8, 0, 12),
                    Background = Brush("#E1E8F2"),
                }));
                continue;
            }

            if (paragraphText.Length != 0)
                paragraphText.Append(' ');
            paragraphText.Append(line);
        }
        FlushParagraph();
        return document;
    }

    private static Paragraph Paragraph(
        string text,
        double left,
        double top,
        double right,
        double bottom)
    {
        var paragraph = new Paragraph
        {
            Margin = new Thickness(left, top, right, bottom),
        };
        AddInlineMarkdown(paragraph.Inlines, text);
        return paragraph;
    }

    private static void AddInlineMarkdown(InlineCollection inlines, string text)
    {
        var position = 0;
        foreach (Match match in InlineToken().Matches(text))
        {
            if (match.Index > position)
                inlines.Add(new Run(text[position..match.Index]));
            if (match.Groups["bold"].Success)
            {
                inlines.Add(new Bold(new Run(match.Groups["bold"].Value)));
            }
            else if (match.Groups["code"].Success)
            {
                inlines.Add(new Run(match.Groups["code"].Value)
                {
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontSize = 12,
                    Background = CodeBackground,
                    Foreground = Brush("#1E40AF"),
                });
            }
            else if (match.Groups["label"].Success)
            {
                inlines.Add(new Run(match.Groups["label"].Value) { Foreground = Primary });
            }
            else
            {
                inlines.Add(new Run(match.Value));
            }
            position = match.Index + match.Length;
        }
        if (position < text.Length)
            inlines.Add(new Run(text[position..]));
    }

    private static SolidColorBrush Brush(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }

    [GeneratedRegex(@"^(?<marks>#{1,3})\s+(?<text>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s*[-*]\s+(?<text>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Bullet();

    [GeneratedRegex(@"^\s*\d+\.\s+(?<text>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Ordered();

    [GeneratedRegex(
        @"\*\*(?<bold>[^*]+)\*\*|`(?<code>[^`]+)`|\[(?<label>[^\]]+)\]\((?<url>https?://[^)]+)\)",
        RegexOptions.CultureInvariant)]
    private static partial Regex InlineToken();
}

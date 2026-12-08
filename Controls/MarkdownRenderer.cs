using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StickyNotesPro.Models;
using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfImage = System.Windows.Controls.Image;

namespace StickyNotesPro.Controls;

public static class MarkdownRenderer
{
    private static readonly Regex TodoRegex = new(@"^(\s*[-*]\s+)\[([ xX])\]\s*(.*)$", RegexOptions.Compiled);
    private static readonly Regex BulletRegex = new(@"^(\s*)[-*+]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex OrderedRegex = new(@"^(\s*)(\d+)\.\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex HeadingRegex = new(@"^(#{1,3})\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex DividerRegex = new(@"^\s*(-{3,}|\*{3,}|_{3,})\s*$", RegexOptions.Compiled);
    private static readonly Regex ImageLineRegex = new(@"^\s*!\[([^\]]*)\]\(([^)]+)\)\s*$", RegexOptions.Compiled);

    private static readonly Regex InlineRegex = new(
        @"(`[^`]+`|==[^=]+==|\*\*[^*]+\*\*|~~[^~]+~~|\*[^*]+\*|\[([^\]]+)\]\((https?://[^\s)]+)\))",
        RegexOptions.Compiled);

    public static StackPanel Render(
        string? markdown,
        NoteTheme theme,
        Action<int, bool> onTodoToggled,
        Func<string, string>? resolveImagePath = null,
        Action<string>? onImageClicked = null)
    {
        var root = new StackPanel
        {
            Orientation = WpfOrientation.Vertical
        };

        if (string.IsNullOrWhiteSpace(markdown))
        {
            root.Children.Add(new TextBlock
            {
                Text = "暂无内容，点击顶部 ✏️ 或按 Ctrl+E 开始编辑…",
                Foreground = theme.MutedForegroundBrush,
                FontStyle = FontStyles.Italic,
                FontSize = 13,
                Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
            return root;
        }

        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        bool inCodeBlock = false;
        var codeBuffer = new List<string>();

        for (int i = 0; i < lines.Length; i++)
        {
            var rawLine = lines[i];
            var trimmed = rawLine.Trim();

            if (trimmed.StartsWith("```"))
            {
                if (!inCodeBlock)
                {
                    inCodeBlock = true;
                    codeBuffer.Clear();
                }
                else
                {
                    inCodeBlock = false;
                    root.Children.Add(CreateCodeBlock(string.Join("\n", codeBuffer), theme));
                    codeBuffer.Clear();
                }
                continue;
            }

            if (inCodeBlock)
            {
                codeBuffer.Add(rawLine);
                continue;
            }

            if (string.IsNullOrWhiteSpace(rawLine))
            {
                root.Children.Add(new Border { Height = 6 });
                continue;
            }

            if (DividerRegex.IsMatch(rawLine))
            {
                root.Children.Add(new Border
                {
                    Height = 1,
                    Background = theme.BorderBrush,
                    Margin = new Thickness(0, 8, 0, 8),
                    Opacity = 0.85
                });
                continue;
            }

            // Image line: ![alt](path)
            var imgMatch = ImageLineRegex.Match(rawLine);
            if (imgMatch.Success)
            {
                string alt = imgMatch.Groups[1].Value;
                string rawPath = imgMatch.Groups[2].Value.Trim();
                string fullPath = resolveImagePath != null ? resolveImagePath(rawPath) : rawPath;
                root.Children.Add(CreateImageBlock(fullPath, alt, theme, onImageClicked));
                continue;
            }

            // Heading
            var headingMatch = HeadingRegex.Match(rawLine);
            if (headingMatch.Success)
            {
                int level = headingMatch.Groups[1].Value.Length;
                string text = headingMatch.Groups[2].Value;
                var tb = CreateInlineTextBlock(text, theme, false);
                tb.FontWeight = FontWeights.SemiBold;
                tb.FontSize = level switch { 1 => 17.5, 2 => 15.5, _ => 14 };
                tb.Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 4);
                root.Children.Add(tb);
                continue;
            }

            // Blockquote
            if (rawLine.TrimStart().StartsWith(">"))
            {
                var quoteText = rawLine.TrimStart().TrimStart('>').TrimStart();
                var border = new Border
                {
                    BorderBrush = theme.AccentBrush,
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Background = theme.SurfaceBrush,
                    CornerRadius = new CornerRadius(0, 4, 4, 0),
                    Padding = new Thickness(9, 5, 8, 5),
                    Margin = new Thickness(0, 3, 0, 3)
                };
                var tb = CreateInlineTextBlock(quoteText, theme, false);
                tb.Foreground = theme.MutedForegroundBrush;
                border.Child = tb;
                root.Children.Add(border);
                continue;
            }

            // Todo item
            var todoMatch = TodoRegex.Match(rawLine);
            if (todoMatch.Success)
            {
                int lineIndex = i;
                bool isChecked = todoMatch.Groups[2].Value.Equals("x", StringComparison.OrdinalIgnoreCase);
                string taskText = todoMatch.Groups[3].Value;

                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var cb = new WpfCheckBox
                {
                    IsChecked = isChecked,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 3, 7, 0),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                cb.Checked += (_, _) => onTodoToggled(lineIndex, true);
                cb.Unchecked += (_, _) => onTodoToggled(lineIndex, false);

                var tb = CreateInlineTextBlock(taskText, theme, isChecked);
                tb.VerticalAlignment = VerticalAlignment.Center;
                tb.Cursor = System.Windows.Input.Cursors.Hand;
                tb.MouseLeftButtonUp += (_, _) => onTodoToggled(lineIndex, !isChecked);

                Grid.SetColumn(cb, 0);
                Grid.SetColumn(tb, 1);
                row.Children.Add(cb);
                row.Children.Add(tb);
                root.Children.Add(row);
                continue;
            }

            // Bullet list
            var bulletMatch = BulletRegex.Match(rawLine);
            if (bulletMatch.Success)
            {
                int indent = Math.Min(bulletMatch.Groups[1].Value.Length / 2, 3) * 14;
                var row = new Grid { Margin = new Thickness(indent, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var dot = new TextBlock
                {
                    Text = "•",
                    Foreground = theme.AccentBrush,
                    FontWeight = FontWeights.Bold,
                    FontSize = 14,
                    VerticalAlignment = VerticalAlignment.Top
                };
                var tb = CreateInlineTextBlock(bulletMatch.Groups[2].Value, theme, false);

                Grid.SetColumn(dot, 0);
                Grid.SetColumn(tb, 1);
                row.Children.Add(dot);
                row.Children.Add(tb);
                root.Children.Add(row);
                continue;
            }

            // Ordered list
            var orderedMatch = OrderedRegex.Match(rawLine);
            if (orderedMatch.Success)
            {
                int indent = Math.Min(orderedMatch.Groups[1].Value.Length / 2, 3) * 14;
                var row = new Grid { Margin = new Thickness(indent, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var num = new TextBlock
                {
                    Text = orderedMatch.Groups[2].Value + ". ",
                    Foreground = theme.AccentBrush,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 13.5,
                    VerticalAlignment = VerticalAlignment.Top
                };
                var tb = CreateInlineTextBlock(orderedMatch.Groups[3].Value, theme, false);

                Grid.SetColumn(num, 0);
                Grid.SetColumn(tb, 1);
                row.Children.Add(num);
                row.Children.Add(tb);
                root.Children.Add(row);
                continue;
            }

            // Regular paragraph line
            var para = CreateInlineTextBlock(rawLine, theme, false);
            para.Margin = new Thickness(0, 1.5, 0, 1.5);
            root.Children.Add(para);
        }

        if (inCodeBlock && codeBuffer.Count > 0)
        {
            root.Children.Add(CreateCodeBlock(string.Join("\n", codeBuffer), theme));
        }

        return root;
    }

    public static string ToggleTodoLine(string content, int lineIndex, bool isChecked)
    {
        var lines = content.Replace("\r\n", "\n").Split('\n');
        if (lineIndex < 0 || lineIndex >= lines.Length) return content;

        var m = TodoRegex.Match(lines[lineIndex]);
        if (!m.Success) return content;

        var mark = isChecked ? "x" : " ";
        lines[lineIndex] = $"{m.Groups[1].Value}[{mark}] {m.Groups[3].Value}";
        return string.Join(Environment.NewLine, lines);
    }

    private static UIElement CreateImageBlock(string fullPath, string alt, NoteTheme theme, Action<string>? onImageClicked)
    {
        if (!string.IsNullOrWhiteSpace(fullPath) && File.Exists(fullPath))
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bitmap.UriSource = new Uri(fullPath, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();

                var img = new WpfImage
                {
                    Source = bitmap,
                    Stretch = Stretch.Uniform,
                    MaxHeight = 320,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = string.IsNullOrWhiteSpace(alt) ? "点击在内置看图器中缩放/旋转/框选裁剪" : $"{alt}（点击内置查看与编辑）"
                };

                var container = new Border
                {
                    BorderBrush = theme.BorderBrush,
                    BorderThickness = new Thickness(1),
                    Background = theme.SurfaceBrush,
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(4),
                    Margin = new Thickness(0, 5, 0, 5),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                    Child = img
                };

                container.MouseLeftButtonUp += (_, e) =>
                {
                    if (e.ClickCount == 1)
                    {
                        if (onImageClicked != null)
                        {
                            onImageClicked(fullPath);
                        }
                        else
                        {
                            try { Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true }); }
                            catch { }
                        }
                        e.Handled = true;
                    }
                };

                return container;
            }
            catch { }
        }

        return new Border
        {
            Background = theme.SurfaceBrush,
            BorderBrush = theme.BorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 5, 8, 5),
            Margin = new Thickness(0, 4, 0, 4),
            Child = new TextBlock
            {
                Text = $"🖼 图片未找到：{(string.IsNullOrWhiteSpace(alt) ? Path.GetFileName(fullPath) : alt)}",
                Foreground = theme.MutedForegroundBrush,
                FontSize = 12
            }
        };
    }

    private static Border CreateCodeBlock(string code, NoteTheme theme)
    {
        return new Border
        {
            Background = theme.SurfaceBrush,
            BorderBrush = theme.BorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 7, 9, 7),
            Margin = new Thickness(0, 4, 0, 4),
            Child = new TextBlock
            {
                Text = code,
                FontFamily = new WpfFontFamily("Cascadia Mono, Consolas, Courier New"),
                FontSize = 12.2,
                Foreground = theme.ForegroundBrush,
                TextWrapping = TextWrapping.Wrap
            }
        };
    }

    private static TextBlock CreateInlineTextBlock(string text, NoteTheme theme, bool strikethrough)
    {
        var tb = new TextBlock
        {
            FontSize = 13.5,
            LineHeight = 21,
            TextWrapping = TextWrapping.Wrap,
            Foreground = strikethrough ? theme.MutedForegroundBrush : theme.ForegroundBrush
        };

        if (strikethrough)
        {
            tb.TextDecorations = TextDecorations.Strikethrough;
        }

        int lastIdx = 0;
        foreach (Match m in InlineRegex.Matches(text))
        {
            if (m.Index > lastIdx)
            {
                tb.Inlines.Add(new Run(text[lastIdx..m.Index]));
            }

            string token = m.Value;
            if (token.StartsWith("`") && token.EndsWith("`") && token.Length >= 2)
            {
                var codeSpan = new Run(" " + token[1..^1] + " ")
                {
                    FontFamily = new WpfFontFamily("Cascadia Mono, Consolas, Courier New"),
                    FontSize = 12.3,
                    Background = theme.SurfaceBrush,
                    Foreground = theme.AccentBrush
                };
                tb.Inlines.Add(codeSpan);
            }
            else if (token.StartsWith("==") && token.EndsWith("==") && token.Length >= 4)
            {
                var hlSpan = new Run(" " + token[2..^2] + " ")
                {
                    Background = theme.HighlightBgBrush,
                    Foreground = theme.HighlightFgBrush,
                    FontWeight = FontWeights.Medium
                };
                tb.Inlines.Add(hlSpan);
            }
            else if (token.StartsWith("**") && token.EndsWith("**") && token.Length >= 4)
            {
                tb.Inlines.Add(new Run(token[2..^2]) { FontWeight = FontWeights.Bold });
            }
            else if (token.StartsWith("~~") && token.EndsWith("~~") && token.Length >= 4)
            {
                tb.Inlines.Add(new Run(token[2..^2])
                {
                    TextDecorations = TextDecorations.Strikethrough,
                    Foreground = theme.MutedForegroundBrush
                });
            }
            else if (token.StartsWith("*") && token.EndsWith("*") && token.Length >= 2)
            {
                tb.Inlines.Add(new Run(token[1..^1]) { FontStyle = FontStyles.Italic });
            }
            else if (m.Groups[2].Success && m.Groups[3].Success)
            {
                string label = m.Groups[2].Value;
                string url = m.Groups[3].Value;
                var link = new Hyperlink(new Run(label))
                {
                    Foreground = theme.AccentBrush
                };
                link.Click += (_, _) =>
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                    }
                    catch { }
                };
                tb.Inlines.Add(link);
            }
            else
            {
                tb.Inlines.Add(new Run(token));
            }

            lastIdx = m.Index + m.Length;
        }

        if (lastIdx < text.Length)
        {
            tb.Inlines.Add(new Run(text[lastIdx..]));
        }

        return tb;
    }
}

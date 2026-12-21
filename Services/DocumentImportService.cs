using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Xml.Linq;
using StickyNotesPro.Models;

namespace StickyNotesPro.Services;

public static class DocumentImportService
{
    public static readonly string[] SupportedExtensions =
    {
        ".md", ".markdown", ".txt", ".log", ".ini", ".cfg", ".conf",
        ".json", ".xml", ".yaml", ".yml", ".csv", ".tsv",
        ".html", ".htm", ".rtf", ".docx",
        ".cs", ".py", ".js", ".ts", ".sql", ".bat", ".ps1", ".sh"
    };

    public const string OpenFileDialogFilter =
        "常用文档 (*.md;*.markdown;*.txt;*.docx;*.rtf;*.html;*.htm;*.csv;*.json;*.xml;*.yaml;*.yml;*.log;*.ini)|" +
        "*.md;*.markdown;*.txt;*.docx;*.rtf;*.html;*.htm;*.csv;*.tsv;*.json;*.xml;*.yaml;*.yml;*.log;*.ini;*.cfg;*.conf;*.cs;*.py;*.js;*.ts;*.sql;*.bat;*.ps1;*.sh|" +
        "Markdown (*.md;*.markdown)|*.md;*.markdown|" +
        "文本与日志 (*.txt;*.log;*.ini;*.cfg;*.conf)|*.txt;*.log;*.ini;*.cfg;*.conf|" +
        "Word 与富文本 (*.docx;*.rtf)|*.docx;*.rtf|" +
        "数据与网页 (*.json;*.xml;*.yaml;*.yml;*.csv;*.tsv;*.html;*.htm)|*.json;*.xml;*.yaml;*.yml;*.csv;*.tsv;*.html;*.htm|" +
        "所有文件 (*.*)|*.*";

    private static bool _encodingRegistered;

    private static void EnsureEncodingProvider()
    {
        if (_encodingRegistered) return;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        _encodingRegistered = true;
    }

    public static bool IsSupportedDocumentExtension(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return SupportedExtensions.Contains(ext);
    }

    public static NoteItem ImportFileAsNote(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("找不到指定的文档文件。", filePath);

        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var fileNameTitle = Path.GetFileNameWithoutExtension(filePath).Trim();
        if (string.IsNullOrWhiteSpace(fileNameTitle))
            fileNameTitle = "导入文档";

        string rawContent;
        bool isMarkdown = false;
        string? yamlTitle = null;
        string? yamlGroup = null;
        string? yamlColor = null;
        var yamlTags = new List<string>();

        switch (ext)
        {
            case ".docx":
                rawContent = ReadDocxText(filePath);
                break;

            case ".rtf":
                rawContent = ReadRtfText(filePath);
                break;

            case ".html":
            case ".htm":
                rawContent = ReadHtmlAsText(filePath);
                break;

            case ".md":
            case ".markdown":
                isMarkdown = true;
                rawContent = ReadTextWithSmartEncoding(filePath);
                rawContent = ParseYamlFrontMatter(rawContent, out yamlTitle, out yamlGroup, out yamlColor, out yamlTags);
                break;

            case ".json":
            case ".xml":
            case ".yaml":
            case ".yml":
            case ".cs":
            case ".py":
            case ".js":
            case ".ts":
            case ".sql":
            case ".bat":
            case ".ps1":
            case ".sh":
                rawContent = ReadTextWithSmartEncoding(filePath);
                break;

            default:
                rawContent = ReadTextWithSmartEncoding(filePath);
                break;
        }

        // Normalize line endings cleanly
        rawContent = (rawContent ?? "").Replace("\r\n", "\n").Replace("\r", "\n");

        var note = new NoteItem
        {
            Title = !string.IsNullOrWhiteSpace(yamlTitle) ? yamlTitle.Trim() : fileNameTitle,
            IsCustomTitle = true,
            Content = rawContent.Replace("\n", Environment.NewLine),
            ColorKey = IsValidColorKey(yamlColor) ? yamlColor! : (isMarkdown ? "blue" : "white"),
            Group = (yamlGroup ?? "").Trim(),
            Tags = yamlTags.Count > 0 ? yamlTags : new List<string> { GetDefaultTag(ext) },
            IsOpen = true,
            IsPreviewMode = isMarkdown,
            Width = 420,
            Height = 460,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now
        };

        return note;
    }

    private static bool IsValidColorKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) &&
        NoteThemes.All.Any(t => t.Key.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase));

    private static string GetDefaultTag(string ext) => ext switch
    {
        ".md" or ".markdown" => "Markdown",
        ".txt" or ".log" => "文档",
        ".docx" => "Word",
        ".rtf" => "文档",
        ".csv" or ".tsv" => "表格",
        ".html" or ".htm" => "网页",
        ".json" or ".xml" or ".yaml" or ".yml" or ".ini" or ".cfg" or ".conf" => "配置",
        _ => "代码"
    };

    private static string ReadTextWithSmartEncoding(string filePath)
    {
        EnsureEncodingProvider();
        var bytes = File.ReadAllBytes(filePath);
        if (bytes.Length == 0) return "";

        // Check BOM first
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
            return Encoding.UTF32.GetString(bytes, 4, bytes.Length - 4);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        // Try strict UTF-8
        try
        {
            var utf8Strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return utf8Strict.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // Fallback to GB18030 for legacy Windows Chinese ANSI text files
            return Encoding.GetEncoding("GB18030").GetString(bytes);
        }
    }

    private static string ReadDocxText(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);
        var entry = zip.GetEntry("word/document.xml");
        if (entry == null)
            throw new InvalidDataException("该 .docx 文件缺少 word/document.xml 内容。");

        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

        var body = doc.Root?.Element(w + "body");
        if (body == null) return "";

        var lines = new List<string>();
        foreach (var element in body.Elements())
        {
            if (element.Name == w + "p")
            {
                lines.Add(ExtractDocxParagraphText(element, w));
            }
            else if (element.Name == w + "tbl")
            {
                foreach (var row in element.Elements(w + "tr"))
                {
                    var cells = row.Elements(w + "tc")
                        .Select(tc => string.Join(" ", tc.Elements(w + "p").Select(p => ExtractDocxParagraphText(p, w)).Where(s => !string.IsNullOrWhiteSpace(s))));
                    lines.Add(string.Join("\t", cells));
                }
            }
        }

        return string.Join("\n", lines);
    }

    private static string ExtractDocxParagraphText(XElement paragraph, XNamespace w)
    {
        var sb = new StringBuilder();
        foreach (var node in paragraph.Descendants())
        {
            if (node.Name == w + "t")
                sb.Append(node.Value);
            else if (node.Name == w + "tab")
                sb.Append('\t');
            else if (node.Name == w + "br")
                sb.Append('\n');
        }
        return sb.ToString();
    }

    private static string ReadRtfText(string filePath)
    {
        var doc = new FlowDocument();
        var range = new TextRange(doc.ContentStart, doc.ContentEnd);
        using (var fs = File.OpenRead(filePath))
        {
            range.Load(fs, System.Windows.DataFormats.Rtf);
        }
        return range.Text;
    }

    private static string ReadHtmlAsText(string filePath)
    {
        var html = ReadTextWithSmartEncoding(filePath);
        html = Regex.Replace(html, @"<script[\s\S]*?</script>", "", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"<style[\s\S]*?</style>", "", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"</(p|div|li|tr|h[1-6]|blockquote)>", "\n", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"<[^>]+>", "");
        html = WebUtility.HtmlDecode(html);
        html = Regex.Replace(html, @"\n{3,}", "\n\n");
        return html.Trim();
    }

    private static string ParseYamlFrontMatter(
        string content,
        out string? title,
        out string? group,
        out string? color,
        out List<string> tags)
    {
        title = null;
        group = null;
        color = null;
        tags = new List<string>();

        var normalized = (content ?? "").Replace("\r\n", "\n");
        if (!normalized.StartsWith("---\n")) return content ?? "";

        int endIdx = normalized.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        if (endIdx < 0) return content ?? "";

        var header = normalized[4..endIdx];
        var body = normalized[(endIdx + 5)..].TrimStart('\n');

        foreach (var rawLine in header.Split('\n'))
        {
            var line = rawLine.Trim();
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var key = line[..colon].Trim().ToLowerInvariant();
            var val = line[(colon + 1)..].Trim();

            switch (key)
            {
                case "title":
                    title = UnquoteYaml(val);
                    break;
                case "group":
                    group = UnquoteYaml(val);
                    break;
                case "color":
                    color = UnquoteYaml(val);
                    break;
                case "tags":
                    var inner = val.Trim().Trim('[', ']');
                    if (!string.IsNullOrWhiteSpace(inner))
                    {
                        foreach (var part in inner.Split(new[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            var t = UnquoteYaml(part).TrimStart('#').Trim();
                            if (!string.IsNullOrWhiteSpace(t) && !tags.Any(x => x.Equals(t, StringComparison.OrdinalIgnoreCase)))
                                tags.Add(t);
                        }
                    }
                    break;
            }
        }

        return body;
    }

    private static string UnquoteYaml(string s)
    {
        var t = (s ?? "").Trim();
        if (t.Length >= 2 && ((t.StartsWith('"') && t.EndsWith('"')) || (t.StartsWith('\'') && t.EndsWith('\''))))
            t = t[1..^1];
        return t.Replace("\\\"", "\"").Replace("\\\\", "\\").Trim();
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Xml.Linq;
using StickyNotesPro.Models;
using WpfMessageBox = System.Windows.MessageBox;

namespace StickyNotesPro.Services;

public static class DocumentExportService
{
    public const string SaveFileDialogFilter =
        "Markdown 文档 (*.md)|*.md|" +
        "纯文本文件 (*.txt)|*.txt|" +
        "Word 文档 (*.docx)|*.docx|" +
        "JSON 文件 (*.json)|*.json|" +
        "富文本文件 (*.rtf)|*.rtf|" +
        "HTML 网页 (*.html)|*.html";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly Regex ImageRegex = new(@"!\[([^\]]*)\]\(([^)]+)\)", RegexOptions.Compiled);

    public static bool ShowSaveAsDialog(NoteItem note, Window? owner = null)
    {
        var defaultName = SanitizeFileName(note.DisplayTitle);
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "便签另存为",
            FileName = defaultName,
            DefaultExt = ".md",
            Filter = SaveFileDialogFilter,
            FilterIndex = 1,
            AddExtension = true,
            OverwritePrompt = true
        };

        bool? result = owner != null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        if (result != true || string.IsNullOrWhiteSpace(dialog.FileName))
            return false;

        try
        {
            ExportNoteToFile(note, dialog.FileName);
            var openFolder = WpfMessageBox.Show(
                $"已成功另存为：\n{dialog.FileName}\n\n是否打开所在文件夹？",
                "另存为成功",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);
            if (openFolder == MessageBoxResult.Yes)
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{dialog.FileName}\"")
                    {
                        UseShellExecute = true
                    });
                }
                catch { }
            }
            return true;
        }
        catch (Exception ex)
        {
            WpfMessageBox.Show(
                $"导出失败：\n{ex.Message}",
                "另存为失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }
    }

    public static void ExportNoteToFile(NoteItem note, string targetPath)
    {
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var ext = Path.GetExtension(targetPath).ToLowerInvariant();
        switch (ext)
        {
            case ".txt":
                File.WriteAllText(targetPath, FormatAsPlainText(note), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                break;

            case ".docx":
                WriteDocx(note, targetPath);
                break;

            case ".json":
                WriteJson(note, targetPath);
                break;

            case ".rtf":
                WriteRtf(note, targetPath);
                break;

            case ".html":
            case ".htm":
                File.WriteAllText(targetPath, FormatAsHtml(note), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                break;

            default: // .md and fallback
                File.WriteAllText(targetPath, NoteStorageService.FormatAsMarkdownDocument(note), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                break;
        }
    }

    private static string SanitizeFileName(string name)
    {
        var safe = Regex.Replace(name ?? "便签", @"[\\/:*?""<>|\r\n\t]+", "_").Trim('_', ' ', '.');
        if (string.IsNullOrWhiteSpace(safe)) safe = "便签";
        return safe.Length > 60 ? safe[..60] : safe;
    }

    private static string FormatAsPlainText(NoteItem note)
    {
        var sb = new StringBuilder();
        sb.AppendLine(note.DisplayTitle);
        var meta = new List<string>();
        if (!string.IsNullOrWhiteSpace(note.Group)) meta.Add($"分组：{note.Group}");
        if (note.Tags != null && note.Tags.Count > 0) meta.Add($"标签：{string.Join("、", note.Tags)}");
        meta.Add($"更新时间：{note.UpdatedAt:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine(string.Join(" | ", meta));
        sb.AppendLine(new string('-', 40));
        sb.AppendLine();

        var body = (note.Content ?? "").Replace("\r\n", "\n");
        body = ImageRegex.Replace(body, m =>
        {
            var alt = string.IsNullOrWhiteSpace(m.Groups[1].Value) ? "图片" : m.Groups[1].Value.Trim();
            return $"[{alt}: {m.Groups[2].Value.Trim()}]";
        });
        sb.Append(body.Replace("\n", Environment.NewLine));
        return sb.ToString();
    }

    private static void WriteJson(NoteItem note, string targetPath)
    {
        var payload = new
        {
            id = note.Id,
            title = note.DisplayTitle,
            group = note.Group ?? "",
            tags = note.Tags ?? new List<string>(),
            color = note.ColorKey,
            isPinned = note.IsPinned,
            createdAt = note.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss"),
            updatedAt = note.UpdatedAt.ToString("yyyy-MM-dd HH:mm:ss"),
            content = (note.Content ?? "").Replace("\r\n", "\n")
        };
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        File.WriteAllText(targetPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static void WriteRtf(NoteItem note, string targetPath)
    {
        var doc = new FlowDocument
        {
            FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI"),
            FontSize = 14
        };

        var titlePara = new Paragraph(new Bold(new Run(note.DisplayTitle)))
        {
            FontSize = 19,
            Margin = new Thickness(0, 0, 0, 8)
        };
        doc.Blocks.Add(titlePara);

        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(note.Group)) metaParts.Add($"分组：{note.Group}");
        if (note.Tags != null && note.Tags.Count > 0) metaParts.Add($"标签：{string.Join(" / ", note.Tags.Select(t => "#" + t))}");
        metaParts.Add($"更新：{note.UpdatedAt:yyyy-MM-dd HH:mm}");
        doc.Blocks.Add(new Paragraph(new Run(string.Join(" · ", metaParts)))
        {
            FontSize = 11,
            Foreground = System.Windows.Media.Brushes.Gray,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var lines = (note.Content ?? "").Replace("\r\n", "\n").Split('\n');
        foreach (var line in lines)
        {
            doc.Blocks.Add(new Paragraph(new Run(line)) { Margin = new Thickness(0, 0, 0, 4) });
        }

        var range = new TextRange(doc.ContentStart, doc.ContentEnd);
        using var fs = File.Create(targetPath);
        range.Save(fs, System.Windows.DataFormats.Rtf);
    }

    private static string FormatAsHtml(NoteItem note)
    {
        var title = WebUtility.HtmlEncode(note.DisplayTitle);
        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(note.Group))
            metaParts.Add($"分组：{WebUtility.HtmlEncode(note.Group)}");
        if (note.Tags != null && note.Tags.Count > 0)
            metaParts.Add($"标签：{string.Join(" ", note.Tags.Select(t => $"<span>#{WebUtility.HtmlEncode(t)}</span>"))}");
        metaParts.Add($"更新：{note.UpdatedAt:yyyy-MM-dd HH:mm:ss}");

        var bodySb = new StringBuilder();
        foreach (var rawLine in (note.Content ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var encoded = WebUtility.HtmlEncode(rawLine);
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                bodySb.AppendLine("<br/>");
                continue;
            }
            if (Regex.IsMatch(rawLine, @"^###\s+"))
                bodySb.AppendLine($"<h3>{encoded[4..]}</h3>");
            else if (Regex.IsMatch(rawLine, @"^##\s+"))
                bodySb.AppendLine($"<h2>{encoded[3..]}</h2>");
            else if (Regex.IsMatch(rawLine, @"^#\s+"))
                bodySb.AppendLine($"<h1>{encoded[2..]}</h1>");
            else
            {
                encoded = Regex.Replace(encoded, @"==([^=]+)==", "<mark>$1</mark>");
                encoded = Regex.Replace(encoded, @"\*\*([^*]+)\*\*", "<strong>$1</strong>");
                encoded = Regex.Replace(encoded, @"`([^`]+)`", "<code>$1</code>");
                bodySb.AppendLine($"<p>{encoded}</p>");
            }
        }

        return $@"<!DOCTYPE html>
<html lang=""zh-CN"">
<head>
<meta charset=""utf-8""/>
<meta name=""viewport"" content=""width=device-width,initial-scale=1""/>
<title>{title}</title>
<style>
  body {{ font-family: 'Microsoft YaHei UI', 'Segoe UI', sans-serif; max-width: 780px; margin: 40px auto; padding: 0 24px; color: #1e293b; line-height: 1.75; background: #f8fafc; }}
  .card {{ background: #fff; border: 1px solid #e2e8f0; border-radius: 12px; padding: 28px 32px; box-shadow: 0 4px 18px rgba(15,23,42,.05); }}
  h1.doc-title {{ margin: 0 0 8px; font-size: 24px; }}
  .meta {{ font-size: 12.5px; color: #64748b; margin-bottom: 20px; padding-bottom: 12px; border-bottom: 1px solid #e2e8f0; }}
  .meta span {{ background: #eef2ff; color: #4f46e5; padding: 1px 7px; border-radius: 10px; margin-right: 4px; }}
  mark {{ background: #fef08a; padding: 0 3px; border-radius: 3px; }}
  code {{ background: #f1f5f9; padding: 1px 5px; border-radius: 4px; font-family: Consolas, monospace; font-size: 0.92em; }}
  p {{ margin: 6px 0; }}
</style>
</head>
<body>
  <div class=""card"">
    <h1 class=""doc-title"">{title}</h1>
    <div class=""meta"">{string.Join(" &nbsp;|&nbsp; ", metaParts)}</div>
    {bodySb}
  </div>
</body>
</html>";
    }

    private static void WriteDocx(NoteItem note, string targetPath)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var body = new XElement(w + "body");

        // Document title
        body.Add(CreateDocxParagraph(w, note.DisplayTitle, fontSizeHalfPt: 36, bold: true, colorHex: "1E293B", spaceAfter: 100));

        // Metadata line
        var meta = new List<string>();
        if (!string.IsNullOrWhiteSpace(note.Group)) meta.Add($"分组：{note.Group}");
        if (note.Tags != null && note.Tags.Count > 0) meta.Add($"标签：{string.Join(" / ", note.Tags.Select(t => "#" + t))}");
        meta.Add($"更新时间：{note.UpdatedAt:yyyy-MM-dd HH:mm:ss}");
        body.Add(CreateDocxParagraph(w, string.Join("  |  ", meta), fontSizeHalfPt: 18, bold: false, colorHex: "64748B", spaceAfter: 200));

        // Content lines with lightweight Markdown styling
        var lines = (note.Content ?? "").Replace("\r\n", "\n").Split('\n');
        foreach (var rawLine in lines)
        {
            var line = rawLine;
            if (line.StartsWith("### "))
            {
                body.Add(CreateDocxParagraph(w, line[4..], fontSizeHalfPt: 24, bold: true, colorHex: "1E293B", spaceAfter: 80));
            }
            else if (line.StartsWith("## "))
            {
                body.Add(CreateDocxParagraph(w, line[3..], fontSizeHalfPt: 28, bold: true, colorHex: "1E293B", spaceAfter: 100));
            }
            else if (line.StartsWith("# "))
            {
                body.Add(CreateDocxParagraph(w, line[2..], fontSizeHalfPt: 32, bold: true, colorHex: "1E293B", spaceAfter: 120));
            }
            else
            {
                line = Regex.Replace(line, @"^(\s*)[-*]\s+\[x\]\s*", "$1☑ ", RegexOptions.IgnoreCase);
                line = Regex.Replace(line, @"^(\s*)[-*]\s+\[\s\]\s*", "$1☐ ");
                body.Add(CreateDocxRichParagraph(w, line));
            }
        }

        // Standard A4 page section properties
        body.Add(new XElement(w + "sectPr",
            new XElement(w + "pgSz", new XAttribute(w + "w", "11906"), new XAttribute(w + "h", "16838")),
            new XElement(w + "pgMar",
                new XAttribute(w + "top", "1440"),
                new XAttribute(w + "right", "1440"),
                new XAttribute(w + "bottom", "1440"),
                new XAttribute(w + "left", "1440"),
                new XAttribute(w + "header", "720"),
                new XAttribute(w + "footer", "720"),
                new XAttribute(w + "gutter", "0"))));

        var documentXml = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(w + "document", new XAttribute(XNamespace.Xmlns + "w", w), body));

        const string contentTypesXml = @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types"">
  <Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/>
  <Default Extension=""xml"" ContentType=""application/xml""/>
  <Override PartName=""/word/document.xml"" ContentType=""application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml""/>
  <Override PartName=""/word/styles.xml"" ContentType=""application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml""/>
</Types>";

        const string rootRelsXml = @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"" Target=""word/document.xml""/>
</Relationships>";

        const string docRelsXml = @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"" Target=""styles.xml""/>
</Relationships>";

        const string stylesXml = @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<w:styles xmlns:w=""http://schemas.openxmlformats.org/wordprocessingml/2006/main"">
  <w:docDefaults>
    <w:rPrDefault>
      <w:rPr>
        <w:rFonts w:ascii=""Microsoft YaHei UI"" w:hAnsi=""Microsoft YaHei UI"" w:eastAsia=""Microsoft YaHei UI""/>
        <w:sz w:val=""21""/>
        <w:szCs w:val=""21""/>
      </w:rPr>
    </w:rPrDefault>
  </w:docDefaults>
</w:styles>";

        using var fs = File.Create(targetPath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false);
        WriteZipText(zip, "[Content_Types].xml", contentTypesXml);
        WriteZipText(zip, "_rels/.rels", rootRelsXml);
        WriteZipText(zip, "word/_rels/document.xml.rels", docRelsXml);
        WriteZipText(zip, "word/styles.xml", stylesXml);

        var docEntry = zip.CreateEntry("word/document.xml", CompressionLevel.Optimal);
        using var entryStream = docEntry.Open();
        using var xw = System.Xml.XmlWriter.Create(entryStream, new System.Xml.XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = false
        });
        documentXml.Save(xw);
    }

    private static XElement CreateDocxParagraph(XNamespace w, string text, int fontSizeHalfPt, bool bold, string colorHex, int spaceAfter)
    {
        var rPr = new XElement(w + "rPr",
            new XElement(w + "rFonts",
                new XAttribute(w + "ascii", "Microsoft YaHei UI"),
                new XAttribute(w + "hAnsi", "Microsoft YaHei UI"),
                new XAttribute(w + "eastAsia", "Microsoft YaHei UI")),
            new XElement(w + "sz", new XAttribute(w + "val", fontSizeHalfPt)),
            new XElement(w + "szCs", new XAttribute(w + "val", fontSizeHalfPt)),
            new XElement(w + "color", new XAttribute(w + "val", colorHex)));
        if (bold) rPr.Add(new XElement(w + "b"));

        return new XElement(w + "p",
            new XElement(w + "pPr",
                new XElement(w + "spacing", new XAttribute(w + "after", spaceAfter))),
            new XElement(w + "r", rPr,
                new XElement(w + "t",
                    new XAttribute(XNamespace.Xml + "space", "preserve"),
                    text ?? "")));
    }

    private static XElement CreateDocxRichParagraph(XNamespace w, string line)
    {
        var p = new XElement(w + "p",
            new XElement(w + "pPr",
                new XElement(w + "spacing", new XAttribute(w + "after", 80), new XAttribute(w + "line", 300), new XAttribute(w + "lineRule", "auto"))));

        if (string.IsNullOrEmpty(line))
            return p;

        // Parse inline **bold** and ==highlight== markers into Word runs
        var pattern = @"(\*\*[^*]+\*\*|==[^=]+==)";
        int last = 0;
        foreach (Match m in Regex.Matches(line, pattern))
        {
            if (m.Index > last)
                p.Add(CreateDocxRun(w, line[last..m.Index], bold: false, highlight: false));

            var token = m.Value;
            if (token.StartsWith("**") && token.EndsWith("**") && token.Length > 4)
                p.Add(CreateDocxRun(w, token[2..^2], bold: true, highlight: false));
            else if (token.StartsWith("==") && token.EndsWith("==") && token.Length > 4)
                p.Add(CreateDocxRun(w, token[2..^2], bold: false, highlight: true));
            else
                p.Add(CreateDocxRun(w, token, bold: false, highlight: false));

            last = m.Index + m.Length;
        }
        if (last < line.Length)
            p.Add(CreateDocxRun(w, line[last..], bold: false, highlight: false));

        return p;
    }

    private static XElement CreateDocxRun(XNamespace w, string text, bool bold, bool highlight)
    {
        var rPr = new XElement(w + "rPr",
            new XElement(w + "rFonts",
                new XAttribute(w + "ascii", "Microsoft YaHei UI"),
                new XAttribute(w + "hAnsi", "Microsoft YaHei UI"),
                new XAttribute(w + "eastAsia", "Microsoft YaHei UI")),
            new XElement(w + "sz", new XAttribute(w + "val", 21)),
            new XElement(w + "szCs", new XAttribute(w + "val", 21)));
        if (bold) rPr.Add(new XElement(w + "b"));
        if (highlight) rPr.Add(new XElement(w + "highlight", new XAttribute(w + "val", "yellow")));

        return new XElement(w + "r", rPr,
            new XElement(w + "t",
                new XAttribute(XNamespace.Xml + "space", "preserve"),
                text));
    }

    private static void WriteZipText(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        sw.Write(content);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using StickyNotesPro.Models;

namespace StickyNotesPro.Services;

public class NoteStorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public string DataDirectory { get; }
    public string MarkdownDirectory { get; }
    public string ImagesDirectory { get; }
    public string JsonPath { get; }
    public string SettingsPath { get; }

    public NoteStorageService()
    {
        var baseDir = AppContext.BaseDirectory;
        DataDirectory = Path.Combine(baseDir, "data");
        MarkdownDirectory = Path.Combine(DataDirectory, "markdown");
        ImagesDirectory = Path.Combine(DataDirectory, "images");
        JsonPath = Path.Combine(DataDirectory, "notes.json");
        SettingsPath = Path.Combine(DataDirectory, "settings.json");

        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(MarkdownDirectory);
        Directory.CreateDirectory(ImagesDirectory);
    }

    public static bool IsSupportedImageExtension(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp";
    }

    public string SaveClipboardImage(BitmapSource source)
    {
        Directory.CreateDirectory(ImagesDirectory);
        var fileName = $"img_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.png";
        var fullPath = Path.Combine(ImagesDirectory, fileName);

        // Fix WPF Clipboard.GetImage() bug where CF_DIB screenshots have all Alpha bytes = 0
        BitmapSource toSave = FixZeroAlphaIfNeeded(source);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(toSave));
        using (var fs = File.Create(fullPath))
        {
            encoder.Save(fs);
        }
        return $"images/{fileName}";
    }

    public string SaveDrawingImage(System.Drawing.Image image)
    {
        Directory.CreateDirectory(ImagesDirectory);
        var fileName = $"img_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.png";
        var fullPath = Path.Combine(ImagesDirectory, fileName);
        image.Save(fullPath, System.Drawing.Imaging.ImageFormat.Png);
        return $"images/{fileName}";
    }

    public string SaveRawStream(Stream stream, string extension)
    {
        Directory.CreateDirectory(ImagesDirectory);
        var ext = extension.StartsWith('.') ? extension.ToLowerInvariant() : "." + extension.ToLowerInvariant();
        var fileName = $"img_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}{ext}";
        var fullPath = Path.Combine(ImagesDirectory, fileName);
        using var fs = File.Create(fullPath);
        stream.CopyTo(fs);
        return $"images/{fileName}";
    }

    public string SaveRawPngStream(Stream pngStream) => SaveRawStream(pngStream, ".png");

    private static BitmapSource FixZeroAlphaIfNeeded(BitmapSource source)
    {
        var formatted = new FormatConvertedBitmap(source, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        int w = formatted.PixelWidth;
        int h = formatted.PixelHeight;
        int stride = w * 4;
        var pixels = new byte[h * stride];
        formatted.CopyPixels(pixels, stride, 0);

        bool anyNonZeroAlpha = false;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0)
            {
                anyNonZeroAlpha = true;
                break;
            }
        }

        if (!anyNonZeroAlpha)
        {
            for (int i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }
            var fixedBmp = BitmapSource.Create(w, h, source.DpiX, source.DpiY,
                System.Windows.Media.PixelFormats.Bgra32, null, pixels, stride);
            fixedBmp.Freeze();
            return fixedBmp;
        }

        return source;
    }

    public string? SaveImageFile(string sourceFilePath)
    {
        if (!File.Exists(sourceFilePath) || !IsSupportedImageExtension(sourceFilePath))
            return null;

        Directory.CreateDirectory(ImagesDirectory);
        var ext = Path.GetExtension(sourceFilePath).ToLowerInvariant();
        var fileName = $"img_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}{ext}";
        var fullPath = Path.Combine(ImagesDirectory, fileName);
        File.Copy(sourceFilePath, fullPath, overwrite: true);
        return $"images/{fileName}";
    }

    public string ResolveImagePath(string relativeOrFullPath)
    {
        var cleaned = (relativeOrFullPath ?? "").Trim().Trim('<', '>');
        if (Path.IsPathRooted(cleaned)) return cleaned;
        cleaned = cleaned.Replace('/', Path.DirectorySeparatorChar).TrimStart('.', Path.DirectorySeparatorChar);
        return Path.Combine(DataDirectory, cleaned);
    }

    public AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath, Encoding.UTF8);
                return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
        }
        catch { }
        return new AppSettings();
    }

    public void SaveSettings(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions), Encoding.UTF8);
        }
        catch { }
    }

    public List<NoteItem> LoadNotes()
    {
        if (!File.Exists(JsonPath))
        {
            var initial = CreateWelcomeNotes();
            SaveAll(initial);
            return initial;
        }

        try
        {
            var json = File.ReadAllText(JsonPath, Encoding.UTF8);
            var notes = JsonSerializer.Deserialize<List<NoteItem>>(json, JsonOptions);
            if (notes != null && notes.Count > 0)
            {
                return notes;
            }
        }
        catch
        {
            // Backup corrupted file if needed
            try
            {
                var bak = JsonPath + $".bak.{DateTime.Now:yyyyMMddHHmmss}";
                File.Copy(JsonPath, bak, true);
            }
            catch { }
        }

        return new List<NoteItem>();
    }

    public void SaveAll(IEnumerable<NoteItem> notes)
    {
        var list = notes.ToList();
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(MarkdownDirectory);

        var tempPath = JsonPath + ".tmp";
        var json = JsonSerializer.Serialize(list, JsonOptions);
        File.WriteAllText(tempPath, json, Encoding.UTF8);
        File.Move(tempPath, JsonPath, overwrite: true);

        SyncMarkdownFiles(list);
    }

    public void SaveSingleMarkdown(NoteItem note)
    {
        Directory.CreateDirectory(MarkdownDirectory);
        DeleteMarkdownForId(note.Id);

        var fileName = BuildMarkdownFileName(note);
        var fullPath = Path.Combine(MarkdownDirectory, fileName);
        File.WriteAllText(fullPath, FormatAsMarkdownDocument(note), Encoding.UTF8);
    }

    public void DeleteMarkdownForId(string id)
    {
        if (!Directory.Exists(MarkdownDirectory)) return;
        foreach (var file in Directory.GetFiles(MarkdownDirectory, $"{id}_*.md"))
        {
            try { File.Delete(file); } catch { }
        }
    }

    public int ExportAllMarkdown(string targetDirectory)
    {
        Directory.CreateDirectory(targetDirectory);
        var notes = LoadNotes();
        int count = 0;
        foreach (var note in notes)
        {
            var path = Path.Combine(targetDirectory, BuildMarkdownFileName(note));
            File.WriteAllText(path, FormatAsMarkdownDocument(note), Encoding.UTF8);
            count++;
        }
        return count;
    }

    public static string FormatAsMarkdownDocument(NoteItem note)
    {
        var sb = new StringBuilder();
        sb.AppendLine("---");
        sb.AppendLine($"id: {note.Id}");
        sb.AppendLine($"title: \"{EscapeYaml(note.DisplayTitle)}\"");
        sb.AppendLine($"color: {note.ColorKey}");
        sb.AppendLine($"group: \"{EscapeYaml(note.Group ?? "")}\"");
        sb.AppendLine($"pinned: {note.IsPinned.ToString().ToLowerInvariant()}");
        sb.AppendLine($"tags: [{string.Join(", ", note.Tags.Select(t => $"\"{EscapeYaml(t)}\""))}]");
        sb.AppendLine($"created: {note.CreatedAt:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"updated: {note.UpdatedAt:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine("---");
        sb.AppendLine();
        sb.Append(note.Content ?? "");
        return sb.ToString();
    }

    private void SyncMarkdownFiles(List<NoteItem> notes)
    {
        var activeIds = new HashSet<string>(notes.Select(n => n.Id), StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(MarkdownDirectory))
        {
            foreach (var file in Directory.GetFiles(MarkdownDirectory, "*.md"))
            {
                var name = Path.GetFileName(file);
                var idx = name.IndexOf('_');
                if (idx > 0)
                {
                    var id = name[..idx];
                    if (!activeIds.Contains(id))
                    {
                        try { File.Delete(file); } catch { }
                    }
                }
            }
        }

        foreach (var note in notes)
        {
            SaveSingleMarkdown(note);
        }
    }

    private static string BuildMarkdownFileName(NoteItem note)
    {
        var raw = note.DisplayTitle;
        var safe = Regex.Replace(raw, @"[\\/:*?""<>|\r\n\t]+", "_").Trim('_', ' ');
        if (string.IsNullOrWhiteSpace(safe)) safe = "note";
        if (safe.Length > 36) safe = safe[..36];
        return $"{note.Id}_{safe}.md";
    }

    private static string EscapeYaml(string value) =>
        (value ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static List<NoteItem> CreateWelcomeNotes()
    {
        return new List<NoteItem>
        {
            new NoteItem
            {
                Title = "欢迎使用 StickyNotes Pro",
                ColorKey = "yellow",
                Tags = new List<string> { "指南", "快捷键" },
                IsPinned = true,
                IsTopmost = false,
                IsOpen = true,
                IsPreviewMode = true,
                Left = 140,
                Top = 120,
                Width = 350,
                Height = 400,
                Content =
@"# 更好用的桌面便签 ✨

告别微软便签的繁琐，所有常用功能一步到位：

- [x] 窗口置顶 & 透明度调节
- [x] Markdown 渲染 & 可点击待办清单
- [ ] 试试点击我前面的方框打勾！
- [ ] 按 `Ctrl + E` 切换编辑 / 预览模式

## 全局快捷键
- `Ctrl + Alt + N`：快速新建便签
- `Ctrl + Alt + S`：一键显示 / 隐藏所有便签
- `Ctrl + Alt + M`：打开便签管理总览

> 所有便签自动同步保存为本地 **JSON + Markdown** 文件，随时备份迁移。"
            },
            new NoteItem
            {
                Title = "今日待办",
                ColorKey = "green",
                Tags = new List<string> { "工作", "待办" },
                IsPinned = false,
                IsTopmost = false,
                IsOpen = true,
                IsPreviewMode = true,
                Left = 515,
                Top = 120,
                Width = 320,
                Height = 320,
                Content =
@"## 今日重点
- [ ] 整理本周工作进度
- [ ] 回复重要邮件
- [x] 换掉不好用的自带便签

---
**小技巧**：双击便签顶部标题栏可以一键折叠成细条，不遮挡屏幕！"
            }
        };
    }
}

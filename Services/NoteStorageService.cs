using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media.Imaging;
using StickyNotesPro.Models;

namespace StickyNotesPro.Services;

public enum LoadNotesStatus
{
    CreatedWelcome,
    Loaded,
    Empty,
    RecoveredFromBackup,
    RecoveredFromMarkdown,
    Corrupted
}

public enum ImportConflictStrategy
{
    KeepBoth,
    Overwrite,
    Skip
}

public record LoadNotesResult(
    List<NoteItem> Notes,
    LoadNotesStatus Status,
    bool IsWriteBlocked,
    string Message,
    string? BackupPath = null);

public record BackupManifest(
    int FormatVersion,
    string AppVersion,
    DateTime ExportedAt,
    int NoteCount,
    int ImageCount,
    bool HasSettings);

public record BackupPreview(
    string ZipPath,
    BackupManifest Manifest,
    int ConflictCount,
    List<string> Warnings);

public record ImportBackupResult(
    int AddedCount,
    int UpdatedCount,
    int SkippedCount,
    int DuplicatedCount,
    int ImportedImagesCount,
    bool SettingsImported,
    string PreImportBackupPath);

public class NoteStorageService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private static readonly JsonSerializerOptions CaseInsensitiveJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private readonly object _saveLock = new();
    private readonly Dictionary<string, (string FileName, string Fingerprint)> _markdownCache = new(StringComparer.OrdinalIgnoreCase);
    private System.Threading.Timer? _debounceTimer;
    private Func<List<NoteItem>>? _pendingSnapshotProvider;
    private bool _hasPendingSave;
    private bool _disposed;

    public string DataDirectory { get; private set; }
    public string MarkdownDirectory => Path.Combine(DataDirectory, "markdown");
    public string ImagesDirectory => Path.Combine(DataDirectory, "images");
    public string BackupsDirectory => Path.Combine(DataDirectory, "backups");
    public string JsonPath => Path.Combine(DataDirectory, "notes.json");
    public string PreviousJsonPath => Path.Combine(DataDirectory, "notes.json.prev");
    public string SettingsPath => Path.Combine(DataDirectory, "settings.json");

    public bool IsWriteBlocked { get; private set; }
    public string? LastMigrationMessage { get; private set; }
    public string? LastMigrationError { get; private set; }
    public int LastMarkdownWritesCount { get; private set; }
    public int LastMarkdownDeletesCount { get; private set; }

    public NoteStorageService()
        : this(GetDefaultDataDirectory(), GetLegacyDataDirectory(), enableLegacyMigration: true)
    {
    }

    public NoteStorageService(string dataDirectory, string? legacyDataDirectory = null, bool enableLegacyMigration = false)
    {
        DataDirectory = Path.GetFullPath(dataDirectory);

        if (enableLegacyMigration && !string.IsNullOrWhiteSpace(legacyDataDirectory))
        {
            TryMigrateFromLegacy(Path.GetFullPath(legacyDataDirectory));
        }

        EnsureDirectories();
    }

    public static string GetDefaultDataDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
            localAppData = Path.Combine(AppContext.BaseDirectory, "local_data");
        return Path.Combine(localAppData, "StickyNotesPro", "data");
    }

    public static string GetLegacyDataDirectory()
    {
        return Path.Combine(AppContext.BaseDirectory, "data");
    }

    private void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(MarkdownDirectory);
        Directory.CreateDirectory(ImagesDirectory);
    }

    private static bool DirectoryHasNoteData(string dir)
    {
        if (!Directory.Exists(dir)) return false;
        if (File.Exists(Path.Combine(dir, "notes.json"))) return true;

        var mdDir = Path.Combine(dir, "markdown");
        if (Directory.Exists(mdDir) && Directory.EnumerateFiles(mdDir, "*.md").Any()) return true;

        var imgDir = Path.Combine(dir, "images");
        if (Directory.Exists(imgDir) && Directory.EnumerateFiles(imgDir).Any()) return true;

        return false;
    }

    private void TryMigrateFromLegacy(string legacyDir)
    {
        if (string.Equals(legacyDir.TrimEnd(Path.DirectorySeparatorChar),
                DataDirectory.TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        bool newHasData = DirectoryHasNoteData(DataDirectory);
        bool legacyHasData = DirectoryHasNoteData(legacyDir);

        if (newHasData)
        {
            LastMigrationMessage = "新数据目录已有数据，保持以新目录为准。";
            return;
        }

        if (!legacyHasData)
        {
            return;
        }

        try
        {
            CopyDirectoryRecursive(legacyDir, DataDirectory, overwrite: false);

            // Leave a marker inside legacy directory without deleting or modifying legacy files.
            var notePath = Path.Combine(legacyDir, "MIGRATED_TO_LOCALAPPDATA.txt");
            if (!File.Exists(notePath))
            {
                File.WriteAllText(
                    notePath,
                    $"StickyNotes Pro 数据已于 {DateTime.Now:yyyy-MM-dd HH:mm:ss} 复制迁移至：\n{DataDirectory}\n旧目录数据已完整保留作为备份。\n",
                    Encoding.UTF8);
            }

            LastMigrationMessage = $"已从旧目录复制迁移数据至 {DataDirectory}，旧目录已保留作为备份。";
        }
        catch (Exception ex)
        {
            LastMigrationError = ex.Message;
            LastMigrationMessage = $"从旧目录迁移失败（{ex.Message}），已保留旧目录数据，不执行删除。";
        }
    }

    private static void CopyDirectoryRecursive(string sourceDir, string targetDir, bool overwrite)
    {
        Directory.CreateDirectory(targetDir);

        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var name = Path.GetFileName(file);
            var dest = Path.Combine(targetDir, name);
            if (!File.Exists(dest) || overwrite)
            {
                File.Copy(file, dest, overwrite);
            }
        }

        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            var name = Path.GetFileName(subDir);
            CopyDirectoryRecursive(subDir, Path.Combine(targetDir, name), overwrite);
        }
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
                return JsonSerializer.Deserialize<AppSettings>(json, CaseInsensitiveJsonOptions) ?? new AppSettings();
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
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            AtomicWriteAllText(SettingsPath, json);
        }
        catch { }
    }

    public List<NoteItem> LoadNotes() => LoadNotesWithDiagnostics().Notes;

    public LoadNotesResult LoadNotesWithDiagnostics()
    {
        EnsureDirectories();
        IsWriteBlocked = false;

        if (!File.Exists(JsonPath))
        {
            // Even without notes.json, check if markdown files exist to recover from.
            var mdRecovered = TryRecoverFromMarkdown();
            if (mdRecovered.Count > 0)
            {
                PrimeMarkdownCache(mdRecovered);
                SaveAll(mdRecovered, forceFullMarkdownSync: false);
                return new LoadNotesResult(
                    mdRecovered,
                    LoadNotesStatus.RecoveredFromMarkdown,
                    false,
                    $"未找到 notes.json，已从 markdown 目录恢复 {mdRecovered.Count} 条便签。");
            }

            var initial = CreateWelcomeNotes();
            SaveAll(initial, forceFullMarkdownSync: true);
            return new LoadNotesResult(
                initial,
                LoadNotesStatus.CreatedWelcome,
                false,
                "首次启动，已创建欢迎便签。");
        }

        string? backupPath = null;
        try
        {
            var json = File.ReadAllText(JsonPath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
                throw new JsonException("notes.json 为空文件");

            var notes = JsonSerializer.Deserialize<List<NoteItem>>(json, CaseInsensitiveJsonOptions);
            if (notes == null)
                throw new JsonException("notes.json 反序列化结果为空（不是合法 JSON 数组）");

            PrimeMarkdownCache(notes);

            if (notes.Count == 0)
            {
                return new LoadNotesResult(notes, LoadNotesStatus.Empty, false, "便签库为空（合法空列表）。");
            }

            return new LoadNotesResult(notes, LoadNotesStatus.Loaded, false, $"已加载 {notes.Count} 条便签。");
        }
        catch (Exception ex)
        {
            // Backup corrupted notes.json first before any recovery attempt.
            try
            {
                var bak = JsonPath + $".bak.{DateTime.Now:yyyyMMddHHmmss}";
                File.Copy(JsonPath, bak, overwrite: true);
                backupPath = bak;
            }
            catch { }

            // 1) Try rolling previous backup and timestamped backups.
            var backupRecovered = TryRecoverFromJsonBackups();
            if (backupRecovered is { } recovered)
            {
                PrimeMarkdownCache(recovered.Notes);
                SaveAll(recovered.Notes, forceFullMarkdownSync: false);
                return new LoadNotesResult(
                    recovered.Notes,
                    LoadNotesStatus.RecoveredFromBackup,
                    false,
                    $"notes.json 损坏（{ex.Message}），已备份至 {backupPath}，并从 {Path.GetFileName(recovered.SourcePath)} 恢复 {recovered.Notes.Count} 条便签。",
                    backupPath);
            }

            // 2) Try markdown directory recovery.
            var mdRecovered = TryRecoverFromMarkdown();
            if (mdRecovered.Count > 0)
            {
                PrimeMarkdownCache(mdRecovered);
                SaveAll(mdRecovered, forceFullMarkdownSync: false);
                return new LoadNotesResult(
                    mdRecovered,
                    LoadNotesStatus.RecoveredFromMarkdown,
                    false,
                    $"notes.json 损坏（{ex.Message}），已备份至 {backupPath}，并从 Markdown 恢复 {mdRecovered.Count} 条便签。",
                    backupPath);
            }

            // 3) Cannot recover: block writes so caller never overwrites corrupted data with empty list.
            IsWriteBlocked = true;
            return new LoadNotesResult(
                new List<NoteItem>(),
                LoadNotesStatus.Corrupted,
                true,
                $"notes.json 已损坏（{ex.Message}），且无法从备份或 Markdown 恢复。已备份至 {backupPath ?? "（备份失败）"}，并开启只读保护，停止自动覆盖保存。",
                backupPath);
        }
    }

    private (List<NoteItem> Notes, string SourcePath)? TryRecoverFromJsonBackups()
    {
        var candidates = new List<string>();
        if (File.Exists(PreviousJsonPath))
            candidates.Add(PreviousJsonPath);

        if (Directory.Exists(DataDirectory))
        {
            candidates.AddRange(
                Directory.GetFiles(DataDirectory, "notes.json.bak*")
                    .OrderByDescending(File.GetLastWriteTimeUtc));
        }

        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var json = File.ReadAllText(candidate, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json)) continue;
                var parsed = JsonSerializer.Deserialize<List<NoteItem>>(json, CaseInsensitiveJsonOptions);
                if (parsed != null && parsed.Count > 0)
                {
                    return (parsed, candidate);
                }
            }
            catch { }
        }

        return null;
    }

    private List<NoteItem> TryRecoverFromMarkdown()
    {
        var recovered = new List<NoteItem>();
        if (!Directory.Exists(MarkdownDirectory)) return recovered;

        foreach (var file in Directory.GetFiles(MarkdownDirectory, "*.md").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var text = File.ReadAllText(file, Encoding.UTF8);
                var note = ParseMarkdownDocument(text, Path.GetFileNameWithoutExtension(file));
                if (note != null) recovered.Add(note);
            }
            catch { }
        }

        return recovered;
    }

    public static NoteItem? ParseMarkdownDocument(string text, string fallbackName)
    {
        var normalized = (text ?? "").Replace("\r\n", "\n");
        var note = new NoteItem();

        string body = normalized;
        if (normalized.StartsWith("---\n"))
        {
            int endIdx = normalized.IndexOf("\n---\n", 4, StringComparison.Ordinal);
            if (endIdx < 0 && normalized.EndsWith("\n---"))
                endIdx = normalized.Length - 4;

            if (endIdx >= 4)
            {
                var frontMatter = normalized[4..endIdx];
                body = endIdx + 5 <= normalized.Length ? normalized[(endIdx + 5)..].TrimStart('\n') : "";

                foreach (var line in frontMatter.Split('\n'))
                {
                    int colon = line.IndexOf(':');
                    if (colon <= 0) continue;
                    var key = line[..colon].Trim().ToLowerInvariant();
                    var val = line[(colon + 1)..].Trim();

                    switch (key)
                    {
                        case "id":
                            if (!string.IsNullOrWhiteSpace(val)) note.Id = UnquoteYaml(val);
                            break;
                        case "title":
                            note.Title = UnquoteYaml(val);
                            break;
                        case "iscustomtitle":
                            if (bool.TryParse(val, out var custom)) note.IsCustomTitle = custom;
                            break;
                        case "color":
                            if (!string.IsNullOrWhiteSpace(val)) note.ColorKey = UnquoteYaml(val);
                            break;
                        case "group":
                            note.Group = UnquoteYaml(val);
                            break;
                        case "pinned":
                            if (bool.TryParse(val, out var pinned)) note.IsPinned = pinned;
                            break;
                        case "tags":
                            note.Tags = ParseYamlStringArray(val);
                            break;
                        case "created":
                            if (DateTime.TryParse(val, out var created)) note.CreatedAt = created;
                            break;
                        case "updated":
                            if (DateTime.TryParse(val, out var updated)) note.UpdatedAt = updated;
                            break;
                    }
                }
            }
        }
        else
        {
            int underscore = fallbackName.IndexOf('_');
            if (underscore > 0)
            {
                note.Id = fallbackName[..underscore];
                note.Title = fallbackName[(underscore + 1)..];
            }
            else if (!string.IsNullOrWhiteSpace(fallbackName))
            {
                note.Title = fallbackName;
            }
        }

        note.Content = body;
        if (string.IsNullOrWhiteSpace(note.Id))
            note.Id = Guid.NewGuid().ToString("N")[..10];
        return note;
    }

    private static string UnquoteYaml(string raw)
    {
        var s = raw.Trim();
        if (s.Length >= 2 && s[0] == '"' && s[^1] == '"')
        {
            s = s[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\");
        }
        return s;
    }

    private static List<string> ParseYamlStringArray(string raw)
    {
        var trimmed = raw.Trim();
        if (!trimmed.StartsWith('[') || !trimmed.EndsWith(']')) return new List<string>();
        var inner = trimmed[1..^1].Trim();
        if (string.IsNullOrWhiteSpace(inner)) return new List<string>();

        var result = new List<string>();
        foreach (Match m in Regex.Matches(inner, "\"((?:\\\\.|[^\"])*)\"|([^,]+)"))
        {
            var token = m.Groups[1].Success
                ? m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\")
                : m.Groups[2].Value.Trim();
            if (!string.IsNullOrWhiteSpace(token))
                result.Add(token);
        }
        return result;
    }

    public void ScheduleSave(Func<List<NoteItem>> snapshotProvider, int delayMs = 350)
    {
        lock (_saveLock)
        {
            if (_disposed) return;
            _pendingSnapshotProvider = snapshotProvider;
            _hasPendingSave = true;

            if (_debounceTimer == null)
            {
                _debounceTimer = new System.Threading.Timer(_ => FlushPendingSave(), null, delayMs, Timeout.Infinite);
            }
            else
            {
                _debounceTimer.Change(delayMs, Timeout.Infinite);
            }
        }
    }

    public void FlushPendingSave()
    {
        Func<List<NoteItem>>? provider;
        lock (_saveLock)
        {
            if (!_hasPendingSave || _pendingSnapshotProvider == null) return;
            provider = _pendingSnapshotProvider;
            _pendingSnapshotProvider = null;
            _hasPendingSave = false;
            _debounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        }

        if (IsWriteBlocked) return;

        var snapshot = provider();
        SaveAll(snapshot);
    }

    public void SaveAll(IEnumerable<NoteItem> notes, bool forceFullMarkdownSync = false)
    {
        if (IsWriteBlocked)
        {
            throw new InvalidOperationException("notes.json 处于损坏只读保护状态，已阻止覆盖保存。请先备份并修复或导入有效备份包。");
        }

        var list = notes.ToList();
        lock (_saveLock)
        {
            // Clear any queued debounced save since we are persisting now.
            _hasPendingSave = false;
            _pendingSnapshotProvider = null;
            _debounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);

            EnsureDirectories();

            var json = JsonSerializer.Serialize(list, JsonOptions);
            // Keep a rolling previous valid backup before replacing notes.json.
            if (File.Exists(JsonPath))
            {
                try
                {
                    var existing = File.ReadAllText(JsonPath, Encoding.UTF8);
                    if (!string.IsNullOrWhiteSpace(existing))
                    {
                        using var _ = JsonDocument.Parse(existing);
                        AtomicWriteAllText(PreviousJsonPath, existing);
                    }
                }
                catch
                {
                    // Existing file is invalid; do not overwrite notes.json.prev with bad JSON.
                }
            }

            AtomicWriteAllText(JsonPath, json);
            SyncMarkdownFilesIncremental(list, forceFullMarkdownSync);
        }
    }

    private static void AtomicWriteAllText(string targetPath, string content)
    {
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var tempPath = targetPath + ".tmp";
        var bytes = Encoding.UTF8.GetBytes(content);
        using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tempPath, targetPath, overwrite: true);
    }

    public void SaveSingleMarkdown(NoteItem note)
    {
        Directory.CreateDirectory(MarkdownDirectory);
        var fileName = BuildMarkdownFileName(note);
        var doc = FormatAsMarkdownDocument(note);
        var fullPath = Path.Combine(MarkdownDirectory, fileName);

        if (_markdownCache.TryGetValue(note.Id, out var prev) &&
            !string.Equals(prev.FileName, fileName, StringComparison.OrdinalIgnoreCase))
        {
            var prevPath = Path.Combine(MarkdownDirectory, prev.FileName);
            try { if (File.Exists(prevPath)) File.Delete(prevPath); } catch { }
        }
        else
        {
            DeleteMarkdownForId(note.Id, exceptFileName: fileName);
        }

        AtomicWriteAllText(fullPath, doc);
        _markdownCache[note.Id] = (fileName, ComputeFingerprint(fileName, doc));
    }

    public void DeleteMarkdownForId(string id, string? exceptFileName = null)
    {
        if (!Directory.Exists(MarkdownDirectory)) return;
        foreach (var file in Directory.GetFiles(MarkdownDirectory, $"{id}_*.md"))
        {
            var name = Path.GetFileName(file);
            if (exceptFileName != null && string.Equals(name, exceptFileName, StringComparison.OrdinalIgnoreCase))
                continue;
            try { File.Delete(file); } catch { }
        }

        if (exceptFileName == null)
        {
            _markdownCache.Remove(id);
        }
    }

    private void PrimeMarkdownCache(List<NoteItem> notes)
    {
        _markdownCache.Clear();
        if (!Directory.Exists(MarkdownDirectory)) return;

        var filesById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(MarkdownDirectory, "*.md"))
        {
            var name = Path.GetFileName(file);
            int idx = name.IndexOf('_');
            if (idx > 0)
            {
                filesById[name[..idx]] = name;
            }
        }

        foreach (var note in notes)
        {
            var expectedName = BuildMarkdownFileName(note);
            var expectedDoc = FormatAsMarkdownDocument(note);
            var fullPath = Path.Combine(MarkdownDirectory, expectedName);
            if (File.Exists(fullPath))
            {
                try
                {
                    var diskContent = File.ReadAllText(fullPath, Encoding.UTF8);
                    if (string.Equals(diskContent, expectedDoc, StringComparison.Ordinal))
                    {
                        _markdownCache[note.Id] = (expectedName, ComputeFingerprint(expectedName, expectedDoc));
                    }
                }
                catch { }
            }
        }
    }

    private void SyncMarkdownFilesIncremental(List<NoteItem> notes, bool forceFullSync)
    {
        int writes = 0;
        int deletes = 0;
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
                        try
                        {
                            File.Delete(file);
                            _markdownCache.Remove(id);
                            deletes++;
                        }
                        catch { }
                    }
                }
            }
        }

        foreach (var note in notes)
        {
            var fileName = BuildMarkdownFileName(note);
            var doc = FormatAsMarkdownDocument(note);
            var fingerprint = ComputeFingerprint(fileName, doc);
            var targetPath = Path.Combine(MarkdownDirectory, fileName);

            bool unchanged = !forceFullSync
                && _markdownCache.TryGetValue(note.Id, out var prev)
                && string.Equals(prev.FileName, fileName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(prev.Fingerprint, fingerprint, StringComparison.Ordinal)
                && File.Exists(targetPath);

            if (unchanged) continue;

            if (_markdownCache.TryGetValue(note.Id, out var oldEntry) &&
                !string.Equals(oldEntry.FileName, fileName, StringComparison.OrdinalIgnoreCase))
            {
                var oldPath = Path.Combine(MarkdownDirectory, oldEntry.FileName);
                try { if (File.Exists(oldPath)) { File.Delete(oldPath); deletes++; } } catch { }
            }
            else
            {
                DeleteMarkdownForId(note.Id, exceptFileName: fileName);
            }

            AtomicWriteAllText(targetPath, doc);
            _markdownCache[note.Id] = (fileName, fingerprint);
            writes++;
        }

        LastMarkdownWritesCount = writes;
        LastMarkdownDeletesCount = deletes;
    }

    private static string ComputeFingerprint(string fileName, string content)
    {
        var bytes = Encoding.UTF8.GetBytes(fileName + "\n" + content);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash);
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

    public BackupManifest ExportBackupZip(string zipPath, IEnumerable<NoteItem> notes, AppSettings? settings = null)
    {
        var list = notes.ToList();
        var dir = Path.GetDirectoryName(zipPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var tempZip = zipPath + ".tmp";
        if (File.Exists(tempZip)) File.Delete(tempZip);

        int imageCount = 0;
        using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
        {
            // notes.json
            WriteTextEntry(archive, "notes.json", JsonSerializer.Serialize(list, JsonOptions));

            // settings.json (optional)
            bool hasSettings = settings != null;
            if (settings != null)
            {
                WriteTextEntry(archive, "settings.json", JsonSerializer.Serialize(settings, JsonOptions));
            }

            // markdown/
            foreach (var note in list)
            {
                var mdName = BuildMarkdownFileName(note);
                WriteTextEntry(archive, $"markdown/{mdName}", FormatAsMarkdownDocument(note));
            }

            // images/
            if (Directory.Exists(ImagesDirectory))
            {
                foreach (var imgFile in Directory.GetFiles(ImagesDirectory))
                {
                    var fileName = Path.GetFileName(imgFile);
                    archive.CreateEntryFromFile(imgFile, $"images/{fileName}", CompressionLevel.Optimal);
                    imageCount++;
                }
            }

            // manifest.json
            var manifest = new BackupManifest(
                FormatVersion: 1,
                AppVersion: UpdateService.CurrentVersionTag.TrimStart('v'),
                ExportedAt: DateTime.Now,
                NoteCount: list.Count,
                ImageCount: imageCount,
                HasSettings: hasSettings);
            WriteTextEntry(archive, "manifest.json", JsonSerializer.Serialize(manifest, JsonOptions));

            archive.Dispose();
            File.Move(tempZip, zipPath, overwrite: true);
            return manifest;
        }
    }

    private static void WriteTextEntry(ZipArchive archive, string entryPath, string text)
    {
        var entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(text);
    }

    public BackupPreview InspectBackupZip(string zipPath, IEnumerable<NoteItem>? currentNotes = null)
    {
        if (!File.Exists(zipPath))
            throw new FileNotFoundException("找不到备份包文件。", zipPath);

        var warnings = new List<string>();
        using var archive = ZipFile.OpenRead(zipPath);

        var notesEntry = archive.GetEntry("notes.json")
            ?? throw new InvalidDataException("备份包缺少 notes.json，无法导入。");

        List<NoteItem> incoming;
        using (var reader = new StreamReader(notesEntry.Open(), Encoding.UTF8))
        {
            var json = reader.ReadToEnd();
            incoming = JsonSerializer.Deserialize<List<NoteItem>>(json, CaseInsensitiveJsonOptions)
                ?? throw new InvalidDataException("备份包中的 notes.json 格式无效。");
        }

        // Validate no Zip Slip entries.
        foreach (var entry in archive.Entries)
        {
            var norm = entry.FullName.Replace('\\', '/');
            if (norm.StartsWith('/') || norm.Contains("../") || norm.Contains("..\\"))
                throw new InvalidDataException($"备份包包含不安全路径：{entry.FullName}");
        }

        int imageEntries = archive.Entries.Count(e =>
            e.FullName.Replace('\\', '/').StartsWith("images/", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(e.Name));

        bool hasSettings = archive.GetEntry("settings.json") != null;

        BackupManifest manifest;
        var manifestEntry = archive.GetEntry("manifest.json");
        if (manifestEntry != null)
        {
            try
            {
                using var reader = new StreamReader(manifestEntry.Open(), Encoding.UTF8);
                manifest = JsonSerializer.Deserialize<BackupManifest>(reader.ReadToEnd(), CaseInsensitiveJsonOptions)
                    ?? new BackupManifest(1, "unknown", DateTime.Now, incoming.Count, imageEntries, hasSettings);
            }
            catch
            {
                warnings.Add("manifest.json 解析失败，已按实际内容统计。");
                manifest = new BackupManifest(1, "unknown", DateTime.Now, incoming.Count, imageEntries, hasSettings);
            }
        }
        else
        {
            warnings.Add("备份包缺少 manifest.json，已按实际内容统计。");
            manifest = new BackupManifest(1, "unknown", DateTime.Now, incoming.Count, imageEntries, hasSettings);
        }

        if (manifest.NoteCount != incoming.Count)
        {
            warnings.Add($"manifest 标注数量（{manifest.NoteCount}）与 notes.json 实际数量（{incoming.Count}）不一致。");
            manifest = manifest with { NoteCount = incoming.Count };
        }

        var existingIds = new HashSet<string>((currentNotes ?? Enumerable.Empty<NoteItem>()).Select(n => n.Id),
            StringComparer.OrdinalIgnoreCase);
        int conflictCount = incoming.Count(n => !string.IsNullOrWhiteSpace(n.Id) && existingIds.Contains(n.Id));

        return new BackupPreview(zipPath, manifest, conflictCount, warnings);
    }

    public ImportBackupResult ImportBackupZip(
        string zipPath,
        List<NoteItem> currentNotes,
        AppSettings currentSettings,
        ImportConflictStrategy strategy)
    {
        // Validate zip before touching any data.
        _ = InspectBackupZip(zipPath, currentNotes);

        // Auto backup current library before import.
        Directory.CreateDirectory(BackupsDirectory);
        var preBackupPath = Path.Combine(BackupsDirectory, $"before_import_{DateTime.Now:yyyyMMdd_HHmmss}.zip");
        ExportBackupZip(preBackupPath, currentNotes, currentSettings);

        using var archive = ZipFile.OpenRead(zipPath);
        var notesEntry = archive.GetEntry("notes.json")!;
        List<NoteItem> incoming;
        using (var reader = new StreamReader(notesEntry.Open(), Encoding.UTF8))
        {
            incoming = JsonSerializer.Deserialize<List<NoteItem>>(reader.ReadToEnd(), CaseInsensitiveJsonOptions)
                ?? throw new InvalidDataException("备份包中的 notes.json 格式无效。");
        }

        int added = 0, updated = 0, skipped = 0, duplicated = 0, importedImages = 0;
        var byId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < currentNotes.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(currentNotes[i].Id))
                byId[currentNotes[i].Id] = i;
        }

        foreach (var note in incoming)
        {
            if (string.IsNullOrWhiteSpace(note.Id))
                note.Id = Guid.NewGuid().ToString("N")[..10];

            if (!byId.TryGetValue(note.Id, out int existingIdx))
            {
                currentNotes.Add(note);
                byId[note.Id] = currentNotes.Count - 1;
                added++;
                continue;
            }

            switch (strategy)
            {
                case ImportConflictStrategy.Skip:
                    skipped++;
                    break;
                case ImportConflictStrategy.Overwrite:
                    currentNotes[existingIdx] = note;
                    updated++;
                    break;
                case ImportConflictStrategy.KeepBoth:
                    string newId;
                    do
                    {
                        newId = Guid.NewGuid().ToString("N")[..10];
                    } while (byId.ContainsKey(newId));
                    note.Id = newId;
                    currentNotes.Add(note);
                    byId[note.Id] = currentNotes.Count - 1;
                    duplicated++;
                    break;
            }
        }

        // Extract images safely (overwrite existing same-named image only if missing or Overwrite).
        Directory.CreateDirectory(ImagesDirectory);
        var imagesRoot = Path.GetFullPath(ImagesDirectory);
        foreach (var entry in archive.Entries)
        {
            var norm = entry.FullName.Replace('\\', '/');
            if (!norm.StartsWith("images/", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(entry.Name))
                continue;

            var fileName = Path.GetFileName(entry.Name);
            var target = Path.GetFullPath(Path.Combine(imagesRoot, fileName));
            if (!target.StartsWith(imagesRoot, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!File.Exists(target) || strategy == ImportConflictStrategy.Overwrite)
            {
                entry.ExtractToFile(target, overwrite: true);
                importedImages++;
            }
        }

        // Merge settings (custom groups) when present.
        bool settingsImported = false;
        var settingsEntry = archive.GetEntry("settings.json");
        if (settingsEntry != null)
        {
            try
            {
                using var reader = new StreamReader(settingsEntry.Open(), Encoding.UTF8);
                var incomingSettings = JsonSerializer.Deserialize<AppSettings>(reader.ReadToEnd(), CaseInsensitiveJsonOptions);
                if (incomingSettings != null)
                {
                    currentSettings.CustomGroups ??= new List<string>();
                    foreach (var g in incomingSettings.CustomGroups ?? new List<string>())
                    {
                        var clean = (g ?? "").Trim();
                        if (!string.IsNullOrWhiteSpace(clean) &&
                            !currentSettings.CustomGroups.Any(x => x.Equals(clean, StringComparison.OrdinalIgnoreCase)))
                        {
                            currentSettings.CustomGroups.Add(clean);
                        }
                    }
                    SaveSettings(currentSettings);
                    settingsImported = true;
                }
            }
            catch { }
        }

        IsWriteBlocked = false;
        SaveAll(currentNotes, forceFullMarkdownSync: false);
        return new ImportBackupResult(added, updated, skipped, duplicated, importedImages, settingsImported, preBackupPath);
    }

    public static string FormatAsMarkdownDocument(NoteItem note)
    {
        var sb = new StringBuilder();
        sb.AppendLine("---");
        sb.AppendLine($"id: {note.Id}");
        sb.AppendLine($"title: \"{EscapeYaml(note.DisplayTitle)}\"");
        sb.AppendLine($"isCustomTitle: {note.IsCustomTitle.ToString().ToLowerInvariant()}");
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

    public void Dispose()
    {
        lock (_saveLock)
        {
            if (_disposed) return;
            _disposed = true;
            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }
    }
}

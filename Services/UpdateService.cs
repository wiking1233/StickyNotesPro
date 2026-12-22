using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StickyNotesPro.Services;

public record ReleaseAssetInfo(
    string Name,
    string DownloadUrl,
    long Size,
    string? Digest);

public record ReleaseInfo(
    string TagName,
    Version ParsedVersion,
    string Notes,
    string HtmlUrl,
    string? ZipDownloadUrl,
    long ZipSize = 0,
    string? ExpectedSha256 = null);

public record UpdateDownloadProgress(
    long BytesReceived,
    long TotalBytes)
{
    public double? Percent => TotalBytes > 0 ? Math.Clamp((double)BytesReceived * 100.0 / TotalBytes, 0, 100) : null;
}

public record FallbackMirrorInfo(
    string Version,
    string LanzouUrl,
    string ExtractCode);

public static class UpdateService
{
    public const string RepoSlug = "wiking1233/StickyNotesPro";
    public const string LatestReleaseApiUrl = $"https://api.github.com/repos/{RepoSlug}/releases/latest";
    public const string RemoteUpdateManifestUrl = $"https://raw.githubusercontent.com/{RepoSlug}/main/docs/update.json";
    public const string ReleasesPageUrl = $"https://github.com/{RepoSlug}/releases";

    // Built-in fallback mirror (used only when docs/update.json is unreachable)
    public static readonly FallbackMirrorInfo BuiltInDesktopMirror = new(
        Version: "1.8.0",
        LanzouUrl: "https://wwaoy.lanzoup.com/i7baj4khsn4h",
        ExtractCode: "2uw7");

    private static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours(24);
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = true };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"StickyNotesPro-Desktop/{CurrentVersionTag.TrimStart('v')}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v != null ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(1, 0, 0);
        }
    }

    public static string CurrentVersionTag => $"v{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";

    public static bool ShouldAutoCheck(bool enabled, DateTime? lastCheckUtc, DateTime nowUtc)
    {
        if (!enabled) return false;
        if (lastCheckUtc == null) return true;
        return (nowUtc - lastCheckUtc.Value) >= AutoCheckInterval;
    }

    public static bool ShouldNotifyRelease(Version currentVersion, ReleaseInfo release, string? skippedVersion)
    {
        if (CompareVersions(release.ParsedVersion, currentVersion) <= 0)
            return false;
        if (!string.IsNullOrWhiteSpace(skippedVersion) &&
            CompareVersions(ParseVersion(skippedVersion), release.ParsedVersion) == 0)
            return false;
        return true;
    }

    public static int CompareVersions(Version a, Version b)
    {
        var na = new Version(Math.Max(0, a.Major), Math.Max(0, a.Minor), Math.Max(0, a.Build));
        var nb = new Version(Math.Max(0, b.Major), Math.Max(0, b.Minor), Math.Max(0, b.Build));
        return na.CompareTo(nb);
    }

    public static Version ParseVersion(string? tag)
    {
        var clean = (tag ?? "").Trim().TrimStart('v', 'V');
        var dash = clean.IndexOf('-');
        if (dash > 0) clean = clean[..dash];
        var parts = clean.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1 && int.TryParse(parts[0], out var maj))
            return new Version(maj, 0, 0);
        if (parts.Length == 2 && int.TryParse(parts[0], out var maj2) && int.TryParse(parts[1], out var min2))
            return new Version(maj2, min2, 0);
        if (parts.Length >= 3 &&
            int.TryParse(parts[0], out var maj3) &&
            int.TryParse(parts[1], out var min3) &&
            int.TryParse(parts[2], out var pat3))
            return new Version(maj3, min3, pat3);
        return new Version(0, 0, 0);
    }

    public static string? ParseExpectedSha256(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return null;
        var clean = digest.Trim();
        if (clean.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            clean = clean[7..].Trim();
        return clean.Length == 64 ? clean.ToLowerInvariant() : null;
    }

    public static ReleaseAssetInfo? MatchDesktopAsset(IEnumerable<ReleaseAssetInfo> assets)
    {
        var list = assets.ToList();
        return list.FirstOrDefault(a =>
                   string.Equals(a.Name, "StickyNotesPro-win-x64.zip", StringComparison.OrdinalIgnoreCase))
               ?? list.FirstOrDefault(a =>
                   a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
    }

    public static string SummarizeReleaseNotes(string? notes, int maxLength = 420)
    {
        if (string.IsNullOrWhiteSpace(notes)) return "包含最新功能优化与修复。";
        var clean = notes.Replace("\r\n", "\n").Trim();
        return clean.Length > maxLength ? clean[..maxLength].TrimEnd() + "…" : clean;
    }

    public static ReleaseInfo ParseLatestReleaseJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? "") : "";
        if (string.IsNullOrWhiteSpace(tag))
            throw new InvalidDataException("GitHub Release 响应缺少 tag_name。");

        var notes = root.TryGetProperty("body", out var bodyEl) ? (bodyEl.GetString() ?? "") : "";
        var htmlUrl = root.TryGetProperty("html_url", out var urlEl)
            ? (urlEl.GetString() ?? ReleasesPageUrl)
            : ReleasesPageUrl;

        var assets = new List<ReleaseAssetInfo>();
        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in assetsEl.EnumerateArray())
            {
                var name = item.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                var dl = item.TryGetProperty("browser_download_url", out var dlEl) ? (dlEl.GetString() ?? "") : "";
                var size = item.TryGetProperty("size", out var szEl) && szEl.TryGetInt64(out var sz) ? sz : 0L;
                var digest = item.TryGetProperty("digest", out var dgEl) ? dgEl.GetString() : null;
                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(dl))
                {
                    assets.Add(new ReleaseAssetInfo(name, dl, size, digest));
                }
            }
        }

        var matched = MatchDesktopAsset(assets);
        return new ReleaseInfo(
            TagName: tag,
            ParsedVersion: ParseVersion(tag),
            Notes: notes,
            HtmlUrl: htmlUrl,
            ZipDownloadUrl: matched?.DownloadUrl,
            ZipSize: matched?.Size ?? 0,
            ExpectedSha256: ParseExpectedSha256(matched?.Digest));
    }

    public static async Task<ReleaseInfo> CheckLatestReleaseAsync(CancellationToken cancellationToken = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
        using var resp = await Http.SendAsync(req, cancellationToken);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(cancellationToken);
        return ParseLatestReleaseJson(json);
    }

    public static async Task<FallbackMirrorInfo> FetchFallbackMirrorAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, RemoteUpdateManifestUrl);
            using var resp = await Http.SendAsync(req, cancellationToken);
            if (!resp.IsSuccessStatusCode) return BuiltInDesktopMirror;

            var json = await resp.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("desktop", out var desktopEl))
            {
                var ver = desktopEl.TryGetProperty("version", out var v) ? (v.GetString() ?? BuiltInDesktopMirror.Version) : BuiltInDesktopMirror.Version;
                var url = desktopEl.TryGetProperty("lanzouUrl", out var u) ? (u.GetString() ?? BuiltInDesktopMirror.LanzouUrl) : BuiltInDesktopMirror.LanzouUrl;
                var code = desktopEl.TryGetProperty("extractCode", out var c) ? (c.GetString() ?? BuiltInDesktopMirror.ExtractCode) : BuiltInDesktopMirror.ExtractCode;
                if (!string.IsNullOrWhiteSpace(url))
                    return new FallbackMirrorInfo(ver, url, code);
            }
        }
        catch { }

        return BuiltInDesktopMirror;
    }

    public static async Task<string> ComputeFileSha256Async(string filePath, CancellationToken cancellationToken = default)
    {
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var hash = await SHA256.HashDataAsync(fs, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static async Task<bool> VerifyFileSha256Async(
        string filePath,
        string? expectedSha256,
        CancellationToken cancellationToken = default)
    {
        var expected = ParseExpectedSha256(expectedSha256);
        if (expected == null) return false;
        var actual = await ComputeFileSha256Async(filePath, cancellationToken);
        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<string> DownloadAndPrepareUpdateScriptAsync(
        ReleaseInfo release,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(release.ZipDownloadUrl))
            throw new InvalidOperationException("该 Release 未包含可下载的桌面安装包（StickyNotesPro-win-x64.zip）。");

        var tempRoot = Path.Combine(Path.GetTempPath(), "StickyNotesPro_Update");
        if (Directory.Exists(tempRoot))
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
        Directory.CreateDirectory(tempRoot);

        var zipPath = Path.Combine(tempRoot, "update.zip");
        var extractDir = Path.Combine(tempRoot, "extracted");
        var backupDir = Path.Combine(tempRoot, "backup");

        try
        {
            using (var resp = await Http.GetAsync(release.ZipDownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? release.ZipSize;
                long received = 0;

                await using var netStream = await resp.Content.ReadAsStreamAsync(cancellationToken);
                await using var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None);
                var buffer = new byte[64 * 1024];
                int read;
                while ((read = await netStream.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await fs.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    received += read;
                    progress?.Report(new UpdateDownloadProgress(received, total));
                }
            }

            // Mandatory SHA-256 verification when GitHub API returns asset digest
            if (!string.IsNullOrWhiteSpace(release.ExpectedSha256))
            {
                var actualSha = await ComputeFileSha256Async(zipPath, cancellationToken);
                if (!string.Equals(actualSha, release.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(zipPath); } catch { }
                    throw new InvalidDataException($"安装包 SHA-256 校验失败，已自动删除（期望 {release.ExpectedSha256[..12]}…，实际 {actualSha[..12]}…）。");
                }
            }

            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);
            var extractedExe = Path.Combine(extractDir, "StickyNotesPro.exe");
            if (!File.Exists(extractedExe))
            {
                throw new InvalidDataException("下载的压缩包中缺少 StickyNotesPro.exe，已取消更新。");
            }

            var appDir = AppContext.BaseDirectory.TrimEnd('\\');
            var pid = Environment.ProcessId;
            var batPath = Path.Combine(tempRoot, "apply_update.bat");
            var script = BuildApplyUpdateScript(pid, appDir, extractDir, backupDir, zipPath);
            File.WriteAllText(batPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return batPath;
        }
        catch
        {
            if (File.Exists(zipPath))
            {
                try { File.Delete(zipPath); } catch { }
            }
            throw;
        }
    }

    public static string BuildApplyUpdateScript(
        int pid,
        string appDir,
        string extractDir,
        string backupDir,
        string zipPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("chcp 65001 >nul");
        sb.AppendLine(":waitloop");
        sb.AppendLine($"tasklist /FI \"PID eq {pid}\" 2>nul | find \"{pid}\" >nul");
        sb.AppendLine("if %errorlevel%==0 (");
        sb.AppendLine("  timeout /t 1 /nobreak >nul");
        sb.AppendLine("  goto waitloop");
        sb.AppendLine(")");
        // Backup old program files ONLY (never touch user data directory or appDir\data!)
        sb.AppendLine($"if exist \"{backupDir}\" rmdir /S /Q \"{backupDir}\" >nul 2>nul");
        sb.AppendLine($"mkdir \"{backupDir}\" >nul 2>nul");
        sb.AppendLine($"copy /Y \"{appDir}\\StickyNotesPro.exe\" \"{backupDir}\\\" >nul 2>nul");
        sb.AppendLine($"copy /Y \"{appDir}\\*.dll\" \"{backupDir}\\\" >nul 2>nul");
        sb.AppendLine($"copy /Y \"{appDir}\\*.deps.json\" \"{backupDir}\\\" >nul 2>nul");
        sb.AppendLine($"copy /Y \"{appDir}\\*.runtimeconfig.json\" \"{backupDir}\\\" >nul 2>nul");
        // Apply new program files
        sb.AppendLine($"copy /Y \"{extractDir}\\StickyNotesPro.exe\" \"{appDir}\\\" >nul");
        sb.AppendLine("if errorlevel 1 goto rollback");
        sb.AppendLine($"if exist \"{extractDir}\\*.dll\" copy /Y \"{extractDir}\\*.dll\" \"{appDir}\\\" >nul");
        sb.AppendLine("if errorlevel 1 goto rollback");
        sb.AppendLine($"if exist \"{extractDir}\\*.deps.json\" copy /Y \"{extractDir}\\*.deps.json\" \"{appDir}\\\" >nul");
        sb.AppendLine($"if exist \"{extractDir}\\*.runtimeconfig.json\" copy /Y \"{extractDir}\\*.runtimeconfig.json\" \"{appDir}\\\" >nul");
        sb.AppendLine($"start \"\" \"{appDir}\\StickyNotesPro.exe\"");
        sb.AppendLine($"rmdir /S /Q \"{extractDir}\" >nul 2>nul");
        sb.AppendLine($"del /F /Q \"{zipPath}\" >nul 2>nul");
        sb.AppendLine("goto cleanup");
        sb.AppendLine(":rollback");
        sb.AppendLine($"copy /Y \"{backupDir}\\StickyNotesPro.exe\" \"{appDir}\\\" >nul 2>nul");
        sb.AppendLine($"if exist \"{backupDir}\\*.dll\" copy /Y \"{backupDir}\\*.dll\" \"{appDir}\\\" >nul 2>nul");
        sb.AppendLine($"if exist \"{backupDir}\\*.deps.json\" copy /Y \"{backupDir}\\*.deps.json\" \"{appDir}\\\" >nul 2>nul");
        sb.AppendLine($"if exist \"{backupDir}\\*.runtimeconfig.json\" copy /Y \"{backupDir}\\*.runtimeconfig.json\" \"{appDir}\\\" >nul 2>nul");
        sb.AppendLine($"start \"\" \"{appDir}\\StickyNotesPro.exe\"");
        sb.AppendLine(":cleanup");
        sb.AppendLine("del /F /Q \"%~f0\" >nul 2>nul");
        return sb.ToString();
    }

    public static void LaunchUpdateScript(string batPath)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/C \"{batPath}\"",
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden
        });
    }
}

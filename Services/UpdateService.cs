using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace StickyNotesPro.Services;

public record ReleaseInfo(
    string TagName,
    Version ParsedVersion,
    string Notes,
    string HtmlUrl,
    string? ZipDownloadUrl);

public static class UpdateService
{
    private const string RepoSlug = "wiking1233/StickyNotesPro";
    private const string LatestReleasePageUrl = $"https://github.com/{RepoSlug}/releases/latest";
    private const string LatestReleaseApiUrl = $"https://api.github.com/repos/{RepoSlug}/releases/latest";

    private static readonly HttpClient Http = CreateClient(allowRedirect: true);
    private static readonly HttpClient NoRedirectHttp = CreateClient(allowRedirect: false);

    private static HttpClient CreateClient(bool allowRedirect)
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = allowRedirect
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) StickyNotesPro/1.2");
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

    public static async Task<ReleaseInfo> CheckLatestReleaseAsync()
    {
        // Primary: follow /releases/latest redirect (never hits GitHub API 60/hr rate limit!)
        string? tag = null;
        string htmlUrl = $"https://github.com/{RepoSlug}/releases";

        using (var resp = await NoRedirectHttp.GetAsync(LatestReleasePageUrl))
        {
            if ((int)resp.StatusCode is >= 300 and < 400 && resp.Headers.Location != null)
            {
                var location = resp.Headers.Location.IsAbsoluteUri
                    ? resp.Headers.Location.ToString()
                    : $"https://github.com{resp.Headers.Location}";
                htmlUrl = location;
                const string marker = "/releases/tag/";
                int idx = location.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    tag = location[(idx + marker.Length)..].Trim().TrimEnd('/');
                }
            }
        }

        // Optional: try fetching release notes from API (ignore 403 rate-limit gracefully)
        string notes = "";
        string? zipUrl = !string.IsNullOrWhiteSpace(tag)
            ? $"https://github.com/{RepoSlug}/releases/download/{tag}/StickyNotesPro-win-x64.zip"
            : null;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var apiResp = await Http.SendAsync(req);
            if (apiResp.IsSuccessStatusCode)
            {
                var json = await apiResp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (string.IsNullOrWhiteSpace(tag))
                    tag = root.GetProperty("tag_name").GetString();
                if (root.TryGetProperty("body", out var bodyEl))
                    notes = bodyEl.GetString() ?? "";
                if (root.TryGetProperty("html_url", out var urlEl))
                    htmlUrl = urlEl.GetString() ?? htmlUrl;

                if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var asset in assetsEl.EnumerateArray())
                    {
                        var name = asset.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : "";
                        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        {
                            zipUrl = asset.TryGetProperty("browser_download_url", out var dl) ? dl.GetString() : zipUrl;
                            break;
                        }
                    }
                }
            }
        }
        catch { }

        if (string.IsNullOrWhiteSpace(tag))
            throw new InvalidOperationException("无法从 GitHub 获取最新版本号，请检查网络连接。");

        var parsed = ParseVersion(tag);
        return new ReleaseInfo(tag, parsed, notes, htmlUrl, zipUrl);
    }

    public static async Task<string> DownloadAndPrepareUpdateScriptAsync(ReleaseInfo release)
    {
        if (string.IsNullOrWhiteSpace(release.ZipDownloadUrl))
            throw new InvalidOperationException("该 Release 未包含可下载的 .zip 安装包。");

        var tempRoot = Path.Combine(Path.GetTempPath(), "StickyNotesPro_Update");
        if (Directory.Exists(tempRoot))
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
        Directory.CreateDirectory(tempRoot);

        var zipPath = Path.Combine(tempRoot, "update.zip");
        var extractDir = Path.Combine(tempRoot, "extracted");

        using (var resp = await Http.GetAsync(release.ZipDownloadUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            await using var fs = File.Create(zipPath);
            await resp.Content.CopyToAsync(fs);
        }

        ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

        var extractedExe = Path.Combine(extractDir, "StickyNotesPro.exe");
        if (!File.Exists(extractedExe))
            throw new InvalidOperationException("下载的压缩包中缺少 StickyNotesPro.exe，已取消更新。");

        var appDir = AppContext.BaseDirectory.TrimEnd('\\');
        var pid = Environment.ProcessId;
        var batPath = Path.Combine(tempRoot, "apply_update.bat");

        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("chcp 65001 >nul");
        sb.AppendLine(":waitloop");
        sb.AppendLine($"tasklist /FI \"PID eq {pid}\" 2>nul | find \"{pid}\" >nul");
        sb.AppendLine("if %errorlevel%==0 (");
        sb.AppendLine("  timeout /t 1 /nobreak >nul");
        sb.AppendLine("  goto waitloop");
        sb.AppendLine(")");
        sb.AppendLine($"copy /Y \"{extractDir}\\StickyNotesPro.exe\" \"{appDir}\\\" >nul");
        sb.AppendLine($"copy /Y \"{extractDir}\\*.dll\" \"{appDir}\\\" >nul 2>nul");
        sb.AppendLine($"copy /Y \"{extractDir}\\*.json\" \"{appDir}\\\" >nul 2>nul");
        sb.AppendLine($"start \"\" \"{appDir}\\StickyNotesPro.exe\"");
        sb.AppendLine($"rmdir /S /Q \"{extractDir}\" >nul 2>nul");
        sb.AppendLine($"del /F /Q \"{zipPath}\" >nul 2>nul");
        sb.AppendLine("del /F /Q \"%~f0\" >nul 2>nul");

        File.WriteAllText(batPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return batPath;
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

    private static Version ParseVersion(string tag)
    {
        var clean = (tag ?? "").Trim().TrimStart('v', 'V');
        var dash = clean.IndexOf('-');
        if (dash > 0) clean = clean[..dash];
        return Version.TryParse(clean, out var v)
            ? new Version(v.Major, v.Minor, Math.Max(0, v.Build))
            : new Version(0, 0, 0);
    }
}

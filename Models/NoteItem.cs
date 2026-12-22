using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WpfColor = System.Windows.Media.Color;
using WpfColorConverter = System.Windows.Media.ColorConverter;
using WpfBrush = System.Windows.Media.SolidColorBrush;

namespace StickyNotesPro.Models;

public class AppSettings
{
    public bool IsDarkMode { get; set; } = false;
    public List<string> CustomGroups { get; set; } = new();
    public bool AutoCheckUpdates { get; set; } = true;
    public DateTime? LastUpdateCheckUtc { get; set; } = null;
    public string SkippedUpdateVersion { get; set; } = "";
}

public class NoteItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Title { get; set; } = "";
    public bool IsCustomTitle { get; set; } = false;
    public string Content { get; set; } = "";
    public string ColorKey { get; set; } = "yellow";
    public string Group { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public bool IsPinned { get; set; } = false;
    public bool IsTopmost { get; set; } = false;
    public bool IsOpen { get; set; } = true;
    public bool IsPreviewMode { get; set; } = false;
    public bool IsRolledUp { get; set; } = false;
    public double Opacity { get; set; } = 0.96;
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public double Width { get; set; } = 330;
    public double Height { get; set; } = 360;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    [JsonIgnore]
    public string DisplayTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Title)) return Title.Trim();
            return SummarizeTitleFromContent(Content);
        }
    }

    public static string SummarizeTitleFromContent(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return "新便签";

        foreach (var raw in content.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.StartsWith("```") || Regex.IsMatch(line, @"^[-*_]{3,}$")) continue;

            // Strip markdown syntax markers
            if (Regex.IsMatch(line, @"^!\[[^\]]*\]\([^\)]+\)$")) continue;
            line = Regex.Replace(line, @"!\[([^\]]*)\]\([^\)]+\)", "");
            line = Regex.Replace(line, @"^#{1,6}\s*", "");
            line = Regex.Replace(line, @"^[-*+]\s+\[[ xX]\]\s*", "");
            line = Regex.Replace(line, @"^[-*+]\s+", "");
            line = Regex.Replace(line, @"^\d+\.\s+", "");
            line = Regex.Replace(line, @"^>+\s*", "");
            line = Regex.Replace(line, @"==([^=]+)==", "$1");
            line = Regex.Replace(line, @"\*\*([^*]+)\*\*", "$1");
            line = Regex.Replace(line, @"~~([^~]+)~~", "$1");
            line = Regex.Replace(line, @"`([^`]+)`", "$1");
            line = Regex.Replace(line, @"\[([^\]]+)\]\([^\)]+\)", "$1");
            line = line.Trim(' ', '：', ':', '-', '—', '·', '【', '】');

            if (string.IsNullOrWhiteSpace(line)) continue;
            return line.Length > 20 ? line[..20] + "…" : line;
        }

        return "新便签";
    }

    [JsonIgnore]
    public (int Done, int Total) TodoProgress
    {
        get
        {
            if (string.IsNullOrEmpty(Content)) return (0, 0);
            int done = 0, total = 0;
            foreach (var rawLine in Content.Split('\n'))
            {
                var line = rawLine.TrimStart();
                if (Regex.IsMatch(line, @"^[-*]\s+\[[xX]\]\s?"))
                {
                    done++;
                    total++;
                }
                else if (Regex.IsMatch(line, @"^[-*]\s+\[\s\]\s?"))
                {
                    total++;
                }
            }
            return (done, total);
        }
    }

    [JsonIgnore]
    public bool HasUnfinishedTodos
    {
        get
        {
            var (done, total) = TodoProgress;
            return total > 0 && done < total;
        }
    }
}

public record NoteTheme(
    string Key,
    string Name,
    string BackgroundHex,
    string HeaderHex,
    string BorderHex,
    string AccentHex,
    string ForegroundHex,
    string MutedForegroundHex,
    string SurfaceHex,
    string HighlightBgHex,
    string HighlightFgHex,
    bool IsDark = false)
{
    public WpfBrush BackgroundBrush => CreateBrush(BackgroundHex);
    public WpfBrush HeaderBrush => CreateBrush(HeaderHex);
    public WpfBrush BorderBrush => CreateBrush(BorderHex);
    public WpfBrush AccentBrush => CreateBrush(AccentHex);
    public WpfBrush ForegroundBrush => CreateBrush(ForegroundHex);
    public WpfBrush MutedForegroundBrush => CreateBrush(MutedForegroundHex);
    public WpfBrush SurfaceBrush => CreateBrush(SurfaceHex);
    public WpfBrush HighlightBgBrush => CreateBrush(HighlightBgHex);
    public WpfBrush HighlightFgBrush => CreateBrush(HighlightFgHex);

    private static WpfBrush CreateBrush(string hex)
    {
        var color = (WpfColor)WpfColorConverter.ConvertFromString(hex);
        var brush = new WpfBrush(color);
        brush.Freeze();
        return brush;
    }
}

public static class NoteThemes
{
    public static readonly List<NoteTheme> LightThemes = new()
    {
        new("yellow", "暖阳黄", "#FFFDF2D6", "#FFF8E6B8", "#FFE6CF94", "#FFD99B26", "#FF2E291F", "#FF7A6F58", "#FFF7EBD0", "#CCFFE066", "#FF2B2308"),
        new("green",  "薄荷绿", "#FFEAF7EE", "#FFD6EEDF", "#FFB6D9C4", "#FF2E9E63", "#FF1E2D24", "#FF5B7565", "#FFDCF0E3", "#CCFFE066", "#FF1D291F"),
        new("blue",   "晴空蓝", "#FFEBF4FD", "#FFD7E9FB", "#FFB4D2F0", "#FF2B7CD3", "#FF1D2936", "#FF5A6E82", "#FFDCEBFA", "#CCFFE066", "#FF1A2530"),
        new("pink",   "樱花粉", "#FFFCEFF4", "#FFF7DCE7", "#FFE6BBD0", "#FFD45588", "#FF332029", "#FF7D5D6C", "#FFF6E1EA", "#CCFFE066", "#FF2E1A22"),
        new("purple", "薰衣紫", "#FFF3EEFC", "#FFE5DAF8", "#FFCAB7EB", "#FF7B52C7", "#FF261F33", "#FF6B5F80", "#FFE9E0F7", "#CCFFE066", "#FF241B30"),
        new("white",  "极简白", "#FFFAFAFC", "#FFF0F1F5", "#FFD8DCE6", "#FF4A63E7", "#FF1F2329", "#FF6B7280", "#FFF1F2F6", "#CCFFE066", "#FF1F2329"),
        new("dark",   "深空夜", "#FF1F232A", "#FF282D37", "#FF3B4252", "#FF61AFEF", "#FFE6E9EF", "#FF9AA4B2", "#FF2B313C", "#88D9A62E", "#FFFFF6D6", IsDark: true)
    };

    // Eye-friendly dark variants preserving each note's color identity
    public static readonly List<NoteTheme> DarkThemes = new()
    {
        new("yellow", "暖阳黄", "#FF27241B", "#FF332E21", "#FF4A422D", "#FFE0A83A", "#FFEDE7D5", "#FFA89F86", "#FF312D21", "#88C9961E", "#FFFFF7D6", IsDark: true),
        new("green",  "薄荷绿", "#FF1B2720", "#FF223329", "#FF324C3D", "#FF47B87A", "#FFE0EFE6", "#FF8FA999", "#FF233229", "#88C9961E", "#FFFFF7D6", IsDark: true),
        new("blue",   "晴空蓝", "#FF1A222C", "#FF222D3B", "#FF324359", "#FF5AA0F2", "#FFE2ECF7", "#FF8FA2B8", "#FF232E3C", "#88C9961E", "#FFFFF7D6", IsDark: true),
        new("pink",   "樱花粉", "#FF2A1E24", "#FF382730", "#FF523846", "#FFE578A6", "#FFF2E4EA", "#FFB093A0", "#FF35252D", "#88C9961E", "#FFFFF7D6", IsDark: true),
        new("purple", "薰衣紫", "#FF221E2C", "#FF2D273B", "#FF443B59", "#FF9D7AE8", "#FFE9E4F5", "#FF9F96B5", "#FF2C2639", "#88C9961E", "#FFFFF7D6", IsDark: true),
        new("white",  "极简白", "#FF202329", "#FF2A2E36", "#FF3E4451", "#FF6C85F5", "#FFE5E8EE", "#FF959DA8", "#FF2B2F38", "#88C9961E", "#FFFFF7D6", IsDark: true),
        new("dark",   "深空夜", "#FF181B20", "#FF21252C", "#FF343A46", "#FF61AFEF", "#FFE6E9EF", "#FF909AA8", "#FF232830", "#88C9961E", "#FFFFF7D6", IsDark: true)
    };

    public static List<NoteTheme> All => LightThemes;

    public static NoteTheme Get(string? key, bool globalDarkMode = false)
    {
        var list = globalDarkMode ? DarkThemes : LightThemes;
        return list.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase)) ?? list[0];
    }
}

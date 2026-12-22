using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using StickyNotesPro.Models;
using StickyNotesPro.Services;

int passed = 0;
int failed = 0;

void RunTest(string name, Action test)
{
    try
    {
        test();
        passed++;
        Console.WriteLine($"[PASS] {name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"[FAIL] {name}: {ex.Message}");
    }
}

void AssertTrue(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

void AssertEqual<T>(T expected, T actual, string message)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"{message} (expected: {expected}, actual: {actual})");
}

string MakeTempDir(string label)
{
    var dir = Path.Combine(Path.GetTempPath(), $"StickyNotesProTests_{label}_{Guid.NewGuid():N}");
    Directory.CreateDirectory(dir);
    return dir;
}

void CleanupDir(string dir)
{
    try
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }
    catch { }
}

RunTest("标题总结：去Markdown符号与截断", () =>
{
    AssertEqual("新便签", NoteItem.SummarizeTitleFromContent(""), "空内容");
    AssertEqual("新便签", NoteItem.SummarizeTitleFromContent("![pic](images/a.png)"), "纯图片");
    AssertEqual("重点事项", NoteItem.SummarizeTitleFromContent("# **重点事项**"), "去标题和粗体");
    AssertEqual("买牛奶", NoteItem.SummarizeTitleFromContent("- [ ] ==买牛奶=="), "去待办和高亮");
    var longTitle = NoteItem.SummarizeTitleFromContent("这是一个非常非常非常非常非常非常非常非常长的标题文本");
    AssertTrue(longTitle.EndsWith("…") && longTitle.Length == 21, $"截断长度错误: {longTitle}");
});

RunTest("待办进度统计", () =>
{
    var note = new NoteItem
    {
        Content = "- [x] 已完成1\n- [X] 已完成2\n- [ ] 未完成1\n普通文本"
    };
    AssertEqual((2, 3), note.TodoProgress, "TodoProgress");
    AssertTrue(note.HasUnfinishedTodos, "HasUnfinishedTodos should be true");

    note.Content = "- [x] 全部完成";
    AssertEqual((1, 1), note.TodoProgress, "全部完成 TodoProgress");
    AssertTrue(!note.HasUnfinishedTodos, "HasUnfinishedTodos should be false");
});

RunTest("保存/加载与合法空列表区分", () =>
{
    var dir = MakeTempDir("empty");
    try
    {
        using var storage = new NoteStorageService(dir);
        File.WriteAllText(storage.JsonPath, "[]", Encoding.UTF8);

        var result = storage.LoadNotesWithDiagnostics();
        AssertEqual(LoadNotesStatus.Empty, result.Status, "合法空列表应识别为 Empty");
        AssertTrue(!result.IsWriteBlocked, "合法空列表不应阻塞写入");
        AssertEqual(0, result.Notes.Count, "空列表数量应为 0");
    }
    finally { CleanupDir(dir); }
});

RunTest("增量Markdown：只写变化项、只删移除项", () =>
{
    var dir = MakeTempDir("incremental");
    try
    {
        using var storage = new NoteStorageService(dir);
        var n1 = new NoteItem { Id = "id001", Title = "便签一", Content = "内容一" };
        var n2 = new NoteItem { Id = "id002", Title = "便签二", Content = "内容二" };
        var notes = new List<NoteItem> { n1, n2 };

        storage.SaveAll(notes);
        AssertEqual(2, storage.LastMarkdownWritesCount, "首次应写 2 个 md");
        AssertEqual(0, storage.LastMarkdownDeletesCount, "首次应删 0 个 md");

        storage.SaveAll(notes);
        AssertEqual(0, storage.LastMarkdownWritesCount, "无变化应写 0 个 md");

        n2.Content = "内容二（已修改）";
        storage.SaveAll(notes);
        AssertEqual(1, storage.LastMarkdownWritesCount, "只改 1 条应只写 1 个 md");
        AssertEqual(0, storage.LastMarkdownDeletesCount, "未删除应删 0 个 md");

        notes.Remove(n1);
        storage.SaveAll(notes);
        AssertEqual(0, storage.LastMarkdownWritesCount, "只删除应写 0 个 md");
        AssertEqual(1, storage.LastMarkdownDeletesCount, "只删除应删 1 个 md");
        AssertEqual(1, Directory.GetFiles(storage.MarkdownDirectory, "*.md").Length, "应只剩 1 个 md");
    }
    finally { CleanupDir(dir); }
});

RunTest("损坏JSON：备份并从notes.json.prev恢复", () =>
{
    var dir = MakeTempDir("recover_bak");
    try
    {
        using var storage = new NoteStorageService(dir);
        var notes = new List<NoteItem>
        {
            new NoteItem { Id = "bak01", Title = "重要便签", Content = "不能丢失" }
        };
        storage.SaveAll(notes);
        notes[0].Content = "更新内容";
        storage.SaveAll(notes); // 生成 notes.json.prev

        File.WriteAllText(storage.JsonPath, "{broken json", Encoding.UTF8);

        var loaded = storage.LoadNotesWithDiagnostics();
        AssertEqual(LoadNotesStatus.RecoveredFromBackup, loaded.Status, "应从备份恢复");
        AssertTrue(!loaded.IsWriteBlocked, "恢复成功后应解除只读保护");
        AssertTrue(!string.IsNullOrEmpty(loaded.BackupPath) && File.Exists(loaded.BackupPath), "应先备份损坏文件");
        AssertEqual(1, loaded.Notes.Count, "恢复数量应为 1");
        AssertEqual("bak01", loaded.Notes[0].Id, "恢复 ID 应一致");
    }
    finally { CleanupDir(dir); }
});

RunTest("损坏JSON：从Markdown目录恢复", () =>
{
    var dir = MakeTempDir("recover_md");
    try
    {
        using var storage = new NoteStorageService(dir);
        var note = new NoteItem
        {
            Id = "md001",
            Title = "Markdown恢复",
            IsCustomTitle = true,
            ColorKey = "green",
            Group = "工作",
            Tags = new List<string> { "测试", "恢复" },
            IsPinned = true,
            Content = "- [ ] 检查恢复逻辑"
        };
        storage.SaveAll(new List<NoteItem> { note });

        if (File.Exists(storage.PreviousJsonPath)) File.Delete(storage.PreviousJsonPath);
        File.WriteAllText(storage.JsonPath, "not-json", Encoding.UTF8);

        var loaded = storage.LoadNotesWithDiagnostics();
        AssertEqual(LoadNotesStatus.RecoveredFromMarkdown, loaded.Status, "应从 Markdown 恢复");
        AssertEqual(1, loaded.Notes.Count, "恢复数量应为 1");
        AssertEqual("md001", loaded.Notes[0].Id, "ID 应一致");
        AssertEqual("green", loaded.Notes[0].ColorKey, "颜色应一致");
        AssertEqual("工作", loaded.Notes[0].Group, "分组应一致");
        AssertTrue(loaded.Notes[0].IsPinned, "置顶状态应一致");
    }
    finally { CleanupDir(dir); }
});

RunTest("损坏JSON：无法恢复时开启只读保护拒绝覆盖", () =>
{
    var dir = MakeTempDir("corrupted");
    try
    {
        using var storage = new NoteStorageService(dir);
        File.WriteAllText(storage.JsonPath, "###CORRUPTED###", Encoding.UTF8);

        var loaded = storage.LoadNotesWithDiagnostics();
        AssertEqual(LoadNotesStatus.Corrupted, loaded.Status, "应标记为 Corrupted");
        AssertTrue(loaded.IsWriteBlocked, "应开启只读保护");
        AssertTrue(!string.IsNullOrEmpty(loaded.BackupPath) && File.Exists(loaded.BackupPath), "损坏文件应被备份");

        bool threw = false;
        try
        {
            storage.SaveAll(new List<NoteItem>());
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }
        AssertTrue(threw, "只读保护时 SaveAll 必须抛异常拒绝覆盖");
        AssertEqual("###CORRUPTED###", File.ReadAllText(storage.JsonPath, Encoding.UTF8), "原始损坏文件不得被覆盖");
    }
    finally { CleanupDir(dir); }
});

RunTest("数据目录迁移：新空旧有复制保留旧备份，新有以新为准", () =>
{
    var legacy = MakeTempDir("legacy");
    var target = MakeTempDir("target");
    try
    {
        using (var legacyStore = new NoteStorageService(legacy))
        {
            legacyStore.SaveAll(new List<NoteItem> { new NoteItem { Id = "leg01", Title = "旧数据" } });
        }

        // target is empty -> migrate
        using (var migratedStore = new NoteStorageService(target, legacy, enableLegacyMigration: true))
        {
            var notes = migratedStore.LoadNotes();
            AssertEqual(1, notes.Count, "迁移后应有 1 条数据");
            AssertEqual("leg01", notes[0].Id, "迁移数据 ID 应一致");
            AssertTrue(File.Exists(Path.Combine(legacy, "notes.json")), "旧目录数据不得被删除");
        }

        // target already has its own data -> keep target
        var target2 = MakeTempDir("target2");
        try
        {
            using (var t2 = new NoteStorageService(target2))
            {
                t2.SaveAll(new List<NoteItem> { new NoteItem { Id = "new01", Title = "新数据" } });
            }
            using (var reopened = new NoteStorageService(target2, legacy, enableLegacyMigration: true))
            {
                var notes = reopened.LoadNotes();
                AssertEqual(1, notes.Count, "新目录有数据时应保持新目录");
                AssertEqual("new01", notes[0].Id, "应以新目录数据为准");
            }
        }
        finally { CleanupDir(target2); }
    }
    finally
    {
        CleanupDir(legacy);
        CleanupDir(target);
    }
});

RunTest("ZIP整包往返：导出、校验、冲突策略与自动备份", () =>
{
    var srcDir = MakeTempDir("zip_src");
    var dstDir = MakeTempDir("zip_dst");
    var zipPath = Path.Combine(srcDir, "backup.zip");
    try
    {
        using var src = new NoteStorageService(srcDir);
        File.WriteAllBytes(Path.Combine(src.ImagesDirectory, "test.png"), new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var srcNotes = new List<NoteItem>
        {
            new NoteItem { Id = "same1", Title = "源便签", Content = "![img](images/test.png)", Group = "导入组" },
            new NoteItem { Id = "only2", Title = "仅源有", Content = "你好" }
        };
        var srcSettings = new AppSettings { IsDarkMode = true, CustomGroups = new List<string> { "导入组" } };
        src.SaveAll(srcNotes);

        var manifest = src.ExportBackupZip(zipPath, srcNotes, srcSettings);
        AssertEqual(2, manifest.NoteCount, "导出 manifest 便签数");
        AssertEqual(1, manifest.ImageCount, "导出 manifest 图片数");
        AssertTrue(manifest.HasSettings, "导出应包含 settings");

        using var dst = new NoteStorageService(dstDir);
        var currentNotes = new List<NoteItem>
        {
            new NoteItem { Id = "same1", Title = "本地便签", Content = "保留我" }
        };
        var currentSettings = new AppSettings();
        dst.SaveAll(currentNotes);

        var preview = dst.InspectBackupZip(zipPath, currentNotes);
        AssertEqual(2, preview.Manifest.NoteCount, "预览数量");
        AssertEqual(1, preview.ConflictCount, "冲突数量应为 1");

        var res = dst.ImportBackupZip(zipPath, currentNotes, currentSettings, ImportConflictStrategy.KeepBoth);
        AssertEqual(1, res.AddedCount, "新增 1 条");
        AssertEqual(1, res.DuplicatedCount, "冲突重编号保留 1 条");
        AssertEqual(1, res.ImportedImagesCount, "导入 1 张图片");
        AssertTrue(File.Exists(res.PreImportBackupPath), "导入前自动备份应存在");
        AssertEqual(3, dst.LoadNotes().Count, "KeepBoth 后应有 3 条便签");
        AssertTrue(File.Exists(Path.Combine(dst.ImagesDirectory, "test.png")), "图片应已导入");
        AssertTrue(currentSettings.CustomGroups.Contains("导入组"), "分组应已合并");
    }
    finally
    {
        CleanupDir(srcDir);
        CleanupDir(dstDir);
    }
});

RunTest("ZIP安全校验：拒绝路径穿越", () =>
{
    var dir = MakeTempDir("zip_slip");
    var zipPath = Path.Combine(dir, "evil.zip");
    try
    {
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var notesEntry = archive.CreateEntry("notes.json");
            using (var w = new StreamWriter(notesEntry.Open())) w.Write("[]");
            var evil = archive.CreateEntry("../evil.txt");
            using (var w = new StreamWriter(evil.Open())) w.Write("boom");
        }

        using var storage = new NoteStorageService(dir);
        bool threw = false;
        try { storage.InspectBackupZip(zipPath); }
        catch (InvalidDataException) { threw = true; }
        AssertTrue(threw, "包含 ../ 路径的 zip 必须被拒绝");
    }
    finally { CleanupDir(dir); }
});

RunTest("更新：语义化版本比较与跳过/节流逻辑", () =>
{
    AssertTrue(UpdateService.CompareVersions(UpdateService.ParseVersion("v1.9.0"), UpdateService.ParseVersion("1.8.0")) > 0, "1.9.0 > 1.8.0");
    AssertTrue(UpdateService.CompareVersions(UpdateService.ParseVersion("v1.8.0"), UpdateService.ParseVersion("1.8.0")) == 0, "1.8.0 == 1.8.0");
    AssertTrue(UpdateService.CompareVersions(UpdateService.ParseVersion("v1.7.9"), UpdateService.ParseVersion("1.8.0")) < 0, "1.7.9 < 1.8.0");

    var now = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);
    AssertTrue(!UpdateService.ShouldAutoCheck(false, null, now), "关闭自动检查时不应触发");
    AssertTrue(UpdateService.ShouldAutoCheck(true, null, now), "首次启动应自动检查");
    AssertTrue(!UpdateService.ShouldAutoCheck(true, now.AddHours(-12), now), "24小时内不应重复自动检查");
    AssertTrue(UpdateService.ShouldAutoCheck(true, now.AddHours(-25), now), "超过24小时应再次检查");

    var release = new ReleaseInfo("v1.9.0", UpdateService.ParseVersion("v1.9.0"), "更新说明", "https://example.com", "https://example.com/a.zip");
    AssertTrue(UpdateService.ShouldNotifyRelease(new Version(1, 8, 0), release, ""), "新版应提示");
    AssertTrue(!UpdateService.ShouldNotifyRelease(new Version(1, 8, 0), release, "v1.9.0"), "已跳过版本不应再提示");
    AssertTrue(!UpdateService.ShouldNotifyRelease(new Version(1, 9, 0), release, ""), "同版本不应提示");
});

RunTest("更新：GitHub Release JSON 解析、资产匹配与SHA-256校验", () =>
{
    var sampleJson = """
    {
      "tag_name": "v1.9.0",
      "html_url": "https://github.com/wiking1233/StickyNotesPro/releases/tag/v1.9.0",
      "body": "Desktop 1.9.0\nAndroid: 1.1.0",
      "assets": [
        {
          "name": "StickyNotesPro-Android-v1.1.0.apk",
          "browser_download_url": "https://example.com/app.apk",
          "size": 1000,
          "digest": "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
        },
        {
          "name": "StickyNotesPro-win-x64.zip",
          "browser_download_url": "https://example.com/win.zip",
          "size": 240000,
          "digest": "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
        }
      ]
    }
    """;

    var parsed = UpdateService.ParseLatestReleaseJson(sampleJson);
    AssertEqual("v1.9.0", parsed.TagName, "TagName");
    AssertEqual("https://example.com/win.zip", parsed.ZipDownloadUrl, "应优先匹配桌面 zip 资产");
    AssertEqual("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", parsed.ExpectedSha256, "应解析 sha256 digest");

    var dir = MakeTempDir("update_sha");
    try
    {
        var f = Path.Combine(dir, "sample.bin");
        File.WriteAllText(f, "hello-update", Encoding.UTF8);
        var actual = UpdateService.ComputeFileSha256Async(f).GetAwaiter().GetResult();
        AssertTrue(UpdateService.VerifyFileSha256Async(f, "sha256:" + actual).GetAwaiter().GetResult(), "正确 digest 应校验通过");
        AssertTrue(!UpdateService.VerifyFileSha256Async(f, "sha256:" + new string('0', 64)).GetAwaiter().GetResult(), "错误 digest 应校验失败");
    }
    finally { CleanupDir(dir); }
});

RunTest("更新脚本：备份旧程序且不碰用户数据目录", () =>
{
    var script = UpdateService.BuildApplyUpdateScript(1234, @"C:\Apps\SNP", @"C:\Temp\ext", @"C:\Temp\bak", @"C:\Temp\u.zip");
    AssertTrue(script.Contains(":rollback"), "应包含失败回滚分支");
    AssertTrue(script.Contains("copy /Y \"C:\\Apps\\SNP\\StickyNotesPro.exe\" \"C:\\Temp\\bak\\\""), "应先备份旧程序文件");
    AssertTrue(!script.Contains("LocalAppData") && !script.Contains("\\data"), "更新脚本不得触碰用户 data 目录");
});

RunTest("管理窗口布局：660/800/860/1100px 宽度标题不遮挡且零重叠", () =>
{
    Exception? staError = null;
    var t = new System.Threading.Thread(() =>
    {
        try
        {
            var win = new StickyNotesPro.Windows.ManagerWindow();
            foreach (var w in new[] { 660.0, 800.0, 860.0, 1100.0 })
            {
                var size = new System.Windows.Size(w, 620);
                var content = (System.Windows.FrameworkElement)win.Content;
                content.Measure(size);
                content.Arrange(new System.Windows.Rect(size));
                content.UpdateLayout();

                var titleEl = (System.Windows.FrameworkElement)win.FindName("AppTitleText");
                var actionsEl = (System.Windows.FrameworkElement)win.FindName("TopActionPanel");
                AssertTrue(titleEl != null && actionsEl != null, "未找到 AppTitleText 或 TopActionPanel");

                var titleOrigin = titleEl!.TranslatePoint(new System.Windows.Point(0, 0), content);
                var actionsOrigin = actionsEl!.TranslatePoint(new System.Windows.Point(0, 0), content);
                var titleRect = new System.Windows.Rect(titleOrigin, new System.Windows.Size(titleEl.ActualWidth, titleEl.ActualHeight));
                var actionsRect = new System.Windows.Rect(actionsOrigin, new System.Windows.Size(actionsEl.ActualWidth, actionsEl.ActualHeight));

                AssertTrue(titleRect.Width >= 100, $"宽度 {w}px 时标题被压缩 (ActualWidth={titleRect.Width:F1})");
                AssertTrue(!titleRect.IntersectsWith(actionsRect), $"宽度 {w}px 时标题与按钮区重叠 ({titleRect} vs {actionsRect})");
                Console.WriteLine($"  [LAYOUT] w={w}px: title={titleRect.Width:F1}x{titleRect.Height:F1} @ ({titleRect.Left:F1},{titleRect.Top:F1}), actions={actionsRect.Width:F1}x{actionsRect.Height:F1} @ ({actionsRect.Left:F1},{actionsRect.Top:F1})");
            }
            win.AllowClose = true;
            win.Close();
        }
        catch (Exception ex)
        {
            staError = ex;
        }
    });
    t.SetApartmentState(System.Threading.ApartmentState.STA);
    t.Start();
    t.Join();
    if (staError != null) throw staError;
});

Console.WriteLine($"\nSummary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

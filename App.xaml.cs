using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using StickyNotesPro.Models;
using StickyNotesPro.Services;
using StickyNotesPro.Windows;
using WpfApplication = System.Windows.Application;
using WpfMessageBox = System.Windows.MessageBox;

namespace StickyNotesPro;

public partial class App : WpfApplication
{
    private const string MutexName = "StickyNotesPro_SingleInstance_Mutex_V1";
    private const string ActivateEventName = "StickyNotesPro_Activate_Event_V1";
    private static readonly string PendingOpenQueuePath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "StickyNotesPro_OpenQueue.txt");

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const int SW_RESTORE = 9;

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _activateCts;
    private NoteStorageService _storage = null!;
    private AppSettings _settings = new();
    private GlobalHotkeyService _hotkeys = null!;
    private TrayIconService _tray = null!;
    private ManagerWindow _manager = null!;

    private List<NoteItem> _notes = new();
    private readonly Dictionary<string, StickyNoteWindow> _windows = new();
    private bool _notesVisible = true;
    private int _cascadeIndex = 0;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            // Forward any document file arguments to the running instance and wake it up
            try
            {
                var fileArgs = e.Args.Where(p => System.IO.File.Exists(p) && DocumentImportService.IsSupportedDocumentExtension(p)).ToList();
                if (fileArgs.Count > 0)
                {
                    System.IO.File.AppendAllLines(PendingOpenQueuePath, fileArgs);
                }
            }
            catch { }

            try
            {
                using var existingEvent = EventWaitHandle.OpenExisting(ActivateEventName);
                existingEvent.Set();
            }
            catch { }
            Shutdown();
            return;
        }

        StartActivationListener();

        _storage = new NoteStorageService();
        _settings = _storage.LoadSettings();
        var loadResult = _storage.LoadNotesWithDiagnostics();
        _notes = loadResult.Notes;

        _manager = new ManagerWindow();
        _manager.BindActions(
            getNotes: () => _notes,
            getGroups: GetAllGroups,
            getTags: GetAllTags,
            onNewNote: CreateAndShowNewNote,
            onOpenDocumentDialog: OpenDocumentDialog,
            onOpenDocuments: OpenDocumentsAsNotes,
            onOpenNote: OpenNoteWindow,
            onTogglePin: TogglePinNote,
            onDeleteNote: DeleteNote,
            onUpdateNoteOrg: UpdateNoteOrganization,
            onAddGroup: AddGroup,
            onRenameGroup: RenameGroup,
            onDeleteGroup: DeleteGroup,
            onRenameTag: RenameTag,
            onDeleteTag: DeleteTag,
            onShowAll: ShowAllOpenNotes,
            onHideAll: HideAllNotes,
            onOpenDataFolder: OpenDataFolder,
            onExportAll: dir => _storage.ExportAllMarkdown(dir),
            onExportBackupZip: ExportBackupZip,
            onImportBackupZip: ImportBackupZip,
            onToggleDarkMode: ToggleDarkMode,
            onCheckUpdate: () => _ = CheckForUpdatesAsync(isAutomatic: false),
            resolveImagePath: _storage.ResolveImagePath,
            isDarkMode: _settings.IsDarkMode,
            storageHint: loadResult.IsWriteBlocked
                ? "只读保护：notes.json 损坏，请先恢复备份"
                : $"增量原子保存 · {System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(_storage.DataDirectory))}\\data");

        if (!string.IsNullOrWhiteSpace(_storage.LastMigrationError))
        {
            WpfMessageBox.Show(
                _storage.LastMigrationMessage ?? "数据迁移失败，已保留旧目录数据。",
                "数据目录迁移提示",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        if (loadResult.Status is LoadNotesStatus.RecoveredFromBackup or LoadNotesStatus.RecoveredFromMarkdown)
        {
            WpfMessageBox.Show(loadResult.Message, "便签数据已自动恢复", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        else if (loadResult.Status == LoadNotesStatus.Corrupted)
        {
            WpfMessageBox.Show(loadResult.Message, "便签数据损坏（已开启只读保护）", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        SetupTray();
        SetupHotkeys();

        // Restore open notes and open any document passed via command-line arguments
        var openNotes = _notes.Where(n => n.IsOpen).ToList();
        var startupDocs = e.Args
            .Where(p => System.IO.File.Exists(p) && DocumentImportService.IsSupportedDocumentExtension(p))
            .ToList();
        if (startupDocs.Count > 0)
        {
            OpenDocumentsAsNotes(startupDocs);
        }
        else if (openNotes.Count > 0)
        {
            foreach (var note in openNotes)
            {
                OpenNoteWindow(note, activate: true);
            }
        }
        else
        {
            OpenManagerWindow();
        }

        // Daily automatic update check (non-blocking, silent on network failure)
        if (UpdateService.ShouldAutoCheck(_settings.AutoCheckUpdates, _settings.LastUpdateCheckUtc, DateTime.UtcNow))
        {
            _ = CheckForUpdatesAsync(isAutomatic: true);
        }
    }

    private void StartActivationListener()
    {
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        _activateCts = new CancellationTokenSource();
        var token = _activateCts.Token;

        var thread = new Thread(() =>
        {
            var handles = new WaitHandle[] { _activateEvent, token.WaitHandle };
            while (!token.IsCancellationRequested)
            {
                int idx = WaitHandle.WaitAny(handles);
                if (idx == 0)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        var queuedDocs = ConsumePendingOpenQueue();
                        if (queuedDocs.Count > 0)
                        {
                            OpenDocumentsAsNotes(queuedDocs);
                        }
                        else
                        {
                            if (_notes.Any(n => n.IsOpen))
                            {
                                ShowAllOpenNotes();
                            }
                            else
                            {
                                OpenManagerWindow();
                            }
                        }
                    });
                }
                else
                {
                    break;
                }
            }
        })
        {
            IsBackground = true,
            Name = "StickyNotesPro_ActivateListener"
        };
        thread.Start();
    }

    private void SetupTray()
    {
        _tray = new TrayIconService();
        _tray.NewNoteRequested += () => Dispatcher.Invoke(CreateAndShowNewNote);
        _tray.OpenDocumentRequested += () => Dispatcher.Invoke(OpenDocumentDialog);
        _tray.OpenManagerRequested += () => Dispatcher.Invoke(OpenManagerWindow);
        _tray.ToggleShowHideRequested += () => Dispatcher.Invoke(ToggleAllNotesVisibility);
        _tray.ShowAllRequested += () => Dispatcher.Invoke(ShowAllOpenNotes);
        _tray.HideAllRequested += () => Dispatcher.Invoke(HideAllNotes);
        _tray.OpenDataFolderRequested += () => Dispatcher.Invoke(OpenDataFolder);
        _tray.ToggleDarkModeRequested += () => Dispatcher.Invoke(ToggleDarkMode);
        _tray.CheckUpdateRequested += () => Dispatcher.Invoke(() => _ = CheckForUpdatesAsync(isAutomatic: false));
        _tray.ExitRequested += () => Dispatcher.Invoke(ExitApplication);
    }

    private void SetupHotkeys()
    {
        _hotkeys = new GlobalHotkeyService();
        const uint ctrlAlt = GlobalHotkeyService.MOD_CONTROL | GlobalHotkeyService.MOD_ALT;
        _hotkeys.Register(ctrlAlt, 0x4E, CreateAndShowNewNote);       // Ctrl+Alt+N
        _hotkeys.Register(ctrlAlt, 0x53, ToggleAllNotesVisibility);   // Ctrl+Alt+S
        _hotkeys.Register(ctrlAlt, 0x4D, OpenManagerWindow);          // Ctrl+Alt+M
    }

    private void CreateAndShowNewNote()
    {
        var colors = NoteThemes.All.Select(t => t.Key).ToArray();
        int offset = (_cascadeIndex++ % 8) * 28;
        var note = new NoteItem
        {
            Title = "",
            Content = "",
            ColorKey = colors[_notes.Count % (colors.Length - 1)],
            IsOpen = true,
            IsPreviewMode = false,
            Left = 180 + offset,
            Top = 140 + offset,
            Width = 330,
            Height = 340
        };
        _notes.Insert(0, note);
        SaveAllAndRefresh();
        OpenNoteWindow(note, activate: true);
    }

    private void OpenNoteWindow(NoteItem note) => OpenNoteWindow(note, activate: true);

    private void OpenNoteWindow(NoteItem note, bool activate)
    {
        note.IsOpen = true;
        _notesVisible = true;

        StickyNoteWindow targetWindow;
        if (_windows.TryGetValue(note.Id, out var existing))
        {
            existing.RefreshExternalChanges();
            targetWindow = existing;
        }
        else
        {
            var win = new StickyNoteWindow(
                note,
                storage: _storage,
                globalDarkMode: _settings.IsDarkMode,
                getGroups: GetAllGroups,
                getTags: GetAllTags,
                onUpdateOrg: UpdateNoteOrganization,
                onOpenDocuments: OpenDocumentsAsNotes,
                onChanged: _ => SaveAllAndRefresh(debounced: true),
                onNewNote: CreateAndShowNewNote,
                onHidden: _ => SaveAllAndRefresh(debounced: false),
                onToggleGlobalDarkMode: ToggleDarkMode);
            _windows[note.Id] = win;
            targetWindow = win;
        }

        if (activate)
        {
            BringWindowToFront(targetWindow, note.IsTopmost, focus: true);
            // Re-assert after the current mouse/input event completes (e.g. clicking a card in ManagerWindow)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (targetWindow.IsVisible)
                    BringWindowToFront(targetWindow, note.IsTopmost, focus: true);
            });
        }
        else
        {
            BringWindowToFront(targetWindow, note.IsTopmost, focus: false);
        }

        SaveAllAndRefresh();
    }

    private static void BringWindowToFront(Window window, bool keepTopmost, bool focus)
    {
        if (!window.IsVisible)
            window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;

        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        if (hwnd != IntPtr.Zero)
        {
            ShowWindow(hwnd, SW_RESTORE);
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
            if (!keepTopmost)
            {
                SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
            }
            BringWindowToTop(hwnd);
            if (focus)
            {
                SetForegroundWindow(hwnd);
            }
        }

        if (focus)
        {
            window.Activate();
            window.Focus();
        }
    }

    private void TogglePinNote(NoteItem note)
    {
        note.IsPinned = !note.IsPinned;
        note.UpdatedAt = DateTime.Now;
        SaveAllAndRefresh();
    }

    private void DeleteNote(NoteItem note)
    {
        if (_windows.TryGetValue(note.Id, out var win))
        {
            win.Close();
            _windows.Remove(note.Id);
        }
        _notes.Remove(note);
        _storage.DeleteMarkdownForId(note.Id);
        SaveAllAndRefresh();
    }

    private void ToggleAllNotesVisibility()
    {
        bool anyVisible = _windows.Values.Any(w => w.IsVisible) || _manager.IsVisible;
        if (anyVisible && _notesVisible)
        {
            HideAllNotes();
        }
        else
        {
            ShowAllOpenNotes();
        }
    }

    private void ShowAllOpenNotes()
    {
        _notesVisible = true;
        var openNotes = _notes.Where(n => n.IsOpen).ToList();
        if (openNotes.Count == 0 && _notes.Count > 0)
        {
            OpenManagerWindow();
            return;
        }
        foreach (var note in openNotes.AsEnumerable().Reverse())
        {
            OpenNoteWindow(note, activate: false);
        }
        if (openNotes.Count > 0 && _windows.TryGetValue(openNotes[0].Id, out var first))
        {
            BringWindowToFront(first, openNotes[0].IsTopmost, focus: true);
        }
    }

    private void HideAllNotes()
    {
        _notesVisible = false;
        foreach (var win in _windows.Values)
        {
            win.Hide();
        }
        if (_manager.IsVisible)
        {
            _manager.Hide();
        }
    }

    private void OpenManagerWindow()
    {
        _manager.RefreshList();
        BringWindowToFront(_manager, keepTopmost: false, focus: true);
    }

    private bool _checkingUpdate = false;

    private async System.Threading.Tasks.Task CheckForUpdatesAsync(bool isAutomatic)
    {
        if (_checkingUpdate) return;
        _checkingUpdate = true;
        if (!isAutomatic) _manager?.SetUpdateCheckingState(true);

        try
        {
            var latest = await UpdateService.CheckLatestReleaseAsync();
            _settings.LastUpdateCheckUtc = DateTime.UtcNow;
            _storage.SaveSettings(_settings);

            if (UpdateService.CompareVersions(latest.ParsedVersion, UpdateService.CurrentVersion) <= 0)
            {
                if (!isAutomatic)
                {
                    WpfMessageBox.Show(
                        $"当前已是最新版本（{UpdateService.CurrentVersionTag}），无需更新。\n\n自动检查更新：已{(_settings.AutoCheckUpdates ? "开启" : "关闭")}（每天最多一次）",
                        "检查更新",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                return;
            }

            if (isAutomatic && !UpdateService.ShouldNotifyRelease(UpdateService.CurrentVersion, latest, _settings.SkippedUpdateVersion))
            {
                return;
            }

            var prompt = new UpdateDialogWindow(latest, UpdateService.CurrentVersionTag, _settings.IsDarkMode);
            prompt.ShowDialog();

            if (prompt.Choice == UpdatePromptChoice.SkipVersion)
            {
                _settings.SkippedUpdateVersion = latest.TagName;
                _storage.SaveSettings(_settings);
                return;
            }

            if (prompt.Choice != UpdatePromptChoice.DownloadNow)
                return;

            var batPath = await UpdateDialogWindow.ShowDownloadProgressAsync(
                latest,
                UpdateService.CurrentVersionTag,
                _settings.IsDarkMode);

            if (string.IsNullOrEmpty(batPath))
            {
                return; // user cancelled
            }

            if (!_storage.IsWriteBlocked)
            {
                _storage.FlushPendingSave();
                _storage.SaveAll(_notes);
            }
            UpdateService.LaunchUpdateScript(batPath);
            ExitApplication();
        }
        catch (Exception ex)
        {
            if (isAutomatic)
            {
                // Auto check must fail silently without disturbing the user.
                return;
            }

            var mirror = await UpdateService.FetchFallbackMirrorAsync();
            var openMirror = WpfMessageBox.Show(
                $"检查或下载 GitHub 更新失败：\n{ex.Message}\n\n可使用蓝奏云国内镜像手动下载（当前镜像版本 v{mirror.Version}）：\n{mirror.LanzouUrl}\n提取码：{mirror.ExtractCode}\n\n是否立即打开浏览器前往蓝奏云镜像？",
                "更新检查失败",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (openMirror == MessageBoxResult.Yes)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(mirror.LanzouUrl) { UseShellExecute = true });
                }
                catch { }
            }
        }
        finally
        {
            _checkingUpdate = false;
            if (!isAutomatic) _manager?.SetUpdateCheckingState(false);
        }
    }

    private void ToggleDarkMode()
    {
        _settings.IsDarkMode = !_settings.IsDarkMode;
        _storage.SaveSettings(_settings);
        _manager.SetDarkMode(_settings.IsDarkMode);
        foreach (var win in _windows.Values)
        {
            win.SetDarkMode(_settings.IsDarkMode);
        }
    }

    private List<string> ConsumePendingOpenQueue()
    {
        try
        {
            if (!System.IO.File.Exists(PendingOpenQueuePath)) return new List<string>();
            var lines = System.IO.File.ReadAllLines(PendingOpenQueuePath)
                .Select(l => l.Trim())
                .Where(l => !string.IsNullOrWhiteSpace(l) && System.IO.File.Exists(l))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            System.IO.File.Delete(PendingOpenQueuePath);
            return lines;
        }
        catch
        {
            return new List<string>();
        }
    }

    private void OpenDocumentDialog()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "打开文档为便签（支持 md / txt / docx / rtf / json 等）",
            Filter = DocumentImportService.OpenFileDialogFilter,
            Multiselect = true,
            CheckFileExists = true
        };
        if (dialog.ShowDialog() == true && dialog.FileNames.Length > 0)
        {
            OpenDocumentsAsNotes(dialog.FileNames);
        }
    }

    private void OpenDocumentsAsNotes(IEnumerable<string> filePaths)
    {
        var errors = new List<string>();
        var opened = new List<NoteItem>();

        foreach (var path in filePaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var note = DocumentImportService.ImportFileAsNote(path);
                int offset = (_cascadeIndex++ % 8) * 28;
                note.Left = 180 + offset;
                note.Top = 120 + offset;

                _notes.Insert(0, note);
                EnsureGroupSaved(note.Group);
                opened.Add(note);
            }
            catch (Exception ex)
            {
                errors.Add($"{System.IO.Path.GetFileName(path)}：{ex.Message}");
            }
        }

        if (opened.Count > 0)
        {
            SaveAllAndRefresh();
            foreach (var note in opened)
            {
                OpenNoteWindow(note, activate: true);
            }
        }

        if (errors.Count > 0)
        {
            WpfMessageBox.Show(
                "以下文档未能打开：\n" + string.Join("\n", errors),
                "打开文档失败",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void OpenDataFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo(_storage.DataDirectory) { UseShellExecute = true });
        }
        catch { }
    }

    private List<string> GetAllGroups()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var g in _settings.CustomGroups ?? new List<string>())
        {
            var clean = (g ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(clean) && set.Add(clean))
                result.Add(clean);
        }
        foreach (var n in _notes)
        {
            var clean = (n.Group ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(clean) && set.Add(clean))
                result.Add(clean);
        }
        return result;
    }

    private List<string> GetAllTags()
    {
        return _notes
            .SelectMany(n => n.Tags ?? new List<string>())
            .Select(t => (t ?? "").Trim())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void EnsureGroupSaved(string? groupName)
    {
        var clean = (groupName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(clean)) return;
        _settings.CustomGroups ??= new List<string>();
        if (!_settings.CustomGroups.Any(g => g.Equals(clean, StringComparison.OrdinalIgnoreCase)))
        {
            _settings.CustomGroups.Add(clean);
            _storage.SaveSettings(_settings);
        }
    }

    private void AddGroup(string groupName)
    {
        EnsureGroupSaved(groupName);
        _manager?.RefreshList();
    }

    private void RenameGroup(string oldName, string newName)
    {
        var cleanOld = (oldName ?? "").Trim();
        var cleanNew = (newName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(cleanOld) || string.IsNullOrWhiteSpace(cleanNew)) return;

        _settings.CustomGroups ??= new List<string>();
        bool replaced = false;
        for (int i = 0; i < _settings.CustomGroups.Count; i++)
        {
            if (_settings.CustomGroups[i].Equals(cleanOld, StringComparison.OrdinalIgnoreCase))
            {
                _settings.CustomGroups[i] = cleanNew;
                replaced = true;
            }
        }
        if (!replaced) _settings.CustomGroups.Add(cleanNew);
        _settings.CustomGroups = _settings.CustomGroups
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        _storage.SaveSettings(_settings);

        foreach (var note in _notes)
        {
            if (string.Equals(note.Group, cleanOld, StringComparison.OrdinalIgnoreCase))
            {
                note.Group = cleanNew;
                note.UpdatedAt = DateTime.Now;
            }
        }

        SaveAllAndRefresh();
        RefreshAllOpenNoteWindows();
    }

    private void DeleteGroup(string groupName)
    {
        var clean = (groupName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(clean)) return;

        _settings.CustomGroups?.RemoveAll(g => g.Equals(clean, StringComparison.OrdinalIgnoreCase));
        _storage.SaveSettings(_settings);

        foreach (var note in _notes)
        {
            if (string.Equals(note.Group, clean, StringComparison.OrdinalIgnoreCase))
            {
                note.Group = "";
                note.UpdatedAt = DateTime.Now;
            }
        }

        SaveAllAndRefresh();
        RefreshAllOpenNoteWindows();
    }

    private void RenameTag(string oldTag, string newTag)
    {
        var cleanOld = (oldTag ?? "").Trim().TrimStart('#');
        var cleanNew = (newTag ?? "").Trim().TrimStart('#');
        if (string.IsNullOrWhiteSpace(cleanOld) || string.IsNullOrWhiteSpace(cleanNew)) return;

        foreach (var note in _notes)
        {
            if (note.Tags == null || note.Tags.Count == 0) continue;
            bool changed = false;
            var updated = new List<string>();
            foreach (var t in note.Tags)
            {
                if (t.Equals(cleanOld, StringComparison.OrdinalIgnoreCase))
                {
                    updated.Add(cleanNew);
                    changed = true;
                }
                else
                {
                    updated.Add(t);
                }
            }
            if (changed)
            {
                note.Tags = updated.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                note.UpdatedAt = DateTime.Now;
            }
        }

        SaveAllAndRefresh();
        RefreshAllOpenNoteWindows();
    }

    private void DeleteTag(string tagName)
    {
        var clean = (tagName ?? "").Trim().TrimStart('#');
        if (string.IsNullOrWhiteSpace(clean)) return;

        foreach (var note in _notes)
        {
            if (note.Tags == null || note.Tags.Count == 0) continue;
            int removed = note.Tags.RemoveAll(t => t.Equals(clean, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
            {
                note.UpdatedAt = DateTime.Now;
            }
        }

        SaveAllAndRefresh();
        RefreshAllOpenNoteWindows();
    }

    private void UpdateNoteOrganization(NoteItem note, string group, List<string> tags)
    {
        note.Group = (group ?? "").Trim();
        note.Tags = (tags ?? new List<string>())
            .Select(t => t.Trim().TrimStart('#'))
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();
        note.UpdatedAt = DateTime.Now;
        EnsureGroupSaved(note.Group);

        SaveAllAndRefresh();
        if (_windows.TryGetValue(note.Id, out var win))
        {
            win.RefreshExternalChanges();
        }
    }

    private void RefreshAllOpenNoteWindows()
    {
        foreach (var win in _windows.Values)
        {
            win.RefreshExternalChanges();
        }
    }

    private void ExportBackupZip(string zipPath)
    {
        try
        {
            _storage.FlushPendingSave();
            var manifest = _storage.ExportBackupZip(zipPath, _notes, _settings);
            WpfMessageBox.Show(
                $"已导出完整备份包：\n{zipPath}\n\n便签数：{manifest.NoteCount}\n图片数：{manifest.ImageCount}\n包含设置：{(manifest.HasSettings ? "是" : "否")}\n格式版本：v{manifest.FormatVersion}",
                "导出 ZIP 成功",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            WpfMessageBox.Show($"导出备份包失败：\n{ex.Message}", "导出失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ImportBackupZip(string zipPath)
    {
        try
        {
            _storage.FlushPendingSave();
            var preview = _storage.InspectBackupZip(zipPath, _notes);
            var warningText = preview.Warnings.Count > 0
                ? "\n\n提示：\n- " + string.Join("\n- ", preview.Warnings)
                : "";

            var summary =
                $"备份包版本：v{preview.Manifest.FormatVersion}（应用 {preview.Manifest.AppVersion}）\n" +
                $"导出时间：{preview.Manifest.ExportedAt:yyyy-MM-dd HH:mm:ss}\n" +
                $"便签数量：{preview.Manifest.NoteCount}\n" +
                $"图片数量：{preview.Manifest.ImageCount}\n" +
                $"包含设置：{(preview.Manifest.HasSettings ? "是" : "否")}\n" +
                $"ID 冲突数：{preview.ConflictCount}" +
                warningText +
                "\n\n导入前会自动备份当前便签库到 data/backups/。\n" +
                "点击「是」：冲突便签保留两份（生成新 ID）\n" +
                "点击「否」：用备份包覆盖同 ID 便签\n" +
                "点击「取消」：取消导入";

            var choice = WpfMessageBox.Show(
                summary,
                "导入 ZIP 备份预览",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);

            if (choice == MessageBoxResult.Cancel) return;

            var strategy = choice == MessageBoxResult.Yes
                ? ImportConflictStrategy.KeepBoth
                : ImportConflictStrategy.Overwrite;

            var result = _storage.ImportBackupZip(zipPath, _notes, _settings, strategy);
            RefreshAllOpenNoteWindows();
            _manager?.RefreshList();

            WpfMessageBox.Show(
                $"导入完成（策略：{(strategy == ImportConflictStrategy.KeepBoth ? "保留两份" : "覆盖冲突")}）：\n" +
                $"新增：{result.AddedCount}，覆盖：{result.UpdatedCount}，重编号保留：{result.DuplicatedCount}，跳过：{result.SkippedCount}\n" +
                $"导入图片：{result.ImportedImagesCount}\n" +
                $"导入前备份：\n{result.PreImportBackupPath}",
                "导入 ZIP 成功",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            WpfMessageBox.Show($"导入备份包失败：\n{ex.Message}", "导入失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SaveAllAndRefresh(bool debounced = false)
    {
        if (!_storage.IsWriteBlocked)
        {
            if (debounced)
            {
                _storage.ScheduleSave(() => _notes.ToList());
            }
            else
            {
                _storage.SaveAll(_notes);
            }
        }
        if (_manager != null)
        {
            _manager.RefreshList();
        }
    }

    private void ExitApplication()
    {
        try
        {
            if (!_storage.IsWriteBlocked)
            {
                _storage.FlushPendingSave();
                _storage.SaveAll(_notes);
            }
        }
        catch { }

        foreach (var win in _windows.Values.ToList())
        {
            win.Close();
        }
        _windows.Clear();

        if (_manager != null)
        {
            _manager.AllowClose = true;
            _manager.Close();
        }

        _hotkeys?.Dispose();
        _tray?.Dispose();
        _storage?.Dispose();
        _activateCts?.Cancel();
        _activateEvent?.Dispose();
        _activateCts?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}

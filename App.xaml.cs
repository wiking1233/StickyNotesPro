using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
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
            // Signal the already-running instance to bring windows to front instead of showing an error box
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
        _notes = _storage.LoadNotes();

        _manager = new ManagerWindow();
        _manager.BindActions(
            getNotes: () => _notes,
            onNewNote: CreateAndShowNewNote,
            onOpenNote: OpenNoteWindow,
            onTogglePin: TogglePinNote,
            onDeleteNote: DeleteNote,
            onShowAll: ShowAllOpenNotes,
            onHideAll: HideAllNotes,
            onOpenDataFolder: OpenDataFolder,
            onExportAll: dir => _storage.ExportAllMarkdown(dir),
            onToggleDarkMode: ToggleDarkMode,
            onCheckUpdate: () => _ = CheckForUpdatesAsync(),
            resolveImagePath: _storage.ResolveImagePath,
            isDarkMode: _settings.IsDarkMode);

        SetupTray();
        SetupHotkeys();

        // Restore open notes and bring to front
        var openNotes = _notes.Where(n => n.IsOpen).ToList();
        if (openNotes.Count > 0)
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
                        ShowAllOpenNotes();
                        OpenManagerWindow();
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
        _tray.OpenManagerRequested += () => Dispatcher.Invoke(OpenManagerWindow);
        _tray.ToggleShowHideRequested += () => Dispatcher.Invoke(ToggleAllNotesVisibility);
        _tray.ShowAllRequested += () => Dispatcher.Invoke(ShowAllOpenNotes);
        _tray.HideAllRequested += () => Dispatcher.Invoke(HideAllNotes);
        _tray.OpenDataFolderRequested += () => Dispatcher.Invoke(OpenDataFolder);
        _tray.ToggleDarkModeRequested += () => Dispatcher.Invoke(ToggleDarkMode);
        _tray.CheckUpdateRequested += () => Dispatcher.Invoke(() => _ = CheckForUpdatesAsync());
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

        if (_windows.TryGetValue(note.Id, out var existing))
        {
            existing.RefreshExternalChanges();
            existing.Show();
            if (existing.WindowState == WindowState.Minimized)
                existing.WindowState = WindowState.Normal;
            if (activate) existing.Activate();
        }
        else
        {
            var win = new StickyNoteWindow(
                note,
                storage: _storage,
                globalDarkMode: _settings.IsDarkMode,
                onChanged: _ => SaveAllAndRefresh(),
                onNewNote: CreateAndShowNewNote,
                onHidden: _ => SaveAllAndRefresh(),
                onToggleGlobalDarkMode: ToggleDarkMode);
            _windows[note.Id] = win;
            win.Show();
            if (activate) win.Activate();
        }

        SaveAllAndRefresh();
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
        foreach (var note in openNotes)
        {
            OpenNoteWindow(note, activate: false);
        }
        if (openNotes.Count > 0 && _windows.TryGetValue(openNotes[0].Id, out var first))
        {
            first.Activate();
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
        _manager.Show();
        if (_manager.WindowState == WindowState.Minimized)
            _manager.WindowState = WindowState.Normal;
        _manager.Topmost = true;
        _manager.Activate();
        _manager.Topmost = false;
    }

    private bool _checkingUpdate = false;

    private async System.Threading.Tasks.Task CheckForUpdatesAsync()
    {
        if (_checkingUpdate) return;
        _checkingUpdate = true;
        _manager?.SetUpdateCheckingState(true);

        try
        {
            var latest = await UpdateService.CheckLatestReleaseAsync();
            if (latest.ParsedVersion <= UpdateService.CurrentVersion)
            {
                WpfMessageBox.Show(
                    $"当前已是最新版本（{UpdateService.CurrentVersionTag}），无需更新。",
                    "检查更新",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var notesPreview = string.IsNullOrWhiteSpace(latest.Notes)
                ? "包含最新功能优化与修复。"
                : (latest.Notes.Length > 300 ? latest.Notes[..300] + "…" : latest.Notes);

            var confirm = WpfMessageBox.Show(
                $"发现 GitHub 新版本：{latest.TagName}（当前 {UpdateService.CurrentVersionTag}）\n\n更新说明：\n{notesPreview}\n\n是否立即下载并自动更新？（不会影响你的便签与图片数据）",
                "发现新版本",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            var batPath = await UpdateService.DownloadAndPrepareUpdateScriptAsync(latest);
            _storage.SaveAll(_notes);
            UpdateService.LaunchUpdateScript(batPath);
            ExitApplication();
        }
        catch (Exception ex)
        {
            var openPage = WpfMessageBox.Show(
                $"检查或下载 GitHub 更新失败：\n{ex.Message}\n\n是否打开浏览器前往 GitHub Releases 页面手动查看？",
                "更新检查失败",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (openPage == MessageBoxResult.Yes)
            {
                try
                {
                    Process.Start(new ProcessStartInfo("https://github.com/wiking1233/StickyNotesPro/releases") { UseShellExecute = true });
                }
                catch { }
            }
        }
        finally
        {
            _checkingUpdate = false;
            _manager?.SetUpdateCheckingState(false);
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

    private void OpenDataFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo(_storage.DataDirectory) { UseShellExecute = true });
        }
        catch { }
    }

    private void SaveAllAndRefresh()
    {
        _storage.SaveAll(_notes);
        if (_manager != null)
        {
            _manager.RefreshList();
        }
    }

    private void ExitApplication()
    {
        try
        {
            _storage.SaveAll(_notes);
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
        _activateCts?.Cancel();
        _activateEvent?.Dispose();
        _activateCts?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}

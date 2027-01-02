using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using StickyNotesPro.Controls;
using StickyNotesPro.Models;
using Forms = System.Windows.Forms;
using WpfButton = System.Windows.Controls.Button;
using WpfBrush = System.Windows.Media.SolidColorBrush;
using WpfColor = System.Windows.Media.Color;
using WpfMessageBox = System.Windows.MessageBox;

namespace StickyNotesPro.Windows;

public partial class ManagerWindow : Window
{
    private static readonly Regex CardImageRegex = new(@"!\[([^\]]*)\]\(([^)]+)\)", RegexOptions.Compiled);

    private Func<List<NoteItem>> _getNotes = () => new();
    private Func<List<string>> _getGroups = () => new();
    private Func<List<string>> _getTags = () => new();
    private Action _onNewNote = () => { };
    private Action _onOpenDocumentDialog = () => { };
    private Action<IEnumerable<string>> _onOpenDocuments = _ => { };
    private Action<NoteItem> _onOpenNote = _ => { };
    private Action<NoteItem> _onTogglePin = _ => { };
    private Action<NoteItem> _onDeleteNote = _ => { };
    private Action<NoteItem, string, List<string>> _onUpdateNoteOrg = (_, _, _) => { };
    private Action<string> _onAddGroup = _ => { };
    private Action<string, string> _onRenameGroup = (_, _) => { };
    private Action<string> _onDeleteGroup = _ => { };
    private Action<string, string> _onRenameTag = (_, _) => { };
    private Action<string> _onDeleteTag = _ => { };
    private Action _onShowAll = () => { };
    private Action _onHideAll = () => { };
    private Action _onOpenDataFolder = () => { };
    private Func<string, int> _onExportAll = _ => 0;
    private Action<string> _onExportBackupZip = _ => { };
    private Action<string> _onImportBackupZip = _ => { };
    private Action _onToggleDarkMode = () => { };
    private Action _onCheckUpdate = () => { };
    private Func<string, string> _resolveImagePath = p => p;

    private string _activeGroupFilter = "ALL"; // ALL, PINNED, TODO, UNGROUPED, or GROUP:<name>
    private string? _activeTagFilter = null;   // null = all tags, or specific tag name
    private string? _activeColorKey = null;
    private bool _isDarkMode = false;
    public bool AllowClose { get; set; } = false;

    public ManagerWindow()
    {
        InitializeComponent();
        Closing += (_, e) =>
        {
            if (!AllowClose)
            {
                // Hide to tray instead of exiting app
                e.Cancel = true;
                Hide();
            }
        };
    }

    public void BindActions(
        Func<List<NoteItem>> getNotes,
        Func<List<string>> getGroups,
        Func<List<string>> getTags,
        Action onNewNote,
        Action onOpenDocumentDialog,
        Action<IEnumerable<string>> onOpenDocuments,
        Action<NoteItem> onOpenNote,
        Action<NoteItem> onTogglePin,
        Action<NoteItem> onDeleteNote,
        Action<NoteItem, string, List<string>> onUpdateNoteOrg,
        Action<string> onAddGroup,
        Action<string, string> onRenameGroup,
        Action<string> onDeleteGroup,
        Action<string, string> onRenameTag,
        Action<string> onDeleteTag,
        Action onShowAll,
        Action onHideAll,
        Action onOpenDataFolder,
        Func<string, int> onExportAll,
        Action<string> onExportBackupZip,
        Action<string> onImportBackupZip,
        Action onToggleDarkMode,
        Action onCheckUpdate,
        Func<string, string> resolveImagePath,
        bool isDarkMode,
        string? storageHint = null)
    {
        _getNotes = getNotes;
        _getGroups = getGroups;
        _getTags = getTags;
        _onNewNote = onNewNote;
        _onOpenDocumentDialog = onOpenDocumentDialog;
        _onOpenDocuments = onOpenDocuments;
        _onOpenNote = onOpenNote;
        _onTogglePin = onTogglePin;
        _onDeleteNote = onDeleteNote;
        _onUpdateNoteOrg = onUpdateNoteOrg;
        _onAddGroup = onAddGroup;
        _onRenameGroup = onRenameGroup;
        _onDeleteGroup = onDeleteGroup;
        _onRenameTag = onRenameTag;
        _onDeleteTag = onDeleteTag;
        _onShowAll = onShowAll;
        _onHideAll = onHideAll;
        _onOpenDataFolder = onOpenDataFolder;
        _onExportAll = onExportAll;
        _onExportBackupZip = onExportBackupZip;
        _onImportBackupZip = onImportBackupZip;
        _onToggleDarkMode = onToggleDarkMode;
        _onCheckUpdate = onCheckUpdate;
        _resolveImagePath = resolveImagePath;
        _isDarkMode = isDarkMode;

        if (!string.IsNullOrWhiteSpace(storageHint))
        {
            StorageHintText.Text = storageHint;
        }

        UpdateBtn.ToolTip = $"从 GitHub 检查并同步最新版本（当前 {Services.UpdateService.CurrentVersionTag}）";
        ApplyDarkModeTheme();
        RefreshList();
    }

    public void SetDarkMode(bool isDark)
    {
        _isDarkMode = isDark;
        ApplyDarkModeTheme();
        RefreshList();
    }

    private void ApplyDarkModeTheme()
    {
        if (_isDarkMode)
        {
            Background = new WpfBrush(WpfColor.FromRgb(22, 25, 31));
            TopBarBorder.Background = new WpfBrush(WpfColor.FromRgb(29, 33, 41));
            TopBarBorder.BorderBrush = new WpfBrush(WpfColor.FromRgb(46, 52, 64));
            FilterBarBorder.Background = new WpfBrush(WpfColor.FromRgb(26, 29, 36));
            FilterBarBorder.BorderBrush = new WpfBrush(WpfColor.FromRgb(46, 52, 64));
            BottomBarBorder.Background = new WpfBrush(WpfColor.FromRgb(29, 33, 41));
            BottomBarBorder.BorderBrush = new WpfBrush(WpfColor.FromRgb(46, 52, 64));

            AppTitleText.Foreground = new WpfBrush(WpfColor.FromRgb(234, 238, 245));
            SummaryText.Foreground = new WpfBrush(WpfColor.FromRgb(148, 163, 184));
            ShortcutHintText.Foreground = new WpfBrush(WpfColor.FromRgb(148, 163, 184));
            StorageHintText.Foreground = new WpfBrush(WpfColor.FromRgb(118, 130, 148));

            SearchBorder.Background = new WpfBrush(WpfColor.FromRgb(39, 44, 54));
            SearchBox.Foreground = new WpfBrush(WpfColor.FromRgb(234, 238, 245));
            SearchBox.CaretBrush = new WpfBrush(WpfColor.FromRgb(234, 238, 245));
            SearchPlaceholder.Foreground = new WpfBrush(WpfColor.FromRgb(128, 140, 158));

            DarkModeBtn.Content = "☀ 日间";
            foreach (var btn in new[] { OpenDocBtn, DarkModeBtn, ShowAllBtn, HideAllBtn, ExportAllBtn, ExportZipBtn, ImportZipBtn, OpenFolderBtn, UpdateBtn, ManageGroupTagBtn })
            {
                btn.Background = new WpfBrush(WpfColor.FromRgb(38, 43, 53));
                btn.Foreground = new WpfBrush(WpfColor.FromRgb(226, 232, 240));
                btn.BorderBrush = new WpfBrush(WpfColor.FromRgb(58, 66, 82));
            }
        }
        else
        {
            Background = new WpfBrush(WpfColor.FromRgb(244, 246, 250));
            TopBarBorder.Background = System.Windows.Media.Brushes.White;
            TopBarBorder.BorderBrush = new WpfBrush(WpfColor.FromRgb(229, 233, 240));
            FilterBarBorder.Background = new WpfBrush(WpfColor.FromRgb(248, 250, 252));
            FilterBarBorder.BorderBrush = new WpfBrush(WpfColor.FromRgb(229, 233, 240));
            BottomBarBorder.Background = System.Windows.Media.Brushes.White;
            BottomBarBorder.BorderBrush = new WpfBrush(WpfColor.FromRgb(229, 233, 240));

            AppTitleText.Foreground = new WpfBrush(WpfColor.FromRgb(30, 41, 59));
            SummaryText.Foreground = new WpfBrush(WpfColor.FromRgb(100, 116, 139));
            ShortcutHintText.Foreground = new WpfBrush(WpfColor.FromRgb(100, 116, 139));
            StorageHintText.Foreground = new WpfBrush(WpfColor.FromRgb(148, 163, 184));

            SearchBorder.Background = new WpfBrush(WpfColor.FromRgb(241, 245, 249));
            SearchBox.Foreground = new WpfBrush(WpfColor.FromRgb(30, 41, 59));
            SearchBox.CaretBrush = new WpfBrush(WpfColor.FromRgb(30, 41, 59));
            SearchPlaceholder.Foreground = new WpfBrush(WpfColor.FromRgb(148, 163, 184));

            DarkModeBtn.Content = "🌙 夜间";
            foreach (var btn in new[] { OpenDocBtn, DarkModeBtn, ShowAllBtn, HideAllBtn, ExportAllBtn, ExportZipBtn, ImportZipBtn, OpenFolderBtn, UpdateBtn, ManageGroupTagBtn })
            {
                btn.Background = System.Windows.Media.Brushes.White;
                btn.Foreground = new WpfBrush(WpfColor.FromRgb(51, 65, 85));
                btn.BorderBrush = new WpfBrush(WpfColor.FromRgb(226, 232, 240));
            }
        }
    }

    public void RefreshList()
    {
        var allNotes = _getNotes();
        int openCount = allNotes.Count(n => n.IsOpen);
        SummaryText.Text = $"共 {allNotes.Count} 条便签 · 当前桌面显示 {openCount} 条";

        BuildFilterTabs(allNotes);
        BuildColorFilters();
        RenderCards(allNotes);
    }

    private void BuildFilterTabs(List<NoteItem> allNotes)
    {
        GroupTabsPanel.Children.Clear();
        TagTabsPanel.Children.Clear();

        var allGroups = _getGroups();
        if (_activeGroupFilter.StartsWith("GROUP:"))
        {
            var gName = _activeGroupFilter[6..];
            if (!allGroups.Any(g => g.Equals(gName, StringComparison.OrdinalIgnoreCase)))
                _activeGroupFilter = "ALL";
        }

        AddGroupChip("全部", "ALL", allNotes.Count);
        AddGroupChip("📌 已置顶", "PINNED", allNotes.Count(n => n.IsPinned));
        AddGroupChip("☑ 待办未完", "TODO", allNotes.Count(n => n.HasUnfinishedTodos));

        if (allGroups.Count > 0)
        {
            int ungroupedCount = allNotes.Count(n => string.IsNullOrWhiteSpace(n.Group));
            AddGroupChip("未分组", "UNGROUPED", ungroupedCount);
            foreach (var g in allGroups)
            {
                int count = allNotes.Count(n => string.Equals(n.Group, g, StringComparison.OrdinalIgnoreCase));
                AddGroupChip("📁 " + g, "GROUP:" + g, count, customGroupName: g);
            }
        }

        var allTagGroups = allNotes
            .SelectMany(n => n.Tags ?? new List<string>())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (_activeTagFilter != null && !allTagGroups.Any(g => g.Key.Equals(_activeTagFilter, StringComparison.OrdinalIgnoreCase)))
        {
            _activeTagFilter = null;
        }

        if (allTagGroups.Count > 0)
        {
            TagTabsPanel.Visibility = Visibility.Visible;
            AddTagChip("全部标签", null, allNotes.Count);
            foreach (var tg in allTagGroups)
            {
                var displayTag = tg.First();
                AddTagChip("#" + displayTag, displayTag, tg.Count());
            }
        }
        else
        {
            TagTabsPanel.Visibility = Visibility.Collapsed;
        }
    }

    private WpfButton CreatePillChip(string text, bool active, bool isTagStyle = false)
    {
        var activeBg = isTagStyle
            ? new WpfBrush(WpfColor.FromRgb(99, 102, 241))
            : new WpfBrush(WpfColor.FromRgb(59, 102, 245));

        var btn = new WpfButton
        {
            Content = text,
            Margin = new Thickness(0, 2, 6, 2),
            Padding = new Thickness(10, 4, 10, 4),
            FontSize = isTagStyle ? 11.5 : 12,
            Cursor = System.Windows.Input.Cursors.Hand,
            BorderThickness = new Thickness(1),
            Background = active
                ? activeBg
                : (_isDarkMode ? new WpfBrush(WpfColor.FromRgb(38, 43, 53)) : System.Windows.Media.Brushes.White),
            Foreground = active
                ? System.Windows.Media.Brushes.White
                : (_isDarkMode ? new WpfBrush(WpfColor.FromRgb(218, 226, 238)) : new WpfBrush(WpfColor.FromRgb(51, 65, 85))),
            BorderBrush = active
                ? activeBg
                : (_isDarkMode ? new WpfBrush(WpfColor.FromRgb(58, 66, 82)) : new WpfBrush(WpfColor.FromRgb(226, 232, 240)))
        };

        var tpl = new ControlTemplate(typeof(WpfButton));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
        bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        bd.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        bd.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        bd.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        tpl.VisualTree = bd;
        btn.Template = tpl;
        return btn;
    }

    private void AddGroupChip(string label, string key, int count, string? customGroupName = null)
    {
        bool active = string.Equals(_activeGroupFilter, key, StringComparison.OrdinalIgnoreCase);
        var btn = CreatePillChip($"{label} ({count})", active, isTagStyle: false);
        btn.Click += (_, _) =>
        {
            _activeGroupFilter = key;
            RefreshList();
        };

        if (!string.IsNullOrWhiteSpace(customGroupName))
        {
            btn.ToolTip = "点击筛选分组；右键可重命名或删除此分组";
            var menu = new ContextMenu();
            var renameItem = new MenuItem { Header = $"重命名分组「{customGroupName}」" };
            renameItem.Click += (_, _) => PromptQuickRename("重命名分组", "输入新的分组名：", customGroupName, newName =>
            {
                if (string.Equals(_activeGroupFilter, "GROUP:" + customGroupName, StringComparison.OrdinalIgnoreCase))
                    _activeGroupFilter = "GROUP:" + newName;
                _onRenameGroup(customGroupName, newName);
            });
            var deleteItem = new MenuItem { Header = $"删除分组「{customGroupName}」" };
            deleteItem.Click += (_, _) =>
            {
                var res = WpfMessageBox.Show($"确定删除分组「{customGroupName}」吗？\n组内便签不会被删除，会自动变为「未分组」。",
                    "删除分组", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (res == MessageBoxResult.Yes)
                {
                    if (string.Equals(_activeGroupFilter, "GROUP:" + customGroupName, StringComparison.OrdinalIgnoreCase))
                        _activeGroupFilter = "ALL";
                    _onDeleteGroup(customGroupName);
                }
            };
            menu.Items.Add(renameItem);
            menu.Items.Add(deleteItem);
            btn.ContextMenu = menu;
        }

        GroupTabsPanel.Children.Add(btn);
    }

    private void AddTagChip(string label, string? tagName, int count)
    {
        bool active = tagName == null
            ? _activeTagFilter == null
            : string.Equals(_activeTagFilter, tagName, StringComparison.OrdinalIgnoreCase);
        var text = tagName == null ? label : $"{label} ({count})";
        var btn = CreatePillChip(text, active, isTagStyle: true);
        btn.Click += (_, _) =>
        {
            _activeTagFilter = (tagName != null && active) ? null : tagName;
            RefreshList();
        };

        if (!string.IsNullOrWhiteSpace(tagName))
        {
            btn.ToolTip = "点击按标签筛选；右键可全局重命名或删除此标签";
            var menu = new ContextMenu();
            var renameItem = new MenuItem { Header = $"重命名标签「#{tagName}」" };
            renameItem.Click += (_, _) => PromptQuickRename("重命名标签", "输入新的标签名（不含 #）：", tagName, newName =>
            {
                var clean = newName.Trim().TrimStart('#');
                if (!string.IsNullOrWhiteSpace(clean))
                {
                    if (string.Equals(_activeTagFilter, tagName, StringComparison.OrdinalIgnoreCase))
                        _activeTagFilter = clean;
                    _onRenameTag(tagName, clean);
                }
            });
            var deleteItem = new MenuItem { Header = $"全局删除标签「#{tagName}」" };
            deleteItem.Click += (_, _) =>
            {
                var res = WpfMessageBox.Show($"确定从所有便签中移除标签「#{tagName}」吗？",
                    "删除标签", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (res == MessageBoxResult.Yes)
                {
                    if (string.Equals(_activeTagFilter, tagName, StringComparison.OrdinalIgnoreCase))
                        _activeTagFilter = null;
                    _onDeleteTag(tagName);
                }
            };
            menu.Items.Add(renameItem);
            menu.Items.Add(deleteItem);
            btn.ContextMenu = menu;
        }

        TagTabsPanel.Children.Add(btn);
    }

    private void BuildColorFilters()
    {
        ColorFilterPanel.Children.Clear();

        var clearBtn = new WpfButton
        {
            Content = "全色",
            FontSize = 11.5,
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(0, 0, 6, 0),
            Cursor = System.Windows.Input.Cursors.Hand,
            Background = _activeColorKey == null
                ? (_isDarkMode ? new WpfBrush(WpfColor.FromRgb(51, 59, 74)) : new WpfBrush(WpfColor.FromRgb(226, 232, 240)))
                : System.Windows.Media.Brushes.Transparent,
            Foreground = _isDarkMode
                ? new WpfBrush(WpfColor.FromRgb(218, 226, 238))
                : new WpfBrush(WpfColor.FromRgb(71, 85, 105)),
            BorderThickness = new Thickness(0)
        };
        clearBtn.Click += (_, _) =>
        {
            _activeColorKey = null;
            RefreshList();
        };
        ColorFilterPanel.Children.Add(clearBtn);

        foreach (var theme in NoteThemes.All)
        {
            bool selected = string.Equals(_activeColorKey, theme.Key, StringComparison.OrdinalIgnoreCase);
            var dot = new Border
            {
                Width = selected ? 20 : 16,
                Height = selected ? 20 : 16,
                CornerRadius = new CornerRadius(10),
                Background = theme.BackgroundBrush,
                BorderBrush = selected ? new WpfBrush(WpfColor.FromRgb(30, 41, 59)) : theme.AccentBrush,
                BorderThickness = new Thickness(selected ? 2.2 : 1.5),
                Margin = new Thickness(3, 0, 3, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = $"筛选颜色：{theme.Name}"
            };
            dot.MouseLeftButtonUp += (_, _) =>
            {
                _activeColorKey = selected ? null : theme.Key;
                RefreshList();
            };
            ColorFilterPanel.Children.Add(dot);
        }
    }

    private void RenderCards(List<NoteItem> allNotes)
    {
        NotesWrapPanel.Children.Clear();
        var query = (SearchBox.Text ?? "").Trim();

        IEnumerable<NoteItem> filtered = allNotes;

        if (_activeGroupFilter == "PINNED")
            filtered = filtered.Where(n => n.IsPinned);
        else if (_activeGroupFilter == "TODO")
            filtered = filtered.Where(n => n.HasUnfinishedTodos);
        else if (_activeGroupFilter == "UNGROUPED")
            filtered = filtered.Where(n => string.IsNullOrWhiteSpace(n.Group));
        else if (_activeGroupFilter.StartsWith("GROUP:"))
        {
            var grp = _activeGroupFilter[6..];
            filtered = filtered.Where(n => string.Equals(n.Group, grp, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(_activeTagFilter))
        {
            filtered = filtered.Where(n => n.Tags.Any(t => t.Equals(_activeTagFilter, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrEmpty(_activeColorKey))
        {
            filtered = filtered.Where(n => n.ColorKey.Equals(_activeColorKey, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(n =>
                (n.Title ?? "").Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (n.Content ?? "").Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (n.Group ?? "").Contains(query, StringComparison.OrdinalIgnoreCase) ||
                n.Tags.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase)));
        }

        var ordered = filtered
            .OrderByDescending(n => n.IsPinned)
            .ThenByDescending(n => n.UpdatedAt)
            .ToList();

        if (ordered.Count == 0)
        {
            NotesWrapPanel.Children.Add(new TextBlock
            {
                Text = "没有找到匹配的便签，点击右上角「＋ 新建便签」开始记录吧。",
                FontSize = 13.5,
                Foreground = new WpfBrush(WpfColor.FromRgb(148, 163, 184)),
                Margin = new Thickness(6, 20, 0, 0)
            });
            return;
        }

        foreach (var note in ordered)
        {
            NotesWrapPanel.Children.Add(CreateNoteCard(note));
        }
    }

    private Border CreateNoteCard(NoteItem note)
    {
        var theme = NoteThemes.Get(note.ColorKey, _isDarkMode);

        var card = new Border
        {
            Width = 250,
            Height = 186,
            Margin = new Thickness(0, 0, 14, 14),
            CornerRadius = new CornerRadius(11),
            Background = theme.BackgroundBrush,
            BorderBrush = theme.BorderBrush,
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        card.Effect = new System.Windows.Media.Effects.DropShadowEffect
        {
            BlurRadius = 10,
            ShadowDepth = 2,
            Opacity = 0.09,
            Color = Colors.Black
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });

        // Card header
        var header = new Border
        {
            Background = theme.HeaderBrush,
            CornerRadius = new CornerRadius(10, 10, 0, 0),
            Padding = new Thickness(10, 0, 6, 0)
        };
        var hGrid = new Grid();
        hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleBlock = new TextBlock
        {
            Text = (note.IsPinned ? "📌 " : "") + note.DisplayTitle,
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            Foreground = theme.ForegroundBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var actionPanel = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var orgBtn = CreateCardMiniBtn("🏷", "更改分组与标签", theme);
        orgBtn.Click += (_, e) =>
        {
            e.Handled = true;
            OpenOrganizeDialog(note);
        };

        var pinBtn = CreateCardMiniBtn(note.IsPinned ? "★" : "☆", note.IsPinned ? "取消列表置顶" : "在列表中置顶", theme);
        pinBtn.Click += (_, e) =>
        {
            e.Handled = true;
            _onTogglePin(note);
        };

        var delBtn = CreateCardMiniBtn("🗑", "永久删除便签", theme);
        delBtn.Click += (_, e) =>
        {
            e.Handled = true;
            var res = WpfMessageBox.Show($"确定要永久删除便签「{note.DisplayTitle}」吗？", "删除确认",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (res == MessageBoxResult.Yes)
            {
                _onDeleteNote(note);
            }
        };

        actionPanel.Children.Add(orgBtn);
        actionPanel.Children.Add(pinBtn);
        actionPanel.Children.Add(delBtn);

        Grid.SetColumn(titleBlock, 0);
        Grid.SetColumn(actionPanel, 1);
        hGrid.Children.Add(titleBlock);
        hGrid.Children.Add(actionPanel);
        header.Child = hGrid;

        // Card body preview (strip raw ![图片](...) syntax and show actual thumbnail!)
        var bodyStack = new StackPanel { Margin = new Thickness(10, 8, 10, 4) };
        var rawContent = (note.Content ?? "").Replace("\r\n", "\n");
        var imgMatches = CardImageRegex.Matches(rawContent);
        var cleanText = CardImageRegex.Replace(rawContent, "").Trim();
        cleanText = Regex.Replace(cleanText, @"\n{3,}", "\n\n");

        string? firstImgFullPath = null;
        foreach (Match m in imgMatches)
        {
            var resolved = _resolveImagePath(m.Groups[2].Value.Trim());
            if (!string.IsNullOrWhiteSpace(resolved) && File.Exists(resolved))
            {
                firstImgFullPath = resolved;
                break;
            }
        }

        if (firstImgFullPath != null)
        {
            if (!string.IsNullOrWhiteSpace(cleanText))
            {
                var snippet = cleanText.Length > 48 ? cleanText[..48] + "…" : cleanText;
                bodyStack.Children.Add(new TextBlock
                {
                    Text = snippet,
                    Foreground = theme.ForegroundBrush,
                    FontSize = 11.5,
                    LineHeight = 16,
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 34,
                    Margin = new Thickness(0, 0, 0, 5),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }

            var thumbImg = new System.Windows.Controls.Image
            {
                Height = string.IsNullOrWhiteSpace(cleanText) ? 92 : 60,
                MaxWidth = 224,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left
            };
            AnimatedImageHelper.SetImageSource(thumbImg, firstImgFullPath, decodeHeight: 160);

            var thumbBorder = new Border
            {
                BorderBrush = theme.BorderBrush,
                BorderThickness = new Thickness(1),
                Background = theme.SurfaceBrush,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(2),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                Child = thumbImg
            };
            bodyStack.Children.Add(thumbBorder);
        }
        else
        {
            var previewText = cleanText.Length > 140 ? cleanText[..140] + "…" : cleanText;
            bodyStack.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(previewText) ? "（空便签）" : previewText,
                Foreground = string.IsNullOrWhiteSpace(previewText) ? theme.MutedForegroundBrush : theme.ForegroundBrush,
                FontSize = 12,
                LineHeight = 18,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 82,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }

        if (!string.IsNullOrWhiteSpace(note.Group) || note.Tags.Count > 0)
        {
            var tagWrap = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            if (!string.IsNullOrWhiteSpace(note.Group))
            {
                tagWrap.Children.Add(new Border
                {
                    Background = theme.AccentBrush,
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(0, 0, 4, 2),
                    Child = new TextBlock
                    {
                        Text = "📁 " + note.Group,
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = System.Windows.Media.Brushes.White
                    }
                });
            }
            foreach (var t in note.Tags.Take(4))
            {
                tagWrap.Children.Add(new Border
                {
                    Background = theme.SurfaceBrush,
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(0, 0, 4, 2),
                    Child = new TextBlock { Text = "#" + t, FontSize = 10, Foreground = theme.MutedForegroundBrush }
                });
            }
            bodyStack.Children.Add(tagWrap);
        }

        // Card footer
        var footer = new Grid { Margin = new Thickness(10, 0, 10, 4) };
        var (done, total) = note.TodoProgress;
        var leftInfo = total > 0 ? $"✓ {done}/{total}" : (note.IsOpen ? "桌面已展开" : "已收起");
        footer.Children.Add(new TextBlock
        {
            Text = leftInfo,
            FontSize = 10.5,
            Foreground = theme.MutedForegroundBrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        footer.Children.Add(new TextBlock
        {
            Text = note.UpdatedAt.ToString("MM-dd HH:mm"),
            FontSize = 10.5,
            Foreground = theme.MutedForegroundBrush,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        });

        Grid.SetRow(header, 0);
        Grid.SetRow(bodyStack, 1);
        Grid.SetRow(footer, 2);
        grid.Children.Add(header);
        grid.Children.Add(bodyStack);
        grid.Children.Add(footer);
        card.Child = grid;

        card.MouseLeftButtonUp += (_, _) => _onOpenNote(note);

        var cardMenu = new ContextMenu();
        var openItem = new MenuItem { Header = "打开便签" };
        openItem.Click += (_, _) => _onOpenNote(note);
        var orgItem = new MenuItem { Header = "更改分组与标签…" };
        orgItem.Click += (_, _) => OpenOrganizeDialog(note);
        var saveAsItem = new MenuItem { Header = "另存为…" };
        saveAsItem.Click += (_, _) => Services.DocumentExportService.ShowSaveAsDialog(note, owner: this);
        var pinItem = new MenuItem { Header = note.IsPinned ? "取消置顶" : "置顶便签" };
        pinItem.Click += (_, _) => _onTogglePin(note);
        var delItem = new MenuItem { Header = "永久删除" };
        delItem.Click += (_, _) =>
        {
            var res = WpfMessageBox.Show($"确定要永久删除便签「{note.DisplayTitle}」吗？", "删除确认",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (res == MessageBoxResult.Yes) _onDeleteNote(note);
        };
        cardMenu.Items.Add(openItem);
        cardMenu.Items.Add(orgItem);
        cardMenu.Items.Add(saveAsItem);
        cardMenu.Items.Add(pinItem);
        cardMenu.Items.Add(new Separator());
        cardMenu.Items.Add(delItem);
        card.ContextMenu = cardMenu;

        return card;
    }

    private static WpfButton CreateCardMiniBtn(string text, string tooltip, NoteTheme theme)
    {
        return new WpfButton
        {
            Content = text,
            ToolTip = tooltip,
            Width = 24,
            Height = 24,
            Background = System.Windows.Media.Brushes.Transparent,
            Foreground = theme.ForegroundBrush,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            FontSize = 12
        };
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        RenderCards(_getNotes());
    }

    private void OpenOrganizeDialog(NoteItem note)
    {
        var dlg = new NoteOrganizeDialog(
            noteTitle: note.DisplayTitle,
            currentGroup: note.Group,
            currentTags: note.Tags ?? new List<string>(),
            existingGroups: _getGroups(),
            existingTags: _getTags(),
            isDarkMode: _isDarkMode)
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true)
        {
            _onUpdateNoteOrg(note, dlg.SelectedGroup, dlg.SelectedTags);
        }
    }

    private void ManageGroupTagBtn_Click(object sender, RoutedEventArgs e)
    {
        var mgr = new GroupTagManagerWindow(
            getNotes: _getNotes,
            getGroups: _getGroups,
            onAddGroup: _onAddGroup,
            onRenameGroup: _onRenameGroup,
            onDeleteGroup: _onDeleteGroup,
            onRenameTag: _onRenameTag,
            onDeleteTag: _onDeleteTag,
            isDarkMode: _isDarkMode)
        {
            Owner = this
        };
        mgr.ShowDialog();
        RefreshList();
    }

    private void PromptQuickRename(string title, string prompt, string currentValue, Action<string> onConfirm)
    {
        var dlg = new Window
        {
            Title = title,
            Width = 340,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ShowInTaskbar = false,
            Background = _isDarkMode ? new WpfBrush(WpfColor.FromRgb(26, 29, 36)) : System.Windows.Media.Brushes.White,
            FontFamily = FontFamily
        };

        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(new TextBlock
        {
            Text = prompt,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8),
            Foreground = _isDarkMode ? new WpfBrush(WpfColor.FromRgb(218, 226, 238)) : new WpfBrush(WpfColor.FromRgb(51, 65, 85))
        });

        var input = new System.Windows.Controls.TextBox
        {
            Text = currentValue,
            Height = 32,
            FontSize = 12.5,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(8, 2, 8, 2),
            Background = _isDarkMode ? new WpfBrush(WpfColor.FromRgb(38, 43, 53)) : System.Windows.Media.Brushes.White,
            Foreground = _isDarkMode ? new WpfBrush(WpfColor.FromRgb(234, 238, 245)) : new WpfBrush(WpfColor.FromRgb(30, 41, 59)),
            CaretBrush = _isDarkMode ? new WpfBrush(WpfColor.FromRgb(234, 238, 245)) : new WpfBrush(WpfColor.FromRgb(30, 41, 59)),
            BorderBrush = _isDarkMode ? new WpfBrush(WpfColor.FromRgb(64, 72, 88)) : new WpfBrush(WpfColor.FromRgb(203, 213, 225))
        };
        stack.Children.Add(input);

        var btnRow = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var cancel = new WpfButton { Content = "取消", Width = 68, Height = 28, Margin = new Thickness(0, 0, 8, 0), Cursor = System.Windows.Input.Cursors.Hand };
        var ok = new WpfButton
        {
            Content = "确定",
            Width = 72,
            Height = 28,
            Background = new WpfBrush(WpfColor.FromRgb(59, 102, 245)),
            Foreground = System.Windows.Media.Brushes.White,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand
        };

        void Submit()
        {
            var val = (input.Text ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(val) && !string.Equals(val, currentValue, StringComparison.Ordinal))
            {
                onConfirm(val);
            }
            dlg.Close();
        }

        cancel.Click += (_, _) => dlg.Close();
        ok.Click += (_, _) => Submit();
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Submit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { dlg.Close(); e.Handled = true; }
        };

        btnRow.Children.Add(cancel);
        btnRow.Children.Add(ok);
        stack.Children.Add(btnRow);
        dlg.Content = stack;
        dlg.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        dlg.ShowDialog();
    }

    private void NewNoteBtn_Click(object sender, RoutedEventArgs e) => _onNewNote();
    private void OpenDocBtn_Click(object sender, RoutedEventArgs e) => _onOpenDocumentDialog();

    private void Window_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            var files = e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[];
            if (files != null && files.Any(Services.DocumentImportService.IsSupportedDocumentExtension))
            {
                e.Effects = System.Windows.DragDropEffects.Copy;
                e.Handled = true;
                return;
            }
        }
        e.Effects = System.Windows.DragDropEffects.None;
    }

    private void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            var files = e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[];
            if (files != null)
            {
                var docs = files.Where(Services.DocumentImportService.IsSupportedDocumentExtension).ToList();
                if (docs.Count > 0)
                {
                    _onOpenDocuments(docs);
                    e.Handled = true;
                }
            }
        }
    }
    private void DarkModeBtn_Click(object sender, RoutedEventArgs e) => _onToggleDarkMode();
    private void ShowAllBtn_Click(object sender, RoutedEventArgs e) => _onShowAll();
    private void HideAllBtn_Click(object sender, RoutedEventArgs e) => _onHideAll();
    private void OpenFolderBtn_Click(object sender, RoutedEventArgs e) => _onOpenDataFolder();
    private void UpdateBtn_Click(object sender, RoutedEventArgs e) => _onCheckUpdate();

    public void SetUpdateCheckingState(bool checking)
    {
        UpdateBtn.IsEnabled = !checking;
        UpdateBtn.Content = checking ? "检查中…" : "🔄 更新";
    }

    private void ExportAllBtn_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "选择导出全部 Markdown 便签的目标文件夹"
        };
        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            int count = _onExportAll(dialog.SelectedPath);
            WpfMessageBox.Show($"已成功导出 {count} 个 Markdown 文件到：\n{dialog.SelectedPath}",
                "导出成功", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void ExportZipBtn_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出 StickyNotes Pro 完整备份包",
            Filter = "ZIP 备份包 (*.zip)|*.zip",
            FileName = $"StickyNotesPro_backup_{DateTime.Now:yyyyMMdd_HHmmss}.zip"
        };
        if (dialog.ShowDialog() == true)
        {
            _onExportBackupZip(dialog.FileName);
        }
    }

    private void ImportZipBtn_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择要导入的 StickyNotes Pro 备份包",
            Filter = "ZIP 备份包 (*.zip)|*.zip",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() == true)
        {
            _onImportBackupZip(dialog.FileName);
        }
    }
}

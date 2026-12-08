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
    private Action _onNewNote = () => { };
    private Action<NoteItem> _onOpenNote = _ => { };
    private Action<NoteItem> _onTogglePin = _ => { };
    private Action<NoteItem> _onDeleteNote = _ => { };
    private Action _onShowAll = () => { };
    private Action _onHideAll = () => { };
    private Action _onOpenDataFolder = () => { };
    private Func<string, int> _onExportAll = _ => 0;
    private Action _onToggleDarkMode = () => { };
    private Action _onCheckUpdate = () => { };
    private Func<string, string> _resolveImagePath = p => p;

    private string _activeCategory = "ALL"; // ALL, PINNED, TODO, or TAG:<name>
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
        Action onNewNote,
        Action<NoteItem> onOpenNote,
        Action<NoteItem> onTogglePin,
        Action<NoteItem> onDeleteNote,
        Action onShowAll,
        Action onHideAll,
        Action onOpenDataFolder,
        Func<string, int> onExportAll,
        Action onToggleDarkMode,
        Action onCheckUpdate,
        Func<string, string> resolveImagePath,
        bool isDarkMode)
    {
        _getNotes = getNotes;
        _onNewNote = onNewNote;
        _onOpenNote = onOpenNote;
        _onTogglePin = onTogglePin;
        _onDeleteNote = onDeleteNote;
        _onShowAll = onShowAll;
        _onHideAll = onHideAll;
        _onOpenDataFolder = onOpenDataFolder;
        _onExportAll = onExportAll;
        _onToggleDarkMode = onToggleDarkMode;
        _onCheckUpdate = onCheckUpdate;
        _resolveImagePath = resolveImagePath;
        _isDarkMode = isDarkMode;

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
            foreach (var btn in new[] { DarkModeBtn, ShowAllBtn, HideAllBtn, ExportAllBtn, OpenFolderBtn, UpdateBtn })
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
            foreach (var btn in new[] { DarkModeBtn, ShowAllBtn, HideAllBtn, ExportAllBtn, OpenFolderBtn, UpdateBtn })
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
        FilterTabsPanel.Children.Clear();

        AddFilterChip("全部", "ALL", allNotes.Count);
        AddFilterChip("📌 已置顶", "PINNED", allNotes.Count(n => n.IsPinned));
        AddFilterChip("☑ 待办未完", "TODO", allNotes.Count(n => n.HasUnfinishedTodos));

        var allTags = allNotes
            .SelectMany(n => n.Tags ?? new List<string>())
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Take(10);

        foreach (var group in allTags)
        {
            AddFilterChip("#" + group.Key, "TAG:" + group.Key, group.Count());
        }
    }

    private void AddFilterChip(string label, string key, int count)
    {
        bool active = string.Equals(_activeCategory, key, StringComparison.OrdinalIgnoreCase);
        var btn = new WpfButton
        {
            Content = $"{label} ({count})",
            Margin = new Thickness(0, 2, 6, 2),
            Padding = new Thickness(10, 4, 10, 4),
            FontSize = 12,
            Cursor = System.Windows.Input.Cursors.Hand,
            BorderThickness = new Thickness(1),
            Background = active
                ? new WpfBrush(WpfColor.FromRgb(59, 102, 245))
                : (_isDarkMode ? new WpfBrush(WpfColor.FromRgb(38, 43, 53)) : System.Windows.Media.Brushes.White),
            Foreground = active
                ? System.Windows.Media.Brushes.White
                : (_isDarkMode ? new WpfBrush(WpfColor.FromRgb(218, 226, 238)) : new WpfBrush(WpfColor.FromRgb(51, 65, 85))),
            BorderBrush = active
                ? new WpfBrush(WpfColor.FromRgb(59, 102, 245))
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

        btn.Click += (_, _) =>
        {
            _activeCategory = key;
            RefreshList();
        };
        FilterTabsPanel.Children.Add(btn);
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

        if (_activeCategory == "PINNED")
            filtered = filtered.Where(n => n.IsPinned);
        else if (_activeCategory == "TODO")
            filtered = filtered.Where(n => n.HasUnfinishedTodos);
        else if (_activeCategory.StartsWith("TAG:"))
        {
            var tag = _activeCategory[4..];
            filtered = filtered.Where(n => n.Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase)));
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

        if (note.Tags.Count > 0)
        {
            var tagWrap = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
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

    private void NewNoteBtn_Click(object sender, RoutedEventArgs e) => _onNewNote();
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
}

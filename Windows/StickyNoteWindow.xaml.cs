using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StickyNotesPro.Controls;
using StickyNotesPro.Models;
using StickyNotesPro.Services;
using WpfButton = System.Windows.Controls.Button;
using WpfClipboard = System.Windows.Clipboard;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDragDropEffects = System.Windows.DragDropEffects;
using WpfDragEventArgs = System.Windows.DragEventArgs;
using WpfImage = System.Windows.Controls.Image;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace StickyNotesPro.Windows;

public partial class StickyNoteWindow : Window
{
    private static readonly Regex MarkdownImageRegex = new(@"!\[([^\]]*)\]\(([^)]+)\)", RegexOptions.Compiled);

    public NoteItem Note { get; }

    private readonly NoteStorageService _storage;
    private readonly Func<List<string>> _getGroups;
    private readonly Func<List<string>> _getTags;
    private readonly Action<NoteItem, string, List<string>> _onUpdateOrg;
    private readonly Action<IEnumerable<string>> _onOpenDocuments;
    private readonly Action<NoteItem> _onChanged;
    private readonly Action _onNewNote;
    private readonly Action<NoteItem> _onHidden;
    private readonly Action _onToggleGlobalDarkMode;
    private readonly DispatcherTimer _saveTimer;
    private bool _initializing = true;
    private bool _syncingEditor = false;
    private bool _globalDarkMode = false;
    private double _expandedHeight = 360;

    public StickyNoteWindow(
        NoteItem note,
        NoteStorageService storage,
        bool globalDarkMode,
        Func<List<string>> getGroups,
        Func<List<string>> getTags,
        Action<NoteItem, string, List<string>> onUpdateOrg,
        Action<IEnumerable<string>> onOpenDocuments,
        Action<NoteItem> onChanged,
        Action onNewNote,
        Action<NoteItem> onHidden,
        Action onToggleGlobalDarkMode)
    {
        InitializeComponent();
        Note = note;
        _storage = storage;
        _globalDarkMode = globalDarkMode;
        _getGroups = getGroups;
        _getTags = getTags;
        _onUpdateOrg = onUpdateOrg;
        _onOpenDocuments = onOpenDocuments;
        _onChanged = onChanged;
        _onNewNote = onNewNote;
        _onHidden = onHidden;
        _onToggleGlobalDarkMode = onToggleGlobalDarkMode;

        if (!string.IsNullOrWhiteSpace(Note.Title) && !Note.IsCustomTitle)
        {
            Note.IsCustomTitle = true;
        }

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            Note.UpdatedAt = DateTime.Now;
            _onChanged(Note);
        };

        BuildColorPalette();
        LoadFromNote();

        // Intercept paste on RichTextBox so images embed inline & text pastes cleanly without foreign formatting
        System.Windows.DataObject.AddPastingHandler(EditorBox, EditorBox_OnPaste);

        LocationChanged += (_, _) => SaveBounds();
        SizeChanged += (_, _) => SaveBounds();
        PreviewKeyDown += StickyNoteWindow_PreviewKeyDown;

        _initializing = false;
    }

    public void SetDarkMode(bool isDark)
    {
        _globalDarkMode = isDark;
        ApplyTheme();
        if (Note.IsPreviewMode)
            RenderMarkdown();
        else
            LoadMarkdownIntoRichEditor(Note.Content);
        RenderTags();
    }

    private NoteTheme CurrentTheme => NoteThemes.Get(Note.ColorKey, _globalDarkMode);

    private void LoadFromNote()
    {
        Width = Math.Max(260, Note.Width);
        _expandedHeight = Math.Max(180, Note.Height);
        Height = Note.IsRolledUp ? 58 : _expandedHeight;

        if (!double.IsNaN(Note.Left) && !double.IsNaN(Note.Top))
        {
            var maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 80;
            var maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 60;
            Left = Math.Clamp(Note.Left, SystemParameters.VirtualScreenLeft, maxLeft);
            Top = Math.Clamp(Note.Top, SystemParameters.VirtualScreenTop, maxTop);
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        TitleDisplay.Text = Note.DisplayTitle;
        TitleBox.Text = Note.Title;
        Topmost = Note.IsTopmost;
        Opacity = Math.Clamp(Note.Opacity, 0.35, 1.0);
        OpacitySlider.Value = Opacity;
        OpacityLabel.Text = $"{(int)Math.Round(Opacity * 100)}%";

        ApplyTheme();
        LoadMarkdownIntoRichEditor(Note.Content);
        ApplyPinState();
        ApplyModeState();
        ApplyRolledState();
        RenderTags();
        UpdateStatusText();
    }

    public void RefreshExternalChanges()
    {
        _initializing = true;
        TitleDisplay.Text = Note.DisplayTitle;
        TitleBox.Text = Note.Title;
        Topmost = Note.IsTopmost;
        ApplyTheme();
        LoadMarkdownIntoRichEditor(Note.Content);
        ApplyPinState();
        RenderTags();
        if (Note.IsPreviewMode) RenderMarkdown();
        UpdateStatusText();
        _initializing = false;
    }

    // ==================== RichTextBox <-> Markdown Bidirectional Engine ====================

    private void LoadMarkdownIntoRichEditor(string? content)
    {
        _syncingEditor = true;
        try
        {
            var doc = new FlowDocument
            {
                PagePadding = new Thickness(2),
                FontFamily = EditorBox.FontFamily,
                FontSize = EditorBox.FontSize,
                Foreground = CurrentTheme.ForegroundBrush
            };

            var normalized = (content ?? "").Replace("\r\n", "\n");
            var lines = normalized.Split('\n');

            foreach (var line in lines)
            {
                var para = new Paragraph
                {
                    Margin = new Thickness(0, 1.5, 0, 1.5),
                    LineHeight = 21
                };

                int lastIdx = 0;
                foreach (Match m in MarkdownImageRegex.Matches(line))
                {
                    if (m.Index > lastIdx)
                    {
                        para.Inlines.Add(new Run(line[lastIdx..m.Index]));
                    }

                    string relPath = m.Groups[2].Value.Trim();
                    para.Inlines.Add(CreateEmbeddedImageContainer(relPath));
                    lastIdx = m.Index + m.Length;
                }

                if (lastIdx < line.Length)
                {
                    para.Inlines.Add(new Run(line[lastIdx..]));
                }

                doc.Blocks.Add(para);
            }

            if (doc.Blocks.Count == 0)
            {
                doc.Blocks.Add(new Paragraph { Margin = new Thickness(0, 1.5, 0, 1.5), LineHeight = 21 });
            }

            EditorBox.Document = doc;
        }
        finally
        {
            _syncingEditor = false;
        }
    }

    private string SerializeRichEditorToMarkdown()
    {
        var lines = new List<string>();
        foreach (var block in EditorBox.Document.Blocks)
        {
            if (block is Paragraph p)
            {
                var sb = new StringBuilder();
                foreach (var inline in p.Inlines)
                {
                    if (inline is Run r)
                    {
                        sb.Append(r.Text);
                    }
                    else if (inline is LineBreak)
                    {
                        sb.Append('\n');
                    }
                    else if (inline is InlineUIContainer container && container.Tag is string relPath)
                    {
                        sb.Append($"![图片]({relPath})");
                    }
                }
                lines.Add(sb.ToString());
            }
        }
        return string.Join(Environment.NewLine, lines);
    }

    private InlineUIContainer CreateEmbeddedImageContainer(string relativePath)
    {
        var theme = CurrentTheme;
        var fullPath = _storage.ResolveImagePath(relativePath);

        UIElement visual;
        if (!string.IsNullOrWhiteSpace(fullPath) && File.Exists(fullPath))
        {
            try
            {
                var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };

                var img = new WpfImage
                {
                    MaxWidth = 290,
                    MaxHeight = 240,
                    Stretch = Stretch.Uniform,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = "双击图片或点击右上角 🔍 打开内置看图/编辑器"
                };
                AnimatedImageHelper.SetImageSource(img, fullPath);

                var border = new Border
                {
                    BorderBrush = theme.BorderBrush,
                    BorderThickness = new Thickness(1),
                    Background = theme.SurfaceBrush,
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(3),
                    Child = img
                };
                // Use PreviewMouseLeftButtonDown so RichTextBox selection doesn't swallow double-click
                border.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    if (e.ClickCount >= 2)
                    {
                        OpenImageViewer(fullPath);
                        e.Handled = true;
                    }
                };

                var overlayPanel = new StackPanel
                {
                    Orientation = System.Windows.Controls.Orientation.Horizontal,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 6, 6, 0)
                };

                var viewBtn = new WpfButton
                {
                    Content = "🔍",
                    Width = 22,
                    Height = 20,
                    FontSize = 10,
                    Foreground = System.Windows.Media.Brushes.White,
                    Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(190, 20, 24, 30)),
                    BorderThickness = new Thickness(0),
                    Margin = new Thickness(0, 0, 4, 0),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = "打开内置看图/编辑器（缩放 / 旋转 / 翻转 / 框选裁剪）"
                };
                viewBtn.Click += (_, e) =>
                {
                    e.Handled = true;
                    OpenImageViewer(fullPath);
                };

                var delBtn = new WpfButton
                {
                    Content = "✕",
                    Width = 20,
                    Height = 20,
                    FontSize = 10.5,
                    Foreground = System.Windows.Media.Brushes.White,
                    Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(190, 20, 24, 30)),
                    BorderThickness = new Thickness(0),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = "删除此图片"
                };

                overlayPanel.Children.Add(viewBtn);
                overlayPanel.Children.Add(delBtn);

                grid.Children.Add(border);
                grid.Children.Add(overlayPanel);

                var container = new InlineUIContainer(grid)
                {
                    Tag = relativePath,
                    BaselineAlignment = BaselineAlignment.Bottom
                };

                delBtn.Click += (_, e) =>
                {
                    e.Handled = true;
                    if (container.Parent is Paragraph parentPara)
                    {
                        parentPara.Inlines.Remove(container);
                        SyncFromEditor();
                    }
                };

                return container;
            }
            catch { }
        }

        visual = new Border
        {
            Background = theme.SurfaceBrush,
            BorderBrush = theme.BorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 3, 0, 3),
            Child = new TextBlock
            {
                Text = $"🖼 图片未找到：{Path.GetFileName(fullPath)}",
                Foreground = theme.MutedForegroundBrush,
                FontSize = 12
            }
        };

        return new InlineUIContainer(visual)
        {
            Tag = relativePath,
            BaselineAlignment = BaselineAlignment.Bottom
        };
    }

    private void SyncFromEditor()
    {
        if (_initializing || _syncingEditor) return;
        Note.Content = SerializeRichEditorToMarkdown();

        if (!Note.IsCustomTitle)
        {
            var autoTitle = NoteItem.SummarizeTitleFromContent(Note.Content);
            Note.Title = autoTitle == "新便签" ? "" : autoTitle;
            TitleDisplay.Text = Note.DisplayTitle;
        }

        UpdateStatusText();
        TriggerSave();
    }

    // ==================== Theme & UI State ====================

    private void BuildColorPalette()
    {
        ColorPalettePanel.Children.Clear();
        foreach (var theme in NoteThemes.All)
        {
            var btn = new WpfButton
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(3, 0, 3, 0),
                ToolTip = theme.Name,
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = theme.Key,
                BorderThickness = new Thickness(2),
                BorderBrush = theme.AccentBrush,
                Background = theme.BackgroundBrush
            };
            var template = new ControlTemplate(typeof(WpfButton));
            var ellipse = new FrameworkElementFactory(typeof(Border));
            ellipse.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            ellipse.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            ellipse.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            ellipse.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            template.VisualTree = ellipse;
            btn.Template = template;

            btn.Click += (_, _) =>
            {
                Note.ColorKey = theme.Key;
                ApplyTheme();
                if (Note.IsPreviewMode)
                    RenderMarkdown();
                else
                    LoadMarkdownIntoRichEditor(Note.Content);
                RenderTags();
                TriggerSave();
                ColorPopup.IsOpen = false;
            };
            ColorPalettePanel.Children.Add(btn);
        }
    }

    private void ApplyTheme()
    {
        var theme = CurrentTheme;
        CardBorder.Background = theme.BackgroundBrush;
        CardBorder.BorderBrush = theme.BorderBrush;
        HeaderBorder.Background = theme.HeaderBrush;
        FooterBorder.Background = theme.HeaderBrush;

        TitleDisplay.Foreground = theme.ForegroundBrush;
        TitleBox.Background = theme.SurfaceBrush;
        TitleBox.BorderBrush = theme.AccentBrush;
        TitleBox.Foreground = theme.ForegroundBrush;
        TitleBox.CaretBrush = theme.ForegroundBrush;

        EditorBox.Foreground = theme.ForegroundBrush;
        EditorBox.CaretBrush = theme.ForegroundBrush;
        if (EditorBox.Document != null)
        {
            EditorBox.Document.Foreground = theme.ForegroundBrush;
        }
        StatusText.Foreground = theme.MutedForegroundBrush;

        ToggleDarkModePopupBtn.Content = _globalDarkMode ? "☀ 切换为日间模式" : "🌙 开启全局夜间模式";

        foreach (var btn in new[] { EditTitleBtn, PinBtn, ModeBtn, OpacityBtn, ColorBtn, RollBtn, NewBtn, CloseBtn,
                                    InsertTodoBtn, InsertHighlightBtn, InsertBoldBtn, InsertHeadingBtn, InsertCodeBtn, InsertImageBtn, TagEditBtn, SaveAsBtn })
        {
            btn.Foreground = theme.ForegroundBrush;
        }
        ApplyPinState();
    }

    private void ApplyPinState()
    {
        var theme = CurrentTheme;
        Topmost = Note.IsTopmost;
        PinBtn.Background = Note.IsTopmost ? theme.AccentBrush : System.Windows.Media.Brushes.Transparent;
        PinBtn.Foreground = Note.IsTopmost ? System.Windows.Media.Brushes.White : theme.ForegroundBrush;
        PinBtn.ToolTip = Note.IsTopmost ? "已置顶（点击取消置顶）" : "窗口置顶（总在最前）";
    }

    private void ApplyModeState()
    {
        if (Note.IsPreviewMode)
        {
            EditorBox.Visibility = Visibility.Collapsed;
            PreviewScroll.Visibility = Visibility.Visible;
            ModeBtn.Content = "✏";
            ModeBtn.ToolTip = "切换到编辑模式 (Ctrl+E)";
            InsertTodoBtn.Visibility = Visibility.Collapsed;
            InsertHighlightBtn.Visibility = Visibility.Collapsed;
            InsertBoldBtn.Visibility = Visibility.Collapsed;
            InsertHeadingBtn.Visibility = Visibility.Collapsed;
            InsertCodeBtn.Visibility = Visibility.Collapsed;
            RenderMarkdown();
        }
        else
        {
            PreviewScroll.Visibility = Visibility.Collapsed;
            EditorBox.Visibility = Visibility.Visible;
            ModeBtn.Content = "👁";
            ModeBtn.ToolTip = "切换到 Markdown 预览模式 (Ctrl+E)";
            InsertTodoBtn.Visibility = Visibility.Visible;
            InsertHighlightBtn.Visibility = Visibility.Visible;
            InsertBoldBtn.Visibility = Visibility.Visible;
            InsertHeadingBtn.Visibility = Visibility.Visible;
            InsertCodeBtn.Visibility = Visibility.Visible;
            LoadMarkdownIntoRichEditor(Note.Content);
        }
    }

    private void ApplyRolledState()
    {
        if (Note.IsRolledUp)
        {
            BodyPanel.Visibility = Visibility.Collapsed;
            FooterBorder.Visibility = Visibility.Collapsed;
            BodyRow.Height = new GridLength(0);
            FooterRow.Height = new GridLength(0);
            HeaderBorder.CornerRadius = new CornerRadius(11);
            Height = 58;
            RollBtn.Content = "▾";
            RollBtn.ToolTip = "展开便签";
        }
        else
        {
            BodyPanel.Visibility = Visibility.Visible;
            FooterBorder.Visibility = Visibility.Visible;
            BodyRow.Height = new GridLength(1, GridUnitType.Star);
            FooterRow.Height = new GridLength(30);
            HeaderBorder.CornerRadius = new CornerRadius(11, 11, 0, 0);
            Height = Math.Max(180, _expandedHeight);
            RollBtn.Content = "▴";
            RollBtn.ToolTip = "折叠为标题栏";
        }
    }

    private void OpenImageViewer(string fullPath)
    {
        var viewer = new ImageViewerWindow(fullPath, onSaved: () =>
        {
            Dispatcher.Invoke(() =>
            {
                if (Note.IsPreviewMode)
                    RenderMarkdown();
                else
                    LoadMarkdownIntoRichEditor(Note.Content);
            });
        });
        viewer.Owner = this;
        viewer.Show();
    }

    private void RenderMarkdown()
    {
        var theme = CurrentTheme;
        PreviewHost.Content = MarkdownRenderer.Render(
            Note.Content,
            theme,
            (lineIndex, isChecked) =>
            {
                Note.Content = MarkdownRenderer.ToggleTodoLine(Note.Content, lineIndex, isChecked);
                RenderMarkdown();
                UpdateStatusText();
                TriggerSave();
            },
            _storage.ResolveImagePath,
            OpenImageViewer);
    }

    private void RenderTags()
    {
        TagBar.Children.Clear();
        bool hasGroup = !string.IsNullOrWhiteSpace(Note.Group);
        bool hasTags = Note.Tags != null && Note.Tags.Count > 0;
        if (!hasGroup && !hasTags)
        {
            TagBar.Visibility = Visibility.Collapsed;
            return;
        }

        var theme = CurrentTheme;
        TagBar.Visibility = Visibility.Visible;

        if (hasGroup)
        {
            var groupPill = new Border
            {
                Background = theme.AccentBrush,
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 1.5, 8, 1.5),
                Margin = new Thickness(0, 0, 5, 4),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "点击更改分组与标签",
                Child = new TextBlock
                {
                    Text = "📁 " + Note.Group,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = System.Windows.Media.Brushes.White
                }
            };
            groupPill.MouseLeftButtonUp += (_, _) => OpenOrganizeDialog();
            TagBar.Children.Add(groupPill);
        }

        if (hasTags)
        {
            foreach (var tag in Note.Tags!)
            {
                var pill = new Border
                {
                    Background = theme.SurfaceBrush,
                    BorderBrush = theme.BorderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(7, 1.5, 7, 1.5),
                    Margin = new Thickness(0, 0, 5, 4),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = "点击更改分组与标签",
                    Child = new TextBlock
                    {
                        Text = "#" + tag,
                        FontSize = 10.5,
                        Foreground = theme.MutedForegroundBrush
                    }
                };
                pill.MouseLeftButtonUp += (_, _) => OpenOrganizeDialog();
                TagBar.Children.Add(pill);
            }
        }
    }

    private void UpdateStatusText()
    {
        var (done, total) = Note.TodoProgress;
        var textOnly = MarkdownImageRegex.Replace(Note.Content ?? "", "");
        int imgCount = MarkdownImageRegex.Matches(Note.Content ?? "").Count;
        int chars = textOnly.Trim().Length;

        var parts = new List<string>();
        if (total > 0) parts.Add($"✓ {done}/{total}");
        if (imgCount > 0) parts.Add($"🖼 {imgCount}");
        parts.Add($"{chars}字");
        StatusText.Text = string.Join(" · ", parts);
    }

    private void SaveBounds()
    {
        if (_initializing) return;
        Note.Left = Left;
        Note.Top = Top;
        Note.Width = ActualWidth > 0 ? ActualWidth : Width;
        if (!Note.IsRolledUp && ActualHeight > 80)
        {
            _expandedHeight = ActualHeight;
            Note.Height = ActualHeight;
        }
        TriggerSave();
    }

    private void TriggerSave()
    {
        if (_initializing) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    // ==================== Title Editing ====================

    private void BeginTitleEdit()
    {
        TitleBox.Text = Note.IsCustomTitle ? Note.Title : Note.DisplayTitle;
        TitleDisplay.Visibility = Visibility.Collapsed;
        TitleBox.Visibility = Visibility.Visible;
        TitleBox.Focus();
        TitleBox.SelectAll();
    }

    private void CommitTitleEdit(bool save)
    {
        if (TitleBox.Visibility != Visibility.Visible) return;

        if (save)
        {
            var entered = (TitleBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(entered))
            {
                Note.IsCustomTitle = false;
                Note.Title = NoteItem.SummarizeTitleFromContent(Note.Content);
            }
            else
            {
                Note.IsCustomTitle = true;
                Note.Title = entered;
            }
            TitleDisplay.Text = Note.DisplayTitle;
            TriggerSave();
        }

        TitleBox.Visibility = Visibility.Collapsed;
        TitleDisplay.Visibility = Visibility.Visible;
    }

    private void EditTitleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (TitleBox.Visibility == Visibility.Visible)
            CommitTitleEdit(save: true);
        else
            BeginTitleEdit();
    }

    private void TitleBox_KeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitTitleEdit(save: true);
            if (!Note.IsPreviewMode) EditorBox.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CommitTitleEdit(save: false);
            e.Handled = true;
        }
    }

    private void TitleBox_LostFocus(object sender, RoutedEventArgs e) => CommitTitleEdit(save: true);

    // ==================== Keyboard, Paste & Editor Interactions ====================

    private void StickyNoteWindow_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.E)
        {
            Note.IsPreviewMode = !Note.IsPreviewMode;
            ApplyModeState();
            if (!Note.IsPreviewMode) EditorBox.Focus();
            TriggerSave();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.H && !Note.IsPreviewMode)
        {
            WrapSelection("==", "==", "高亮内容");
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.V)
        {
            if (TitleBox.Visibility != Visibility.Visible && TryPasteImageFromClipboard())
            {
                e.Handled = true;
            }
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
        {
            SaveAsCurrentNote();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S)
        {
            _saveTimer.Stop();
            Note.UpdatedAt = DateTime.Now;
            _onChanged(Note);
            e.Handled = true;
        }
    }

    private void EditorBox_OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        // Priority 1: paste image inline right at caret
        if (TryPasteImageFromClipboard())
        {
            e.CancelCommand();
            return;
        }

        // Priority 2: paste plain text cleanly without external fonts/colors
        if (WpfClipboard.ContainsText())
        {
            e.CancelCommand();
            var text = WpfClipboard.GetText();
            InsertTextAtCaret(text);
        }
    }

    private void EditorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SyncFromEditor();
    }

    private void EditorBox_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        // Smart Enter for todo & bullet lists
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            var para = EditorBox.CaretPosition.Paragraph;
            if (para != null)
            {
                var line = new TextRange(para.ContentStart, para.ContentEnd).Text.TrimEnd('\r', '\n');
                var todoMatch = Regex.Match(line, @"^(\s*[-*]\s+)\[[ xX]\]\s*(.*)$");
                if (todoMatch.Success)
                {
                    if (string.IsNullOrWhiteSpace(todoMatch.Groups[2].Value))
                    {
                        new TextRange(para.ContentStart, para.ContentEnd).Text = "";
                        e.Handled = true;
                        return;
                    }
                    var newPara = new Paragraph(new Run(todoMatch.Groups[1].Value + "[ ] "))
                    {
                        Margin = new Thickness(0, 1.5, 0, 1.5),
                        LineHeight = 21
                    };
                    EditorBox.Document.Blocks.InsertAfter(para, newPara);
                    EditorBox.CaretPosition = newPara.ContentEnd;
                    e.Handled = true;
                    return;
                }

                var bulletMatch = Regex.Match(line, @"^(\s*[-*+]\s+)(.*)$");
                if (bulletMatch.Success && !string.IsNullOrWhiteSpace(bulletMatch.Groups[2].Value))
                {
                    var newPara = new Paragraph(new Run(bulletMatch.Groups[1].Value))
                    {
                        Margin = new Thickness(0, 1.5, 0, 1.5),
                        LineHeight = 21
                    };
                    EditorBox.Document.Blocks.InsertAfter(para, newPara);
                    EditorBox.CaretPosition = newPara.ContentEnd;
                    e.Handled = true;
                }
            }
        }
    }

    private void InsertTextAtCaret(string text)
    {
        EditorBox.Focus();
        EditorBox.Selection.Text = text;
        EditorBox.CaretPosition = EditorBox.Selection.End;
    }

    private void WrapSelection(string prefix, string suffix, string placeholder)
    {
        EditorBox.Focus();
        string selected = !EditorBox.Selection.IsEmpty ? EditorBox.Selection.Text : placeholder;
        EditorBox.Selection.Text = prefix + selected + suffix;
        EditorBox.CaretPosition = EditorBox.Selection.End;
    }

    // ==================== Window Chrome & Buttons ====================

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (TitleBox.Visibility == Visibility.Visible) return;

        if (e.ClickCount == 2)
        {
            Note.IsRolledUp = !Note.IsRolledUp;
            ApplyRolledState();
            TriggerSave();
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
            SnapToScreenEdges();
        }
    }

    private void SnapToScreenEdges()
    {
        const double snapThreshold = 18;
        var workArea = SystemParameters.WorkArea;
        if (Math.Abs(Left - workArea.Left) < snapThreshold) Left = workArea.Left;
        else if (Math.Abs((Left + ActualWidth) - workArea.Right) < snapThreshold) Left = workArea.Right - ActualWidth;

        if (Math.Abs(Top - workArea.Top) < snapThreshold) Top = workArea.Top;
        else if (Math.Abs((Top + ActualHeight) - workArea.Bottom) < snapThreshold) Top = workArea.Bottom - ActualHeight;
    }

    private void PinBtn_Click(object sender, RoutedEventArgs e)
    {
        Note.IsTopmost = !Note.IsTopmost;
        ApplyPinState();
        TriggerSave();
    }

    private void ModeBtn_Click(object sender, RoutedEventArgs e)
    {
        Note.IsPreviewMode = !Note.IsPreviewMode;
        ApplyModeState();
        if (!Note.IsPreviewMode) EditorBox.Focus();
        TriggerSave();
    }

    private void OpacityBtn_Click(object sender, RoutedEventArgs e) => OpacityPopup.IsOpen = !OpacityPopup.IsOpen;

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        Note.Opacity = Math.Clamp(e.NewValue, 0.35, 1.0);
        Opacity = Note.Opacity;
        OpacityLabel.Text = $"{(int)Math.Round(Note.Opacity * 100)}%";
        TriggerSave();
    }

    private void ColorBtn_Click(object sender, RoutedEventArgs e) => ColorPopup.IsOpen = !ColorPopup.IsOpen;

    private void ToggleDarkModePopupBtn_Click(object sender, RoutedEventArgs e)
    {
        ColorPopup.IsOpen = false;
        _onToggleGlobalDarkMode();
    }

    private void RollBtn_Click(object sender, RoutedEventArgs e)
    {
        Note.IsRolledUp = !Note.IsRolledUp;
        ApplyRolledState();
        TriggerSave();
    }

    private void NewBtn_Click(object sender, RoutedEventArgs e) => _onNewNote();

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        _saveTimer.Stop();
        Note.IsOpen = false;
        _onHidden(Note);
        Hide();
    }

    private void PreviewScroll_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        Note.IsPreviewMode = false;
        ApplyModeState();
        EditorBox.Focus();
        EditorBox.CaretPosition = EditorBox.Document.ContentEnd;
    }

    private void InsertTodoBtn_Click(object sender, RoutedEventArgs e)
    {
        EditorBox.Focus();
        var para = EditorBox.CaretPosition.Paragraph;
        bool atStart = para != null && string.IsNullOrEmpty(new TextRange(para.ContentStart, EditorBox.CaretPosition).Text);
        InsertTextAtCaret(atStart ? "- [ ] " : Environment.NewLine + "- [ ] ");
    }

    private void InsertHighlightBtn_Click(object sender, RoutedEventArgs e) => WrapSelection("==", "==", "高亮内容");
    private void InsertBoldBtn_Click(object sender, RoutedEventArgs e) => WrapSelection("**", "**", "加粗文字");

    private void InsertHeadingBtn_Click(object sender, RoutedEventArgs e)
    {
        EditorBox.Focus();
        var para = EditorBox.CaretPosition.Paragraph;
        bool atStart = para != null && string.IsNullOrEmpty(new TextRange(para.ContentStart, EditorBox.CaretPosition).Text);
        InsertTextAtCaret(atStart ? "## " : Environment.NewLine + "## ");
    }

    private void InsertCodeBtn_Click(object sender, RoutedEventArgs e) => WrapSelection("```\n", "\n```", "代码内容");

    private void InsertImageBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择要插入的图片",
            Filter = "图片文件|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp|所有文件|*.*",
            Multiselect = true
        };
        if (dlg.ShowDialog() == true)
        {
            InsertImageFiles(dlg.FileNames);
        }
    }

    // ==================== Image Paste & Drag-Drop ====================

    private bool TryPasteImageFromClipboard()
    {
        try
        {
            // 1. Copied image/GIF files from Explorer or chat apps FIRST (preserves GIF animation!)
            if (WpfClipboard.ContainsFileDropList())
            {
                var files = WpfClipboard.GetFileDropList()
                    .Cast<string>()
                    .Where(NoteStorageService.IsSupportedImageExtension)
                    .ToList();
                if (files.Count > 0)
                {
                    InsertImageFiles(files);
                    return true;
                }
            }

            // 2. Native GIF stream on clipboard
            if (WpfClipboard.ContainsData("GIF"))
            {
                if (WpfClipboard.GetData("GIF") is MemoryStream gifStream && gifStream.Length > 0)
                {
                    gifStream.Position = 0;
                    var relPath = _storage.SaveRawStream(gifStream, ".gif");
                    InsertImagesAtCaret(new[] { relPath });
                    return true;
                }
            }

            // 3. Native PNG stream on clipboard
            if (WpfClipboard.ContainsData("PNG"))
            {
                if (WpfClipboard.GetData("PNG") is MemoryStream pngStream && pngStream.Length > 0)
                {
                    pngStream.Position = 0;
                    var relPath = _storage.SaveRawPngStream(pngStream);
                    InsertImagesAtCaret(new[] { relPath });
                    return true;
                }
            }

            // 4. WinForms GDI+ clipboard image (avoids WPF's Alpha=0 CF_DIB bug)
            if (System.Windows.Forms.Clipboard.ContainsImage())
            {
                using var gdiImg = System.Windows.Forms.Clipboard.GetImage();
                if (gdiImg != null)
                {
                    var relPath = _storage.SaveDrawingImage(gdiImg);
                    InsertImagesAtCaret(new[] { relPath });
                    return true;
                }
            }

            // 5. Fallback to WPF BitmapSource
            if (WpfClipboard.ContainsImage())
            {
                BitmapSource? bmp = WpfClipboard.GetImage();
                if (bmp != null)
                {
                    var relPath = _storage.SaveClipboardImage(bmp);
                    InsertImagesAtCaret(new[] { relPath });
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    private void InsertImageFiles(IEnumerable<string> filePaths)
    {
        var relPaths = new List<string>();
        foreach (var fp in filePaths)
        {
            var rel = _storage.SaveImageFile(fp);
            if (!string.IsNullOrEmpty(rel))
                relPaths.Add(rel);
        }
        if (relPaths.Count > 0)
        {
            InsertImagesAtCaret(relPaths);
        }
    }

    private void InsertImagesAtCaret(IEnumerable<string> relativePaths)
    {
        var list = relativePaths.ToList();
        if (list.Count == 0) return;

        if (Note.IsPreviewMode)
        {
            var snippet = string.Join(Environment.NewLine, list.Select(p => $"![图片]({p})"));
            var sep = string.IsNullOrWhiteSpace(Note.Content) ? "" : Environment.NewLine + Environment.NewLine;
            Note.Content = (Note.Content ?? "").TrimEnd() + sep + snippet;
            RenderMarkdown();
            UpdateStatusText();
            TriggerSave();
            return;
        }

        // Edit mode: embed real InlineUIContainer images directly at the current caret position!
        _syncingEditor = true;
        try
        {
            EditorBox.Focus();
            if (!EditorBox.Selection.IsEmpty)
            {
                EditorBox.Selection.Text = "";
            }

            var caret = EditorBox.CaretPosition;
            var currentPara = caret.Paragraph;
            if (currentPara == null)
            {
                currentPara = new Paragraph { Margin = new Thickness(0, 1.5, 0, 1.5), LineHeight = 21 };
                EditorBox.Document.Blocks.Add(currentPara);
                caret = currentPara.ContentEnd;
            }

            // Insert each image in its own clean paragraph right at caret (splits current paragraph if in middle of text)
            TextPointer insertPos = caret;
            foreach (var relPath in list)
            {
                var container = CreateEmbeddedImageContainer(relPath);
                // Split paragraph if caret has text before it, so image sits cleanly between text lines
                if (insertPos.Paragraph != null)
                {
                    var p = insertPos.Paragraph;
                    var textBefore = new TextRange(p.ContentStart, insertPos).Text;
                    var textAfter = new TextRange(insertPos, p.ContentEnd).Text;

                    if (string.IsNullOrEmpty(textBefore) && string.IsNullOrEmpty(textAfter) && p.Inlines.Count == 0)
                    {
                        p.Inlines.Add(container);
                        var afterPara = new Paragraph { Margin = new Thickness(0, 1.5, 0, 1.5), LineHeight = 21 };
                        EditorBox.Document.Blocks.InsertAfter(p, afterPara);
                        insertPos = afterPara.ContentStart;
                    }
                    else
                    {
                        var splitAfter = insertPos.InsertParagraphBreak();
                        var imgPara = new Paragraph(container) { Margin = new Thickness(0, 3, 0, 3) };
                        EditorBox.Document.Blocks.InsertBefore(splitAfter.Paragraph!, imgPara);
                        insertPos = splitAfter;
                    }
                }
            }

            EditorBox.CaretPosition = insertPos;
        }
        finally
        {
            _syncingEditor = false;
        }

        SyncFromEditor();
    }

    private void Window_DragOver(object sender, WpfDragEventArgs e)
    {
        if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
        {
            var files = e.Data.GetData(WpfDataFormats.FileDrop) as string[];
            if (files != null && files.Any(f => NoteStorageService.IsSupportedImageExtension(f) || DocumentImportService.IsSupportedDocumentExtension(f)))
            {
                e.Effects = WpfDragDropEffects.Copy;
                e.Handled = true;
                return;
            }
        }
        e.Effects = WpfDragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, WpfDragEventArgs e)
    {
        if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
        {
            var files = e.Data.GetData(WpfDataFormats.FileDrop) as string[];
            if (files != null)
            {
                var images = files.Where(NoteStorageService.IsSupportedImageExtension).ToList();
                if (images.Count > 0)
                {
                    InsertImageFiles(images);
                    e.Handled = true;
                }

                var docs = files.Where(DocumentImportService.IsSupportedDocumentExtension).ToList();
                if (docs.Count > 0)
                {
                    _onOpenDocuments(docs);
                    e.Handled = true;
                }
            }
        }
    }

    private void TagEditBtn_Click(object sender, RoutedEventArgs e) => OpenOrganizeDialog();

    private void SaveAsBtn_Click(object sender, RoutedEventArgs e) => SaveAsCurrentNote();

    private void SaveAsCurrentNote()
    {
        if (!Note.IsPreviewMode)
            SyncFromEditor();
        DocumentExportService.ShowSaveAsDialog(Note, owner: this);
    }

    private void OpenOrganizeDialog()
    {
        var dlg = new NoteOrganizeDialog(
            noteTitle: Note.DisplayTitle,
            currentGroup: Note.Group,
            currentTags: Note.Tags ?? new List<string>(),
            existingGroups: _getGroups(),
            existingTags: _getTags(),
            isDarkMode: _globalDarkMode)
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true)
        {
            _onUpdateOrg(Note, dlg.SelectedGroup, dlg.SelectedTags);
            RenderTags();
        }
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (Note.IsRolledUp) return;
        Width = Math.Max(MinWidth, Width + e.HorizontalChange);
        Height = Math.Max(180, Height + e.VerticalChange);
    }
}

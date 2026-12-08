using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace StickyNotesPro.Windows;

public partial class StickyNoteWindow : Window
{
    public NoteItem Note { get; }

    private readonly NoteStorageService _storage;
    private readonly Action<NoteItem> _onChanged;
    private readonly Action _onNewNote;
    private readonly Action<NoteItem> _onHidden;
    private readonly Action _onToggleGlobalDarkMode;
    private readonly DispatcherTimer _saveTimer;
    private bool _initializing = true;
    private bool _globalDarkMode = false;
    private double _expandedHeight = 360;

    public StickyNoteWindow(
        NoteItem note,
        NoteStorageService storage,
        bool globalDarkMode,
        Action<NoteItem> onChanged,
        Action onNewNote,
        Action<NoteItem> onHidden,
        Action onToggleGlobalDarkMode)
    {
        InitializeComponent();
        Note = note;
        _storage = storage;
        _globalDarkMode = globalDarkMode;
        _onChanged = onChanged;
        _onNewNote = onNewNote;
        _onHidden = onHidden;
        _onToggleGlobalDarkMode = onToggleGlobalDarkMode;

        // Treat pre-existing non-empty titles as custom so imported notes keep their organized titles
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

        LocationChanged += (_, _) => SaveBounds();
        SizeChanged += (_, _) => SaveBounds();
        PreviewKeyDown += StickyNoteWindow_PreviewKeyDown;

        _initializing = false;
    }

    public void SetDarkMode(bool isDark)
    {
        _globalDarkMode = isDark;
        ApplyTheme();
        if (Note.IsPreviewMode) RenderMarkdown();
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
        EditorBox.Text = Note.Content;
        Topmost = Note.IsTopmost;
        Opacity = Math.Clamp(Note.Opacity, 0.35, 1.0);
        OpacitySlider.Value = Opacity;
        OpacityLabel.Text = $"{(int)Math.Round(Opacity * 100)}%";

        ApplyTheme();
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
        if (EditorBox.Text != Note.Content)
        {
            EditorBox.Text = Note.Content;
        }
        Topmost = Note.IsTopmost;
        ApplyTheme();
        ApplyPinState();
        RenderTags();
        if (Note.IsPreviewMode) RenderMarkdown();
        UpdateStatusText();
        _initializing = false;
    }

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
                if (Note.IsPreviewMode) RenderMarkdown();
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
        StatusText.Foreground = theme.MutedForegroundBrush;

        ToggleDarkModePopupBtn.Content = _globalDarkMode ? "☀ 切换为日间模式" : "🌙 开启全局夜间模式";

        foreach (var btn in new[] { EditTitleBtn, PinBtn, ModeBtn, OpacityBtn, ColorBtn, RollBtn, NewBtn, CloseBtn,
                                    InsertTodoBtn, InsertHighlightBtn, InsertBoldBtn, InsertHeadingBtn, InsertCodeBtn, InsertImageBtn, TagEditBtn })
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
            EditImageStripScroll.Visibility = Visibility.Collapsed;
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
            RenderEditImageStrip();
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
                    RenderEditImageStrip();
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
                _initializing = true;
                EditorBox.Text = Note.Content;
                _initializing = false;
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
        if (Note.Tags == null || Note.Tags.Count == 0)
        {
            TagBar.Visibility = Visibility.Collapsed;
            return;
        }

        var theme = CurrentTheme;
        TagBar.Visibility = Visibility.Visible;
        foreach (var tag in Note.Tags)
        {
            var pill = new Border
            {
                Background = theme.SurfaceBrush,
                BorderBrush = theme.BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 1.5, 7, 1.5),
                Margin = new Thickness(0, 0, 5, 4),
                Child = new TextBlock
                {
                    Text = "#" + tag,
                    FontSize = 10.5,
                    Foreground = theme.MutedForegroundBrush
                }
            };
            TagBar.Children.Add(pill);
        }
    }

    private void UpdateStatusText()
    {
        var (done, total) = Note.TodoProgress;
        int chars = (Note.Content ?? "").Length;
        StatusText.Text = total > 0 ? $"✓ {done}/{total}  ·  {chars}字" : $"{chars}字";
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

    private void TitleBox_LostFocus(object sender, RoutedEventArgs e)
    {
        CommitTitleEdit(save: true);
    }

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
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S)
        {
            _saveTimer.Stop();
            Note.UpdatedAt = DateTime.Now;
            _onChanged(Note);
            e.Handled = true;
        }
    }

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

    private void EditorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_initializing) return;
        Note.Content = EditorBox.Text;

        // Auto-summarize title when user hasn't manually set a custom title
        if (!Note.IsCustomTitle)
        {
            var autoTitle = NoteItem.SummarizeTitleFromContent(Note.Content);
            Note.Title = autoTitle == "新便签" ? "" : autoTitle;
            TitleDisplay.Text = Note.DisplayTitle;
        }

        UpdateStatusText();
        RenderEditImageStrip();
        TriggerSave();
    }

    private static readonly Regex MarkdownImageRegex = new(@"!\[([^\]]*)\]\(([^)]+)\)", RegexOptions.Compiled);

    private void RenderEditImageStrip()
    {
        EditImageStrip.Children.Clear();
        if (Note.IsPreviewMode || string.IsNullOrWhiteSpace(Note.Content))
        {
            EditImageStripScroll.Visibility = Visibility.Collapsed;
            return;
        }

        var matches = MarkdownImageRegex.Matches(Note.Content);
        if (matches.Count == 0)
        {
            EditImageStripScroll.Visibility = Visibility.Collapsed;
            return;
        }

        var theme = CurrentTheme;
        int added = 0;
        foreach (Match m in matches)
        {
            var rawToken = m.Value;
            var rawPath = m.Groups[2].Value.Trim();
            var fullPath = _storage.ResolveImagePath(rawPath);
            if (!File.Exists(fullPath)) continue;

            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bmp.DecodePixelHeight = 160;
                bmp.UriSource = new Uri(fullPath, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();

                var grid = new Grid { Margin = new Thickness(0, 0, 8, 2) };

                var imgBorder = new Border
                {
                    BorderBrush = theme.BorderBrush,
                    BorderThickness = new Thickness(1),
                    Background = theme.SurfaceBrush,
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(2),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = "点击在内置看图器中缩放/旋转/框选裁剪",
                    Child = new System.Windows.Controls.Image
                    {
                        Source = bmp,
                        Height = 74,
                        MaxWidth = 140,
                        Stretch = System.Windows.Media.Stretch.Uniform
                    }
                };
                imgBorder.MouseLeftButtonUp += (_, _) => OpenImageViewer(fullPath);

                var delBtn = new WpfButton
                {
                    Content = "✕",
                    Width = 18,
                    Height = 18,
                    FontSize = 10,
                    Foreground = System.Windows.Media.Brushes.White,
                    Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(190, 20, 24, 30)),
                    BorderThickness = new Thickness(0),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 3, 3, 0),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = "移除此图片"
                };
                delBtn.Click += (_, e) =>
                {
                    e.Handled = true;
                    var idx = EditorBox.Text.IndexOf(rawToken, StringComparison.Ordinal);
                    if (idx >= 0)
                    {
                        EditorBox.Text = EditorBox.Text.Remove(idx, rawToken.Length).Trim('\r', '\n');
                    }
                };

                grid.Children.Add(imgBorder);
                grid.Children.Add(delBtn);
                EditImageStrip.Children.Add(grid);
                added++;
            }
            catch { }
        }

        EditImageStripScroll.Visibility = added > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void EditorBox_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            int caret = EditorBox.CaretIndex;
            int lineIdx = EditorBox.GetLineIndexFromCharacterIndex(caret);
            string line = EditorBox.GetLineText(lineIdx).TrimEnd('\r', '\n');

            var todoMatch = Regex.Match(line, @"^(\s*[-*]\s+)\[[ xX]\]\s*(.*)$");
            if (todoMatch.Success)
            {
                if (string.IsNullOrWhiteSpace(todoMatch.Groups[2].Value))
                {
                    int lineStart = EditorBox.GetCharacterIndexFromLineIndex(lineIdx);
                    EditorBox.Text = EditorBox.Text.Remove(lineStart, line.Length);
                    EditorBox.CaretIndex = lineStart;
                    e.Handled = true;
                    return;
                }
                string insert = Environment.NewLine + todoMatch.Groups[1].Value + "[ ] ";
                InsertAtCaret(insert);
                e.Handled = true;
                return;
            }

            var bulletMatch = Regex.Match(line, @"^(\s*[-*+]\s+)(.*)$");
            if (bulletMatch.Success && !string.IsNullOrWhiteSpace(bulletMatch.Groups[2].Value))
            {
                string insert = Environment.NewLine + bulletMatch.Groups[1].Value;
                InsertAtCaret(insert);
                e.Handled = true;
            }
        }
    }

    private void InsertAtCaret(string text)
    {
        int caret = EditorBox.CaretIndex;
        EditorBox.Text = EditorBox.Text.Insert(caret, text);
        EditorBox.CaretIndex = caret + text.Length;
    }

    private void WrapSelection(string prefix, string suffix, string placeholder)
    {
        EditorBox.Focus();
        int start = EditorBox.SelectionStart;
        int len = EditorBox.SelectionLength;
        string selected = len > 0 ? EditorBox.SelectedText : placeholder;
        string replacement = prefix + selected + suffix;
        EditorBox.Text = EditorBox.Text.Remove(start, len).Insert(start, replacement);
        EditorBox.SelectionStart = start + prefix.Length;
        EditorBox.SelectionLength = selected.Length;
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

    private void OpacityBtn_Click(object sender, RoutedEventArgs e)
    {
        OpacityPopup.IsOpen = !OpacityPopup.IsOpen;
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        Note.Opacity = Math.Clamp(e.NewValue, 0.35, 1.0);
        Opacity = Note.Opacity;
        OpacityLabel.Text = $"{(int)Math.Round(Note.Opacity * 100)}%";
        TriggerSave();
    }

    private void ColorBtn_Click(object sender, RoutedEventArgs e)
    {
        ColorPopup.IsOpen = !ColorPopup.IsOpen;
    }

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
        EditorBox.CaretIndex = EditorBox.Text.Length;
    }

    private void InsertTodoBtn_Click(object sender, RoutedEventArgs e)
    {
        EditorBox.Focus();
        string prefix = (EditorBox.CaretIndex > 0 && EditorBox.Text[EditorBox.CaretIndex - 1] != '\n')
            ? Environment.NewLine + "- [ ] "
            : "- [ ] ";
        InsertAtCaret(prefix);
    }

    private void InsertHighlightBtn_Click(object sender, RoutedEventArgs e) =>
        WrapSelection("==", "==", "高亮内容");

    private void InsertBoldBtn_Click(object sender, RoutedEventArgs e) =>
        WrapSelection("**", "**", "加粗文字");

    private void InsertHeadingBtn_Click(object sender, RoutedEventArgs e)
    {
        EditorBox.Focus();
        string prefix = (EditorBox.CaretIndex > 0 && EditorBox.Text[EditorBox.CaretIndex - 1] != '\n')
            ? Environment.NewLine + "## "
            : "## ";
        InsertAtCaret(prefix);
    }

    private void InsertCodeBtn_Click(object sender, RoutedEventArgs e) =>
        WrapSelection("```\n", "\n```", "代码内容");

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

    private bool TryPasteImageFromClipboard()
    {
        try
        {
            // 1. Native PNG stream on clipboard (preserves true transparency when present)
            if (WpfClipboard.ContainsData("PNG"))
            {
                if (WpfClipboard.GetData("PNG") is MemoryStream pngStream && pngStream.Length > 0)
                {
                    pngStream.Position = 0;
                    var relPath = _storage.SaveRawPngStream(pngStream);
                    InsertMarkdownImages(new[] { relPath });
                    return true;
                }
            }

            // 2. WinForms GDI+ clipboard image (avoids WPF's Alpha=0 CF_DIB bug)
            if (System.Windows.Forms.Clipboard.ContainsImage())
            {
                using var gdiImg = System.Windows.Forms.Clipboard.GetImage();
                if (gdiImg != null)
                {
                    var relPath = _storage.SaveDrawingImage(gdiImg);
                    InsertMarkdownImages(new[] { relPath });
                    return true;
                }
            }

            // 3. Fallback to WPF BitmapSource with zero-alpha repair
            if (WpfClipboard.ContainsImage())
            {
                BitmapSource? bmp = WpfClipboard.GetImage();
                if (bmp != null)
                {
                    var relPath = _storage.SaveClipboardImage(bmp);
                    InsertMarkdownImages(new[] { relPath });
                    return true;
                }
            }

            // 4. Copied image files from Explorer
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
            InsertMarkdownImages(relPaths);
        }
    }

    private void InsertMarkdownImages(IEnumerable<string> relativePaths)
    {
        var snippet = string.Join(Environment.NewLine, relativePaths.Select(p => $"![图片]({p})"));

        if (Note.IsPreviewMode)
        {
            var sep = string.IsNullOrWhiteSpace(Note.Content) ? "" : Environment.NewLine + Environment.NewLine;
            Note.Content = (Note.Content ?? "").TrimEnd() + sep + snippet;
            _initializing = true;
            EditorBox.Text = Note.Content;
            _initializing = false;
            RenderMarkdown();
            UpdateStatusText();
            TriggerSave();
        }
        else
        {
            EditorBox.Focus();
            int caret = EditorBox.CaretIndex;
            string prefix = (caret > 0 && EditorBox.Text[caret - 1] != '\n') ? Environment.NewLine : "";
            string suffix = Environment.NewLine;
            InsertAtCaret(prefix + snippet + suffix);
        }
    }

    private void Window_DragOver(object sender, WpfDragEventArgs e)
    {
        if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
        {
            var files = e.Data.GetData(WpfDataFormats.FileDrop) as string[];
            if (files != null && files.Any(NoteStorageService.IsSupportedImageExtension))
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
            }
        }
    }

    private void TagEditBtn_Click(object sender, RoutedEventArgs e)
    {
        TagInputBox.Text = string.Join(" ", Note.Tags);
        TagPopup.IsOpen = true;
        TagInputBox.Focus();
        TagInputBox.SelectAll();
    }

    private void TagInputBox_KeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Note.Tags = TagInputBox.Text
                .Split(new[] { ' ', ',', '，', ';', '；' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim().TrimStart('#'))
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(8)
                .ToList();
            RenderTags();
            TriggerSave();
            TagPopup.IsOpen = false;
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            TagPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (Note.IsRolledUp) return;
        Width = Math.Max(MinWidth, Width + e.HorizontalChange);
        Height = Math.Max(180, Height + e.VerticalChange);
    }
}

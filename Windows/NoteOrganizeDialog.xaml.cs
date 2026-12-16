using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WpfBrush = System.Windows.Media.SolidColorBrush;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace StickyNotesPro.Windows;

public partial class NoteOrganizeDialog : Window
{
    private readonly List<string> _existingTags;
    private readonly bool _isDarkMode;
    private bool _updatingText;

    public string SelectedGroup { get; private set; } = "";
    public List<string> SelectedTags { get; private set; } = new();

    public NoteOrganizeDialog(
        string noteTitle,
        string currentGroup,
        IEnumerable<string> currentTags,
        IEnumerable<string> existingGroups,
        IEnumerable<string> existingTags,
        bool isDarkMode)
    {
        InitializeComponent();
        _isDarkMode = isDarkMode;
        _existingTags = existingTags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();

        NoteTitleHint.Text = $"便签：{noteTitle}";

        var groups = existingGroups
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g, StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var g in groups)
        {
            GroupCombo.Items.Add(g);
        }
        GroupCombo.Text = currentGroup ?? "";

        var curTags = currentTags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        TagsBox.Text = string.Join(" ", curTags);

        ApplyTheme();
        RenderQuickTagChips();

        Loaded += (_, _) =>
        {
            TagsBox.Focus();
            TagsBox.CaretIndex = TagsBox.Text.Length;
        };
    }

    private void ApplyTheme()
    {
        if (_isDarkMode)
        {
            Background = new WpfBrush(WpfColor.FromRgb(26, 29, 36));
            NoteTitleHint.Foreground = new WpfBrush(WpfColor.FromRgb(234, 238, 245));
            GroupLabel.Foreground = new WpfBrush(WpfColor.FromRgb(180, 192, 210));
            TagsLabel.Foreground = new WpfBrush(WpfColor.FromRgb(180, 192, 210));
            QuickTagsLabel.Foreground = new WpfBrush(WpfColor.FromRgb(148, 163, 184));

            TagsBox.Background = new WpfBrush(WpfColor.FromRgb(38, 43, 53));
            TagsBox.Foreground = new WpfBrush(WpfColor.FromRgb(234, 238, 245));
            TagsBox.CaretBrush = new WpfBrush(WpfColor.FromRgb(234, 238, 245));
            TagsBox.BorderBrush = new WpfBrush(WpfColor.FromRgb(64, 72, 88));

            ClearGroupBtn.Background = new WpfBrush(WpfColor.FromRgb(38, 43, 53));
            ClearGroupBtn.Foreground = new WpfBrush(WpfColor.FromRgb(220, 228, 240));
            ClearGroupBtn.BorderBrush = new WpfBrush(WpfColor.FromRgb(64, 72, 88));

            CancelBtn.Background = new WpfBrush(WpfColor.FromRgb(38, 43, 53));
            CancelBtn.Foreground = new WpfBrush(WpfColor.FromRgb(220, 228, 240));
            CancelBtn.BorderBrush = new WpfBrush(WpfColor.FromRgb(64, 72, 88));
        }
        else
        {
            Background = new WpfBrush(WpfColor.FromRgb(248, 250, 252));
            NoteTitleHint.Foreground = new WpfBrush(WpfColor.FromRgb(30, 41, 59));
            GroupLabel.Foreground = new WpfBrush(WpfColor.FromRgb(71, 85, 105));
            TagsLabel.Foreground = new WpfBrush(WpfColor.FromRgb(71, 85, 105));
            QuickTagsLabel.Foreground = new WpfBrush(WpfColor.FromRgb(100, 116, 139));

            TagsBox.Background = System.Windows.Media.Brushes.White;
            TagsBox.Foreground = new WpfBrush(WpfColor.FromRgb(30, 41, 59));
            TagsBox.BorderBrush = new WpfBrush(WpfColor.FromRgb(203, 213, 225));

            ClearGroupBtn.Background = System.Windows.Media.Brushes.White;
            ClearGroupBtn.Foreground = new WpfBrush(WpfColor.FromRgb(51, 65, 85));
            ClearGroupBtn.BorderBrush = new WpfBrush(WpfColor.FromRgb(203, 213, 225));

            CancelBtn.Background = System.Windows.Media.Brushes.White;
            CancelBtn.Foreground = new WpfBrush(WpfColor.FromRgb(51, 65, 85));
            CancelBtn.BorderBrush = new WpfBrush(WpfColor.FromRgb(203, 213, 225));
        }
    }

    private static List<string> ParseTags(string raw)
    {
        return (raw ?? "")
            .Split(new[] { ' ', ',', '，', ';', '；' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim().TrimStart('#'))
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();
    }

    private void RenderQuickTagChips()
    {
        ExistingTagsPanel.Children.Clear();
        if (_existingTags.Count == 0)
        {
            QuickTagsSection.Visibility = Visibility.Collapsed;
            return;
        }
        QuickTagsSection.Visibility = Visibility.Visible;

        var current = new HashSet<string>(ParseTags(TagsBox.Text), StringComparer.OrdinalIgnoreCase);

        foreach (var tag in _existingTags)
        {
            bool active = current.Contains(tag);
            var chip = new WpfButton
            {
                Content = (active ? "✓ #" : "#") + tag,
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(9, 4, 9, 4),
                FontSize = 11.5,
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
                    : (_isDarkMode ? new WpfBrush(WpfColor.FromRgb(64, 72, 88)) : new WpfBrush(WpfColor.FromRgb(203, 213, 225)))
            };

            var capturedTag = tag;
            chip.Click += (_, _) =>
            {
                var list = ParseTags(TagsBox.Text);
                int idx = list.FindIndex(t => t.Equals(capturedTag, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0)
                    list.RemoveAt(idx);
                else if (list.Count < 12)
                    list.Add(capturedTag);

                _updatingText = true;
                TagsBox.Text = string.Join(" ", list);
                TagsBox.CaretIndex = TagsBox.Text.Length;
                _updatingText = false;
                RenderQuickTagChips();
            };

            ExistingTagsPanel.Children.Add(chip);
        }
    }

    private void TagsBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_updatingText) RenderQuickTagChips();
    }

    private void ClearGroupBtn_Click(object sender, RoutedEventArgs e)
    {
        GroupCombo.Text = "";
    }

    private void TagsBox_KeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitAndClose();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
            e.Handled = true;
        }
    }

    private void SaveBtn_Click(object sender, RoutedEventArgs e) => CommitAndClose();

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void CommitAndClose()
    {
        SelectedGroup = (GroupCombo.Text ?? "").Trim();
        if (SelectedGroup == "未分组") SelectedGroup = "";
        SelectedTags = ParseTags(TagsBox.Text);
        DialogResult = true;
        Close();
    }
}

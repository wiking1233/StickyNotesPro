using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using StickyNotesPro.Models;
using WpfBrush = System.Windows.Media.SolidColorBrush;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMessageBox = System.Windows.MessageBox;

namespace StickyNotesPro.Windows;

public partial class GroupTagManagerWindow : Window
{
    private readonly Func<List<NoteItem>> _getNotes;
    private readonly Func<List<string>> _getGroups;
    private readonly Action<string> _onAddGroup;
    private readonly Action<string, string> _onRenameGroup;
    private readonly Action<string> _onDeleteGroup;
    private readonly Action<string, string> _onRenameTag;
    private readonly Action<string> _onDeleteTag;
    private readonly bool _isDarkMode;

    public GroupTagManagerWindow(
        Func<List<NoteItem>> getNotes,
        Func<List<string>> getGroups,
        Action<string> onAddGroup,
        Action<string, string> onRenameGroup,
        Action<string> onDeleteGroup,
        Action<string, string> onRenameTag,
        Action<string> onDeleteTag,
        bool isDarkMode)
    {
        InitializeComponent();
        _getNotes = getNotes;
        _getGroups = getGroups;
        _onAddGroup = onAddGroup;
        _onRenameGroup = onRenameGroup;
        _onDeleteGroup = onDeleteGroup;
        _onRenameTag = onRenameTag;
        _onDeleteTag = onDeleteTag;
        _isDarkMode = isDarkMode;

        ApplyTheme();
        RefreshAll();
    }

    private void ApplyTheme()
    {
        if (_isDarkMode)
        {
            Background = new WpfBrush(WpfColor.FromRgb(22, 25, 31));
            HeaderHint.Foreground = new WpfBrush(WpfColor.FromRgb(148, 163, 184));
            GroupTitle.Foreground = new WpfBrush(WpfColor.FromRgb(234, 238, 245));
            TagTitle.Foreground = new WpfBrush(WpfColor.FromRgb(234, 238, 245));

            var cardBg = new WpfBrush(WpfColor.FromRgb(29, 33, 41));
            var cardBorder = new WpfBrush(WpfColor.FromRgb(48, 55, 68));
            GroupCardBorder.Background = cardBg;
            GroupCardBorder.BorderBrush = cardBorder;
            TagCardBorder.Background = cardBg;
            TagCardBorder.BorderBrush = cardBorder;

            NewGroupBox.Background = new WpfBrush(WpfColor.FromRgb(38, 43, 53));
            NewGroupBox.Foreground = new WpfBrush(WpfColor.FromRgb(234, 238, 245));
            NewGroupBox.CaretBrush = new WpfBrush(WpfColor.FromRgb(234, 238, 245));
            NewGroupBox.BorderBrush = new WpfBrush(WpfColor.FromRgb(64, 72, 88));

            CloseBtn.Background = new WpfBrush(WpfColor.FromRgb(38, 43, 53));
            CloseBtn.Foreground = new WpfBrush(WpfColor.FromRgb(226, 232, 240));
            CloseBtn.BorderBrush = new WpfBrush(WpfColor.FromRgb(64, 72, 88));
        }
        else
        {
            Background = new WpfBrush(WpfColor.FromRgb(244, 246, 250));
            HeaderHint.Foreground = new WpfBrush(WpfColor.FromRgb(100, 116, 139));
            GroupTitle.Foreground = new WpfBrush(WpfColor.FromRgb(30, 41, 59));
            TagTitle.Foreground = new WpfBrush(WpfColor.FromRgb(30, 41, 59));

            var cardBorder = new WpfBrush(WpfColor.FromRgb(226, 232, 240));
            GroupCardBorder.Background = System.Windows.Media.Brushes.White;
            GroupCardBorder.BorderBrush = cardBorder;
            TagCardBorder.Background = System.Windows.Media.Brushes.White;
            TagCardBorder.BorderBrush = cardBorder;

            NewGroupBox.Background = System.Windows.Media.Brushes.White;
            NewGroupBox.Foreground = new WpfBrush(WpfColor.FromRgb(30, 41, 59));
            NewGroupBox.BorderBrush = new WpfBrush(WpfColor.FromRgb(203, 213, 225));

            CloseBtn.Background = System.Windows.Media.Brushes.White;
            CloseBtn.Foreground = new WpfBrush(WpfColor.FromRgb(51, 65, 85));
            CloseBtn.BorderBrush = new WpfBrush(WpfColor.FromRgb(203, 213, 225));
        }
    }

    private void RefreshAll()
    {
        var notes = _getNotes();
        var groups = _getGroups();

        GroupsListPanel.Children.Clear();
        if (groups.Count == 0)
        {
            GroupsListPanel.Children.Add(MakeEmptyHint("还没有分组，上方输入名称即可新建。"));
        }
        else
        {
            foreach (var g in groups)
            {
                int count = notes.Count(n => string.Equals(n.Group, g, StringComparison.OrdinalIgnoreCase));
                GroupsListPanel.Children.Add(CreateRowItem(
                    label: g,
                    count: count,
                    onRename: () => PromptRename("重命名分组", "新的分组名称：", g, newName =>
                    {
                        _onRenameGroup(g, newName);
                        RefreshAll();
                    }),
                    onDelete: () =>
                    {
                        var res = WpfMessageBox.Show(
                            $"确定删除分组「{g}」吗？\n该分组下的 {count} 条便签不会被删除，只会变为「未分组」。",
                            "删除分组", MessageBoxButton.YesNo, MessageBoxImage.Question);
                        if (res == MessageBoxResult.Yes)
                        {
                            _onDeleteGroup(g);
                            RefreshAll();
                        }
                    }));
            }
        }

        TagsListPanel.Children.Clear();
        var tagGroups = notes
            .SelectMany(n => n.Tags ?? new List<string>())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (tagGroups.Count == 0)
        {
            TagsListPanel.Children.Add(MakeEmptyHint("当前没有标签，可在便签或卡片上添加。"));
        }
        else
        {
            foreach (var tg in tagGroups)
            {
                var tagName = tg.First();
                int count = tg.Count();
                TagsListPanel.Children.Add(CreateRowItem(
                    label: "#" + tagName,
                    count: count,
                    onRename: () => PromptRename("重命名标签", "新的标签名称（不含 #）：", tagName, newName =>
                    {
                        var clean = newName.Trim().TrimStart('#');
                        if (!string.IsNullOrWhiteSpace(clean))
                        {
                            _onRenameTag(tagName, clean);
                            RefreshAll();
                        }
                    }),
                    onDelete: () =>
                    {
                        var res = WpfMessageBox.Show(
                            $"确定从所有便签中移除标签「#{tagName}」（共 {count} 条便签）吗？",
                            "删除标签", MessageBoxButton.YesNo, MessageBoxImage.Question);
                        if (res == MessageBoxResult.Yes)
                        {
                            _onDeleteTag(tagName);
                            RefreshAll();
                        }
                    }));
            }
        }
    }

    private TextBlock MakeEmptyHint(string text) => new()
    {
        Text = text,
        FontSize = 11.5,
        TextWrapping = TextWrapping.Wrap,
        Foreground = new WpfBrush(WpfColor.FromRgb(148, 163, 184)),
        Margin = new Thickness(2, 8, 2, 0)
    };

    private Border CreateRowItem(string label, int count, Action onRename, Action onDelete)
    {
        var row = new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 5, 6, 5),
            Margin = new Thickness(0, 0, 0, 6),
            Background = _isDarkMode
                ? new WpfBrush(WpfColor.FromRgb(38, 43, 53))
                : new WpfBrush(WpfColor.FromRgb(248, 250, 252))
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new TextBlock
        {
            Text = $"{label} ({count})",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = _isDarkMode
                ? new WpfBrush(WpfColor.FromRgb(226, 232, 240))
                : new WpfBrush(WpfColor.FromRgb(30, 41, 59))
        };

        var actions = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        var renameBtn = CreateMiniActionBtn("改名", onRename);
        var deleteBtn = CreateMiniActionBtn("删除", onDelete);
        actions.Children.Add(renameBtn);
        actions.Children.Add(deleteBtn);

        Grid.SetColumn(text, 0);
        Grid.SetColumn(actions, 1);
        grid.Children.Add(text);
        grid.Children.Add(actions);
        row.Child = grid;
        return row;
    }

    private WpfButton CreateMiniActionBtn(string text, Action onClick)
    {
        var btn = new WpfButton
        {
            Content = text,
            FontSize = 11,
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(4, 0, 0, 0),
            Cursor = System.Windows.Input.Cursors.Hand,
            BorderThickness = new Thickness(1),
            Background = _isDarkMode
                ? new WpfBrush(WpfColor.FromRgb(48, 55, 68))
                : System.Windows.Media.Brushes.White,
            Foreground = _isDarkMode
                ? new WpfBrush(WpfColor.FromRgb(218, 226, 238))
                : new WpfBrush(WpfColor.FromRgb(71, 85, 105)),
            BorderBrush = _isDarkMode
                ? new WpfBrush(WpfColor.FromRgb(68, 76, 92))
                : new WpfBrush(WpfColor.FromRgb(203, 213, 225))
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void PromptRename(string title, string prompt, string currentValue, Action<string> onConfirm)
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

    private void AddGroup()
    {
        var name = (NewGroupBox.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name) || name == "未分组") return;
        _onAddGroup(name);
        NewGroupBox.Text = "";
        RefreshAll();
    }

    private void AddGroupBtn_Click(object sender, RoutedEventArgs e) => AddGroup();

    private void NewGroupBox_KeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddGroup();
            e.Handled = true;
        }
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
}

using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StickyNotesPro.Services;
using WpfBrush = System.Windows.Media.SolidColorBrush;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfOrientation = System.Windows.Controls.Orientation;

namespace StickyNotesPro.Windows;

public enum UpdatePromptChoice
{
    Later,
    SkipVersion,
    DownloadNow
}

public class UpdateDialogWindow : Window
{
    public UpdatePromptChoice Choice { get; private set; } = UpdatePromptChoice.Later;

    private readonly System.Windows.Controls.ProgressBar _progressBar;
    private readonly TextBlock _statusText;
    private readonly StackPanel _buttonsPanel;
    private CancellationTokenSource? _downloadCts;

    public UpdateDialogWindow(ReleaseInfo release, string currentVersionTag, bool isDarkMode)
    {
        Title = "发现新版本";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        Background = isDarkMode
            ? new WpfBrush(WpfColor.FromRgb(26, 29, 36))
            : System.Windows.Media.Brushes.White;

        var fg = isDarkMode
            ? new WpfBrush(WpfColor.FromRgb(234, 238, 245))
            : new WpfBrush(WpfColor.FromRgb(30, 41, 59));
        var muted = isDarkMode
            ? new WpfBrush(WpfColor.FromRgb(148, 163, 184))
            : new WpfBrush(WpfColor.FromRgb(100, 116, 139));
        var cardBg = isDarkMode
            ? new WpfBrush(WpfColor.FromRgb(36, 41, 52))
            : new WpfBrush(WpfColor.FromRgb(248, 250, 252));

        var root = new StackPanel { Margin = new Thickness(20) };

        root.Children.Add(new TextBlock
        {
            Text = $"StickyNotes Pro {release.TagName} 已发布",
            FontSize = 17,
            FontWeight = FontWeights.Bold,
            Foreground = fg
        });

        root.Children.Add(new TextBlock
        {
            Text = $"当前版本：{currentVersionTag}  →  最新版本：{release.TagName}",
            FontSize = 12,
            Foreground = muted,
            Margin = new Thickness(0, 4, 0, 12)
        });

        var notesBox = new System.Windows.Controls.TextBox
        {
            Text = UpdateService.SummarizeReleaseNotes(release.Notes, 600),
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 180,
            Background = cardBg,
            Foreground = fg,
            BorderThickness = new Thickness(1),
            BorderBrush = isDarkMode
                ? new WpfBrush(WpfColor.FromRgb(58, 66, 82))
                : new WpfBrush(WpfColor.FromRgb(226, 232, 240)),
            Padding = new Thickness(10),
            FontSize = 12.5
        };
        root.Children.Add(notesBox);

        _statusText = new TextBlock
        {
            Text = release.ExpectedSha256 != null
                ? "下载后将自动校验 SHA-256，不会影响 %LocalAppData% 便签数据。"
                : "下载后将自动备份旧程序文件并重启更新，不会影响便签数据。",
            FontSize = 11.5,
            Foreground = muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 6)
        };
        root.Children.Add(_statusText);

        _progressBar = new System.Windows.Controls.ProgressBar
        {
            Height = 8,
            Minimum = 0,
            Maximum = 100,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 10)
        };
        root.Children.Add(_progressBar);

        _buttonsPanel = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0)
        };

        var skipBtn = new WpfButton { Content = "跳过此版本", Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 8, 0) };
        var laterBtn = new WpfButton { Content = "稍后", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
        var downloadBtn = new WpfButton
        {
            Content = "立即下载",
            Padding = new Thickness(14, 6, 14, 6),
            Background = new WpfBrush(WpfColor.FromRgb(59, 102, 245)),
            Foreground = System.Windows.Media.Brushes.White,
            BorderThickness = new Thickness(0)
        };

        skipBtn.Click += (_, _) =>
        {
            Choice = UpdatePromptChoice.SkipVersion;
            DialogResult = false;
            Close();
        };
        laterBtn.Click += (_, _) =>
        {
            Choice = UpdatePromptChoice.Later;
            DialogResult = false;
            Close();
        };
        downloadBtn.Click += (_, _) =>
        {
            Choice = UpdatePromptChoice.DownloadNow;
            DialogResult = true;
            Close();
        };

        _buttonsPanel.Children.Add(skipBtn);
        _buttonsPanel.Children.Add(laterBtn);
        _buttonsPanel.Children.Add(downloadBtn);
        root.Children.Add(_buttonsPanel);

        Content = root;
    }

    public static Task<string?> ShowDownloadProgressAsync(
        ReleaseInfo release,
        string currentVersionTag,
        bool isDarkMode)
    {
        var win = new UpdateDialogWindow(release, currentVersionTag, isDarkMode);
        win.Title = $"正在下载 {release.TagName}…";
        win._progressBar.Visibility = Visibility.Visible;
        win._progressBar.IsIndeterminate = release.ZipSize <= 0;
        win._statusText.Text = "正在连接 GitHub 下载更新包…";

        var cts = new CancellationTokenSource();
        win._downloadCts = cts;

        win._buttonsPanel.Children.Clear();
        var cancelBtn = new WpfButton { Content = "取消下载", Padding = new Thickness(14, 6, 14, 6) };
        cancelBtn.Click += (_, _) =>
        {
            cancelBtn.IsEnabled = false;
            win._statusText.Text = "正在取消…";
            cts.Cancel();
        };
        win._buttonsPanel.Children.Add(cancelBtn);

        win.Closing += (_, _) =>
        {
            if (!cts.IsCancellationRequested) cts.Cancel();
        };

        string? batPath = null;
        Exception? failure = null;

        win.Loaded += async (_, _) =>
        {
            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                if (p.Percent is { } pct)
                {
                    win._progressBar.IsIndeterminate = false;
                    win._progressBar.Value = pct;
                    win._statusText.Text = $"已下载 {p.BytesReceived / 1024.0:F0} KB / {p.TotalBytes / 1024.0:F0} KB（{pct:F0}%）";
                }
                else
                {
                    win._progressBar.IsIndeterminate = true;
                    win._statusText.Text = $"已下载 {p.BytesReceived / 1024.0:F0} KB…";
                }
            });

            try
            {
                batPath = await UpdateService.DownloadAndPrepareUpdateScriptAsync(release, progress, cts.Token);
                win._statusText.Text = "下载与校验完成，准备重启更新…";
                win.Close();
            }
            catch (OperationCanceledException)
            {
                win.Close();
            }
            catch (Exception ex)
            {
                failure = ex;
                win.Close();
            }
        };

        win.ShowDialog();
        cts.Dispose();

        if (failure != null) return Task.FromException<string?>(failure);
        return Task.FromResult(batPath);
    }
}

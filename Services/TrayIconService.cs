using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace StickyNotesPro.Services;

public sealed class TrayIconService : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Icon _icon;
    private readonly IntPtr _hIcon;
    private bool _disposed;

    public event Action? NewNoteRequested;
    public event Action? OpenDocumentRequested;
    public event Action? OpenManagerRequested;
    public event Action? ToggleShowHideRequested;
    public event Action? ShowAllRequested;
    public event Action? HideAllRequested;
    public event Action? OpenDataFolderRequested;
    public event Action? ToggleDarkModeRequested;
    public event Action? CheckUpdateRequested;
    public event Action? ExitRequested;

    public TrayIconService()
    {
        var exePath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(exePath) && System.IO.File.Exists(exePath))
        {
            var extracted = Icon.ExtractAssociatedIcon(exePath);
            if (extracted != null)
            {
                _icon = extracted;
                _hIcon = IntPtr.Zero;
            }
            else
            {
                (_icon, _hIcon) = CreateNoteIcon();
            }
        }
        else
        {
            (_icon, _hIcon) = CreateNoteIcon();
        }

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("新建便签 (Ctrl+Alt+N)", null, (_, _) => NewNoteRequested?.Invoke());
        menu.Items.Add("打开文档 (md / txt / docx…)", null, (_, _) => OpenDocumentRequested?.Invoke());
        menu.Items.Add("便签管理总览 (Ctrl+Alt+M)", null, (_, _) => OpenManagerRequested?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("显示所有便签", null, (_, _) => ShowAllRequested?.Invoke());
        menu.Items.Add("隐藏所有便签 (Ctrl+Alt+S)", null, (_, _) => HideAllRequested?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("打开本地数据文件夹", null, (_, _) => OpenDataFolderRequested?.Invoke());
        menu.Items.Add("切换 夜间 / 日间模式", null, (_, _) => ToggleDarkModeRequested?.Invoke());
        menu.Items.Add($"检查 GitHub 更新 ({UpdateService.CurrentVersionTag})", null, (_, _) => CheckUpdateRequested?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出 StickyNotes Pro", null, (_, _) => ExitRequested?.Invoke());

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = "StickyNotes Pro - 桌面便签\nCtrl+Alt+N 新建 | Ctrl+Alt+S 显隐 | Ctrl+Alt+M 总览",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                ToggleShowHideRequested?.Invoke();
            }
        };

        _notifyIcon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                OpenManagerRequested?.Invoke();
            }
        };
    }

    public void ShowBalloon(string title, string message)
    {
        if (_disposed) return;
        _notifyIcon.ShowBalloonTip(2500, title, message, Forms.ToolTipIcon.Info);
    }

    private static (Icon, IntPtr) CreateNoteIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bodyBrush = new SolidBrush(Color.FromArgb(255, 250, 212, 92));
            using var headerBrush = new SolidBrush(Color.FromArgb(255, 232, 180, 48));
            using var borderPen = new Pen(Color.FromArgb(255, 198, 146, 28), 1.5f);
            using var linePen = new Pen(Color.FromArgb(200, 120, 88, 22), 2f);

            var rect = new Rectangle(3, 3, 26, 26);
            using var path = RoundedRect(rect, 6);
            g.FillPath(bodyBrush, path);

            using (new RectanglePathClip(g, path))
            {
                g.FillRectangle(headerBrush, 3, 3, 26, 8);
            }

            g.DrawPath(borderPen, path);

            g.DrawLine(linePen, 8, 15, 24, 15);
            g.DrawLine(linePen, 8, 20, 21, 20);
            g.DrawLine(linePen, 8, 25, 16, 25);
        }

        IntPtr hIcon = bmp.GetHicon();
        return (Icon.FromHandle(hIcon), hIcon);
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private readonly struct RectanglePathClip : IDisposable
    {
        private readonly Graphics _g;
        private readonly Region _oldClip;
        public RectanglePathClip(Graphics g, GraphicsPath path)
        {
            _g = g;
            _oldClip = g.Clip;
            g.SetClip(path);
        }
        public void Dispose() => _g.Clip = _oldClip;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _icon.Dispose();
        if (_hIcon != IntPtr.Zero)
        {
            DestroyIcon(_hIcon);
        }
    }
}

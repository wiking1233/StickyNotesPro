using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfMessageBox = System.Windows.MessageBox;
using WpfPoint = System.Windows.Point;
using WpfClipboard = System.Windows.Clipboard;

namespace StickyNotesPro.Windows;

public partial class ImageViewerWindow : Window
{
    private readonly string _imagePath;
    private readonly Action? _onSaved;
    private readonly Stack<BitmapSource> _undoStack = new();

    private BitmapSource _currentBitmap = null!;
    private double _zoom = 1.0;
    private bool _hasUnsavedChanges = false;

    // Pan state
    private bool _isPanning = false;
    private WpfPoint _panStart;
    private double _panStartH;
    private double _panStartV;

    // Crop state
    private bool _isCropMode = false;
    private bool _isSelecting = false;
    private WpfPoint _cropStart;
    private Rect _selectionUiRect = Rect.Empty;

    public ImageViewerWindow(string imagePath, Action? onSaved = null)
    {
        InitializeComponent();
        _imagePath = imagePath;
        _onSaved = onSaved;

        Loaded += (_, _) =>
        {
            LoadImageFromFile();
            FitToWindow();
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (_isCropMode)
                {
                    ExitCropMode();
                    e.Handled = true;
                }
                else
                {
                    Close();
                }
            }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z && _undoStack.Count > 0)
            {
                Undo();
                e.Handled = true;
            }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S && _hasUnsavedChanges)
            {
                SaveChanges();
                e.Handled = true;
            }
        };
    }

    private void LoadImageFromFile()
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        bmp.UriSource = new Uri(_imagePath, UriKind.Absolute);
        bmp.EndInit();
        bmp.Freeze();

        _currentBitmap = bmp;
        Controls.AnimatedImageHelper.SetImageSource(MainImage, _imagePath);
        UpdateImageDisplaySize();
        UpdateInfoBar();
    }

    private void ApplyBitmapToView()
    {
        MainImage.Source = _currentBitmap;
        UpdateImageDisplaySize();
        UpdateInfoBar();
    }

    private void UpdateImageDisplaySize()
    {
        if (_currentBitmap == null) return;
        double w = _currentBitmap.PixelWidth * _zoom;
        double h = _currentBitmap.PixelHeight * _zoom;
        MainImage.Width = w;
        MainImage.Height = h;
        CropCanvas.Width = w;
        CropCanvas.Height = h;
        ZoomLabel.Text = $"{(int)Math.Round(_zoom * 100)}%";
    }

    private void FitToWindow()
    {
        if (_currentBitmap == null) return;
        double availW = Math.Max(200, StageScroll.ViewportWidth - 48);
        double availH = Math.Max(200, StageScroll.ViewportHeight - 48);
        double scaleX = availW / _currentBitmap.PixelWidth;
        double scaleY = availH / _currentBitmap.PixelHeight;
        _zoom = Math.Clamp(Math.Min(1.0, Math.Min(scaleX, scaleY)), 0.15, 5.0);
        ClearSelection();
        UpdateImageDisplaySize();
    }

    private void SetZoom(double newZoom)
    {
        _zoom = Math.Clamp(newZoom, 0.15, 5.0);
        ClearSelection();
        UpdateImageDisplaySize();
    }

    private void PushEdit(BitmapSource newBitmap)
    {
        _undoStack.Push(_currentBitmap);
        newBitmap.Freeze();
        _currentBitmap = newBitmap;
        _hasUnsavedChanges = true;
        UndoBtn.IsEnabled = true;
        SaveBtn.IsEnabled = true;
        ClearSelection();
        ApplyBitmapToView();
    }

    private void Undo()
    {
        if (_undoStack.Count == 0) return;
        _currentBitmap = _undoStack.Pop();
        UndoBtn.IsEnabled = _undoStack.Count > 0;
        _hasUnsavedChanges = _undoStack.Count > 0;
        SaveBtn.IsEnabled = _hasUnsavedChanges;
        ClearSelection();
        ApplyBitmapToView();
    }

    private void UpdateInfoBar()
    {
        if (_currentBitmap == null) return;
        var name = Path.GetFileName(_imagePath);
        var dirty = _hasUnsavedChanges ? " · 未保存" : "";
        InfoText.Text = $"{name}   |   {_currentBitmap.PixelWidth} × {_currentBitmap.PixelHeight} px{dirty}";
    }

    private void StageScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        double factor = e.Delta > 0 ? 1.15 : (1.0 / 1.15);
        SetZoom(_zoom * factor);
    }

    private void ZoomOutBtn_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom / 1.2);
    private void ZoomInBtn_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom * 1.2);
    private void FitBtn_Click(object sender, RoutedEventArgs e) => FitToWindow();
    private void ActualSizeBtn_Click(object sender, RoutedEventArgs e) => SetZoom(1.0);

    private void RotateLeftBtn_Click(object sender, RoutedEventArgs e)
    {
        var tb = new TransformedBitmap(_currentBitmap, new RotateTransform(-90));
        PushEdit(tb);
    }

    private void RotateRightBtn_Click(object sender, RoutedEventArgs e)
    {
        var tb = new TransformedBitmap(_currentBitmap, new RotateTransform(90));
        PushEdit(tb);
    }

    private void FlipHBtn_Click(object sender, RoutedEventArgs e)
    {
        var tb = new TransformedBitmap(_currentBitmap, new ScaleTransform(-1, 1));
        PushEdit(tb);
    }

    private void FlipVBtn_Click(object sender, RoutedEventArgs e)
    {
        var tb = new TransformedBitmap(_currentBitmap, new ScaleTransform(1, -1));
        PushEdit(tb);
    }

    private void CropModeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isCropMode)
            ExitCropMode();
        else
            EnterCropMode();
    }

    private void EnterCropMode()
    {
        _isCropMode = true;
        MainImage.Cursor = System.Windows.Input.Cursors.Cross;
        CropModeBtn.Content = "✕ 退出框选";
        CropModeBtn.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(59, 102, 245));
        HintText.Text = "在图片上按住鼠标左键拖拽框选区域，框选后可「裁剪」或「复制选区截图」";
        ClearSelection();
    }

    private void ExitCropMode()
    {
        _isCropMode = false;
        _isSelecting = false;
        MainImage.Cursor = System.Windows.Input.Cursors.Arrow;
        CropModeBtn.Content = "✂ 框选裁剪/截图";
        CropModeBtn.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(35, 40, 51));
        ApplyCropBtn.Visibility = Visibility.Collapsed;
        CopyCropBtn.Visibility = Visibility.Collapsed;
        HintText.Text = "滚轮缩放 · 拖拽平移 · ✂ 框选裁剪或复制局部截图 · Esc 关闭";
        ClearSelection();
    }

    private void ClearSelection()
    {
        _selectionUiRect = Rect.Empty;
        SelectionRect.Visibility = Visibility.Collapsed;
        SelectionSizeBadge.Visibility = Visibility.Collapsed;
        ApplyCropBtn.Visibility = Visibility.Collapsed;
        CopyCropBtn.Visibility = Visibility.Collapsed;
    }

    private void MainImage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isCropMode)
        {
            _isSelecting = true;
            _cropStart = e.GetPosition(MainImage);
            _selectionUiRect = new Rect(_cropStart, new System.Windows.Size(0, 0));
            SelectionRect.Visibility = Visibility.Visible;
            SelectionSizeBadge.Visibility = Visibility.Visible;
            MainImage.CaptureMouse();
            e.Handled = true;
            return;
        }

        _isPanning = true;
        _panStart = e.GetPosition(StageScroll);
        _panStartH = StageScroll.HorizontalOffset;
        _panStartV = StageScroll.VerticalOffset;
        MainImage.Cursor = System.Windows.Input.Cursors.Hand;
        MainImage.CaptureMouse();
    }

    private void MainImage_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isCropMode && _isSelecting)
        {
            var pt = e.GetPosition(MainImage);
            double x = Math.Clamp(pt.X, 0, MainImage.ActualWidth);
            double y = Math.Clamp(pt.Y, 0, MainImage.ActualHeight);

            double left = Math.Min(_cropStart.X, x);
            double top = Math.Min(_cropStart.Y, y);
            double w = Math.Abs(x - _cropStart.X);
            double h = Math.Abs(y - _cropStart.Y);
            _selectionUiRect = new Rect(left, top, w, h);

            Canvas.SetLeft(SelectionRect, left);
            Canvas.SetTop(SelectionRect, top);
            SelectionRect.Width = w;
            SelectionRect.Height = h;

            var pxRect = UiRectToPixelRect(_selectionUiRect);
            SelectionSizeText.Text = $"{pxRect.Width} × {pxRect.Height}";
            Canvas.SetLeft(SelectionSizeBadge, left);
            Canvas.SetTop(SelectionSizeBadge, Math.Max(0, top - 24));
            return;
        }

        if (_isPanning)
        {
            var pt = e.GetPosition(StageScroll);
            StageScroll.ScrollToHorizontalOffset(_panStartH - (pt.X - _panStart.X));
            StageScroll.ScrollToVerticalOffset(_panStartV - (pt.Y - _panStart.Y));
        }
    }

    private void MainImage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isCropMode && _isSelecting)
        {
            _isSelecting = false;
            MainImage.ReleaseMouseCapture();
            var px = UiRectToPixelRect(_selectionUiRect);
            bool valid = px.Width >= 4 && px.Height >= 4;
            ApplyCropBtn.Visibility = valid ? Visibility.Visible : Visibility.Collapsed;
            CopyCropBtn.Visibility = valid ? Visibility.Visible : Visibility.Collapsed;
            if (!valid) ClearSelection();
            return;
        }

        if (_isPanning)
        {
            _isPanning = false;
            MainImage.Cursor = System.Windows.Input.Cursors.Arrow;
            MainImage.ReleaseMouseCapture();
        }
    }

    private Int32Rect UiRectToPixelRect(Rect uiRect)
    {
        if (_currentBitmap == null || MainImage.ActualWidth <= 0 || MainImage.ActualHeight <= 0)
            return Int32Rect.Empty;

        double sx = _currentBitmap.PixelWidth / MainImage.ActualWidth;
        double sy = _currentBitmap.PixelHeight / MainImage.ActualHeight;

        int x = Math.Clamp((int)Math.Round(uiRect.X * sx), 0, _currentBitmap.PixelWidth - 1);
        int y = Math.Clamp((int)Math.Round(uiRect.Y * sy), 0, _currentBitmap.PixelHeight - 1);
        int w = Math.Clamp((int)Math.Round(uiRect.Width * sx), 0, _currentBitmap.PixelWidth - x);
        int h = Math.Clamp((int)Math.Round(uiRect.Height * sy), 0, _currentBitmap.PixelHeight - y);

        return new Int32Rect(x, y, w, h);
    }

    private void ApplyCropBtn_Click(object sender, RoutedEventArgs e)
    {
        var rect = UiRectToPixelRect(_selectionUiRect);
        if (rect.Width < 4 || rect.Height < 4) return;

        var cropped = new CroppedBitmap(_currentBitmap, rect);
        ExitCropMode();
        PushEdit(cropped);
        FitToWindow();
    }

    private void CopyCropBtn_Click(object sender, RoutedEventArgs e)
    {
        var rect = UiRectToPixelRect(_selectionUiRect);
        if (rect.Width < 4 || rect.Height < 4) return;

        var cropped = new CroppedBitmap(_currentBitmap, rect);
        CopyBitmapToClipboard(cropped);
        HintText.Text = $"✓ 已复制选区截图 ({rect.Width} × {rect.Height} px) 到剪贴板";
    }

    private void CopyFullBtn_Click(object sender, RoutedEventArgs e)
    {
        CopyBitmapToClipboard(_currentBitmap);
        HintText.Text = "✓ 已复制完整图片到剪贴板";
    }

    private static void CopyBitmapToClipboard(BitmapSource source)
    {
        try
        {
            using var ms = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            encoder.Save(ms);
            ms.Position = 0;

            using var gdiBmp = new System.Drawing.Bitmap(ms);
            System.Windows.Forms.Clipboard.SetImage(gdiBmp);
        }
        catch
        {
            WpfClipboard.SetImage(source);
        }
    }

    private void UndoBtn_Click(object sender, RoutedEventArgs e) => Undo();

    private void SaveBtn_Click(object sender, RoutedEventArgs e) => SaveChanges();

    private void SaveChanges()
    {
        try
        {
            var ext = Path.GetExtension(_imagePath).ToLowerInvariant();
            BitmapEncoder encoder = ext is ".jpg" or ".jpeg"
                ? new JpegBitmapEncoder { QualityLevel = 92 }
                : new PngBitmapEncoder();

            encoder.Frames.Add(BitmapFrame.Create(_currentBitmap));
            var tmpPath = _imagePath + ".tmp";
            using (var fs = File.Create(tmpPath))
            {
                encoder.Save(fs);
            }
            File.Move(tmpPath, _imagePath, overwrite: true);

            _hasUnsavedChanges = false;
            SaveBtn.IsEnabled = false;
            UpdateInfoBar();
            HintText.Text = "✓ 已保存修改并同步刷新便签";
            _onSaved?.Invoke();
        }
        catch (Exception ex)
        {
            WpfMessageBox.Show($"保存图片失败：\n{ex.Message}", "保存失败",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

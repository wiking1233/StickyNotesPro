using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfImage = System.Windows.Controls.Image;

namespace StickyNotesPro.Controls;

public static class AnimatedImageHelper
{
    public static void SetImageSource(WpfImage imageControl, string fullPath, int? decodeHeight = null)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
            return;

        if (Path.GetExtension(fullPath).Equals(".gif", StringComparison.OrdinalIgnoreCase))
        {
            if (TryAttachGifAnimation(imageControl, fullPath))
                return;
        }

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        if (decodeHeight.HasValue) bmp.DecodePixelHeight = decodeHeight.Value;
        bmp.UriSource = new Uri(fullPath, UriKind.Absolute);
        bmp.EndInit();
        bmp.Freeze();
        imageControl.Source = bmp;
    }

    private static bool TryAttachGifAnimation(WpfImage imageControl, string fullPath)
    {
        try
        {
            var bytes = File.ReadAllBytes(fullPath);
            using var ms = new MemoryStream(bytes);
            using var gif = Image.FromStream(ms);

            var dim = new FrameDimension(gif.FrameDimensionsList[0]);
            int frameCount = gif.GetFrameCount(dim);
            if (frameCount <= 0) return false;

            // Read per-frame delays (PropertyTagFrameDelay = 0x5100, in 1/100 sec)
            byte[]? delayBytes = null;
            try
            {
                var prop = gif.GetPropertyItem(0x5100);
                delayBytes = prop?.Value;
            }
            catch { }

            var frames = new List<(BitmapSource Frame, int DelayMs)>(frameCount);
            int maxFrames = Math.Min(frameCount, 240); // safety cap for huge GIFs

            for (int i = 0; i < maxFrames; i++)
            {
                gif.SelectActiveFrame(dim, i);
                int delayMs = 90;
                if (delayBytes != null && (i * 4 + 3) < delayBytes.Length)
                {
                    int cs = BitConverter.ToInt32(delayBytes, i * 4);
                    if (cs > 0) delayMs = Math.Max(20, cs * 10);
                }

                using var frameBmp = new Bitmap(gif.Width, gif.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(frameBmp))
                {
                    g.Clear(Color.Transparent);
                    g.DrawImage(gif, 0, 0, gif.Width, gif.Height);
                }

                var bmpSource = ToFrozenBitmapSource(frameBmp);
                frames.Add((bmpSource, delayMs));
            }

            if (frames.Count == 0) return false;
            imageControl.Source = frames[0].Frame;
            if (frames.Count == 1) return true;

            int idx = 0;
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(frames[0].DelayMs)
            };
            timer.Tick += (_, _) =>
            {
                if (!imageControl.IsVisible) return;
                idx = (idx + 1) % frames.Count;
                imageControl.Source = frames[idx].Frame;
                timer.Interval = TimeSpan.FromMilliseconds(frames[idx].DelayMs);
            };

            imageControl.Loaded += (_, _) => timer.Start();
            imageControl.Unloaded += (_, _) => timer.Stop();
            if (imageControl.IsLoaded) timer.Start();

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static BitmapSource ToFrozenBitmapSource(Bitmap bmp)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var source = BitmapSource.Create(
                bmp.Width,
                bmp.Height,
                96,
                96,
                System.Windows.Media.PixelFormats.Bgra32,
                null,
                data.Scan0,
                data.Stride * bmp.Height,
                data.Stride);
            source.Freeze();
            return source;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }
}

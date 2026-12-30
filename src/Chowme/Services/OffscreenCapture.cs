using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Chowme;

/// <summary>Renders a window's WPF tree to a PNG without showing it on screen, so the hidden UI test run
/// (--ui-test) can save snapshots without taking over the desktop. Native 3D viewport windows (HwndHost)
/// are not part of the WPF visual; the renderer screenshot of each viewport is drawn over its bounds.</summary>
internal static class OffscreenCapture
{
    public static bool TrySave(FrameworkElement root, Brush? background, string path,
        params (FrameworkElement host, string imagePath)[] overlays)
    {
        try
        {
            root.UpdateLayout();
            double width = root.ActualWidth;
            double height = root.ActualHeight;
            if (width < 1 || height < 1) return false;
            double scale = VisualTreeHelper.GetDpi(root).DpiScaleX;
            if (scale <= 0) scale = 1;
            int pixelWidth = (int)Math.Ceiling(width * scale);
            int pixelHeight = (int)Math.Ceiling(height * scale);
            double dpi = 96.0 * scale;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(background ?? Brushes.Transparent, null, new Rect(0, 0, width, height));
                var chrome = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
                chrome.Render(root);
                dc.DrawImage(chrome, new Rect(0, 0, width, height));
                foreach (var (host, imagePath) in overlays)
                {
                    if (string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath) || host.ActualWidth < 1 || host.ActualHeight < 1) continue;
                    try
                    {
                        Point origin = host.TransformToAncestor(root).Transform(new Point(0, 0));
                        var frame = new BitmapImage();
                        frame.BeginInit();
                        frame.CacheOption = BitmapCacheOption.OnLoad;
                        frame.UriSource = new Uri(Path.GetFullPath(imagePath));
                        frame.EndInit();
                        frame.Freeze();
                        dc.DrawImage(frame, new Rect(origin.X, origin.Y, host.ActualWidth, host.ActualHeight));
                    }
                    catch { /* an overlay that cannot be placed is skipped */ }
                }
            }
            var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using (var stream = File.Create(path)) encoder.Save(stream);
            return new FileInfo(path).Length > 0;
        }
        catch
        {
            return false;
        }
    }
}

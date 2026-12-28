using System.Windows;

namespace Chowme.Services;

internal readonly record struct SavedWindowBounds(bool HasPosition, double Left, double Top, double Width, double Height);

/// <summary>Restores and saves window size and position, keeping windows reachable on the current screens.</summary>
internal static class WindowPlacement
{
    private const double VisibleWidth = 80;
    private const double VisibleHeight = 40;

    /// <summary>Clamps the saved size and accepts the saved position only when part of the title bar is visible.</summary>
    public static SavedWindowBounds Resolve(double left, double top, double width, double height,
        double minWidth, double minHeight, double fallbackWidth, double fallbackHeight)
    {
        double virtualLeft = SystemParameters.VirtualScreenLeft;
        double virtualTop = SystemParameters.VirtualScreenTop;
        double virtualWidth = Math.Max(1, SystemParameters.VirtualScreenWidth);
        double virtualHeight = Math.Max(1, SystemParameters.VirtualScreenHeight);
        double maxWidth = Math.Max(minWidth, SystemParameters.WorkArea.Width);
        double maxHeight = Math.Max(minHeight, SystemParameters.WorkArea.Height);

        double resolvedWidth = double.IsFinite(width) && width > 0 ? width : fallbackWidth;
        double resolvedHeight = double.IsFinite(height) && height > 0 ? height : fallbackHeight;
        resolvedWidth = Math.Clamp(resolvedWidth, minWidth, maxWidth);
        resolvedHeight = Math.Clamp(resolvedHeight, minHeight, maxHeight);

        bool hasPosition = double.IsFinite(left) && double.IsFinite(top)
            && left >= virtualLeft && left + VisibleWidth <= virtualLeft + virtualWidth
            && top >= virtualTop && top + VisibleHeight <= virtualTop + virtualHeight;
        return new SavedWindowBounds(hasPosition, hasPosition ? left : 0, hasPosition ? top : 0, resolvedWidth, resolvedHeight);
    }

    /// <summary>Reads the normal (restored) bounds and the maximized flag of a window before it closes.</summary>
    public static bool TryCapture(Window window, out double left, out double top, out double width, out double height, out bool maximized)
    {
        maximized = window.WindowState == WindowState.Maximized;
        Rect bounds = window.WindowState == WindowState.Normal
            ? new Rect(window.Left, window.Top,
                window.ActualWidth > 0 ? window.ActualWidth : window.Width,
                window.ActualHeight > 0 ? window.ActualHeight : window.Height)
            : window.RestoreBounds;
        if (bounds.IsEmpty || !double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height)
            || bounds.Width < 1 || bounds.Height < 1)
        {
            left = top = width = height = 0;
            return false;
        }
        left = bounds.Left;
        top = bounds.Top;
        width = bounds.Width;
        height = bounds.Height;
        return true;
    }
}

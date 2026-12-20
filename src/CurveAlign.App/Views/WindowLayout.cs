// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Media;

namespace CurveAlign.App.Views;

internal static class WindowLayout
{
    // Keep the fixed rows and command bar accessible on high-DPI desktops.
    // Only shrink the content when the available client area is too small.
    internal static void Fit(Window window, double width, double height,
        double minimumWidth, double minimumHeight, bool preserveCenter = false)
    {
        var area = SystemParameters.WorkArea;
        var center = new Point(window.Left + window.Width / 2, window.Top + window.Height / 2);
        window.MinWidth = Math.Min(minimumWidth, Math.Max(320, area.Width - 24));
        window.MinHeight = Math.Min(minimumHeight, Math.Max(240, area.Height - 24));
        window.Width = Math.Min(width, Math.Max(window.MinWidth, area.Width - 24));
        window.Height = Math.Min(height, Math.Max(window.MinHeight, area.Height - 24));
        if (preserveCenter && area.Contains(center))
        {
            window.Left = Math.Clamp(center.X - window.Width / 2, area.Left, Math.Max(area.Left, area.Right - window.Width));
            window.Top = Math.Clamp(center.Y - window.Height / 2, area.Top, Math.Max(area.Top, area.Bottom - window.Height));
        }
        Scale(window, minimumWidth, minimumHeight);
    }

    internal static void Scale(Window window, double designWidth, double designHeight)
    {
        // Reserve the non-client frame before computing the uniform scale.
        var scale = Math.Min((window.Width - 16) / (designWidth - 16),
            (window.Height - 40) / (designHeight - 40));
        ((FrameworkElement)window.Content).LayoutTransform =
            scale < 1 ? new ScaleTransform(scale, scale) : Transform.Identity;
    }
}

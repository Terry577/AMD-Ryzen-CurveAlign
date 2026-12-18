// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Threading;

namespace CurveAlign.App.Views;

public class SmoothWindow : Window
{
    public SmoothWindow() => Opacity = 0;

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        _ = Dispatcher.BeginInvoke(
            DispatcherPriority.Render,
            () => Opacity = 1);
    }
}

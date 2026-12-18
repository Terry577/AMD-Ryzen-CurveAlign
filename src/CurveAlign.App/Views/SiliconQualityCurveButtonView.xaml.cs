// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;

namespace CurveAlign.App.Views;

public partial class SiliconQualityCurveButtonView : UserControl
{
    public SiliconQualityCurveButtonView() => InitializeComponent();

    public event EventHandler? Requested;

    private void Open_Click(object sender, RoutedEventArgs e) =>
        Requested?.Invoke(this, EventArgs.Empty);
}

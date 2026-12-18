// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using System.Windows;
using CurveAlign.App.Presentation;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Views;

public partial class CustomSamplingWindow : SmoothWindow
{
    private readonly MainViewModel _viewModel;

    public CustomSamplingWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        var chinese = viewModel.L.Language == UiLanguage.ZhCn;
        Title = chinese ? "自定义采样参数" : "Custom sampling";
        DialogTitle.Text = Title;
        DialogHint.Text = chinese
            ? "仅在了解采样时间与容差影响时使用"
            : "Use only when you understand sampling timing and tolerance";
        CancelButton.Content = chinese ? "取消" : "Cancel";
        SaveButton.Content = chinese ? "使用参数" : "Use parameters";
        IntervalInput.Text = viewModel.Settings.SampleIntervalMilliseconds.ToString(
            CultureInfo.InvariantCulture);
        SettleInput.Text = viewModel.Settings.SettleTimeSeconds.ToString(
            CultureInfo.InvariantCulture);
        WindowInput.Text = viewModel.Settings.SampleWindowSeconds.ToString(
            CultureInfo.InvariantCulture);
        ToleranceInput.Text = (viewModel.Settings.VoltageToleranceV * 1000).ToString(
            CultureInfo.InvariantCulture);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(IntervalInput.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var interval) ||
            !double.TryParse(SettleInput.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var settle) ||
            !double.TryParse(WindowInput.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var window) ||
            !double.TryParse(ToleranceInput.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var tolerance) ||
            !double.IsFinite(settle) || !double.IsFinite(window) || !double.IsFinite(tolerance) ||
            interval is < 10 or > 5000 || settle is < 0 or > 60 ||
            window is <= 0 or > 120 || tolerance is <= 0 or > 100)
        {
            var dialog = new NoticeWindow(
                _viewModel.L.Language == UiLanguage.ZhCn
                    ? "参数无效。间隔 10–5000 ms，等待 0–60 s，窗口 0–120 s，容差 0–100 mV。"
                    : "Invalid values. Interval 10–5000 ms, settle 0–60 s, window 0–120 s, tolerance 0–100 mV.",
                _viewModel.L["error"],
                _viewModel.L.Language,
                NoticeKind.Error)
            { Owner = this };
            _ = dialog.ShowDialog();
            return;
        }
        _viewModel.SetCustomSampling(interval, settle, window, tolerance);
        DialogResult = true;
    }
}

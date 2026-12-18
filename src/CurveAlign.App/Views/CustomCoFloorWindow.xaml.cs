// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using System.Windows;
using CurveAlign.App.Presentation;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Views;

public partial class CustomCoFloorWindow : SmoothWindow
{
    private readonly MainViewModel _viewModel;

    public CustomCoFloorWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        var chinese = viewModel.L.Language == UiLanguage.ZhCn;
        Title = chinese ? "自定义负压下限" : "Custom CO floor";
        DialogTitle.Text = Title;
        DialogHint.Text = chinese
            ? "数值越低，测试范围和风险越大"
            : "Lower values expand the test range and risk";
        FieldLabel.Text = chinese ? "负压下限（-50 到 -1）" : "CO floor (-50 to -1)";
        CancelButton.Content = chinese ? "取消" : "Cancel";
        SaveButton.Content = chinese ? "使用下限" : "Use floor";
        FloorInput.Text = viewModel.MinimumCoOffset.ToString(CultureInfo.InvariantCulture);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(FloorInput.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ||
            value is < -50 or > -1)
        {
            var dialog = new NoticeWindow(
                _viewModel.L.Language == UiLanguage.ZhCn
                    ? "负压下限必须在 -50 到 -1 之间。"
                    : "CO floor must be between -50 and -1.",
                _viewModel.L["error"],
                _viewModel.L.Language,
                NoticeKind.Error)
            { Owner = this };
            _ = dialog.ShowDialog();
            return;
        }
        _viewModel.SetCustomCoFloor(value);
        DialogResult = true;
    }
}

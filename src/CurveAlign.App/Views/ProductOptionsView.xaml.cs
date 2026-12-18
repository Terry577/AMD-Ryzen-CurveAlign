// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using CurveAlign.App.Presentation;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Views;

public partial class ProductOptionsView : UserControl
{
    private readonly MainViewModel _viewModel;

    public ProductOptionsView(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private void Sampling_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded ||
            _viewModel.IsScreenshotMode ||
            _viewModel.SelectedSamplingPreset != SamplingPreset.Custom)
            return;
        var dialog = new CustomSamplingWindow(_viewModel) { Owner = Window.GetWindow(this) };
        _ = dialog.ShowDialog();
    }

    private void CoFloor_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded ||
            _viewModel.IsScreenshotMode ||
            _viewModel.SelectedCoFloorPreset != CoFloorPreset.Custom)
            return;
        var dialog = new CustomCoFloorWindow(_viewModel) { Owner = Window.GetWindow(this) };
        _ = dialog.ShowDialog();
    }

}

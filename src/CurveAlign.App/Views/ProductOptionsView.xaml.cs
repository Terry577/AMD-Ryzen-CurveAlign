using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using CurveAlign.App.Presentation;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Views;

public partial class ProductOptionsView : UserControl
{
    private readonly MainViewModel _viewModel;
    private bool _updatingHardwareCheck;

    public ProductOptionsView(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.PropertyChanged += ViewModel_PropertyChanged;
        Unloaded += (_, _) => _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
    }

    private void Sampling_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _viewModel.SelectedSamplingPreset != SamplingPreset.Custom)
            return;
        var dialog = new CustomSamplingWindow(_viewModel) { Owner = Window.GetWindow(this) };
        _ = dialog.ShowDialog();
    }

    private void CoFloor_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _viewModel.SelectedCoFloorPreset != CoFloorPreset.Custom)
            return;
        var dialog = new CustomCoFloorWindow(_viewModel) { Owner = Window.GetWindow(this) };
        _ = dialog.ShowDialog();
    }

    private async void HardwareWrite_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingHardwareCheck)
            return;
        await _viewModel.SetHardwareModeAsync(HardwareWriteCheckBox.IsChecked == true);
        SyncHardwareCheck();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.HardwareMode))
            SyncHardwareCheck();
    }

    private void SyncHardwareCheck()
    {
        _updatingHardwareCheck = true;
        HardwareWriteCheckBox.IsChecked = _viewModel.HardwareMode;
        _updatingHardwareCheck = false;
    }
}

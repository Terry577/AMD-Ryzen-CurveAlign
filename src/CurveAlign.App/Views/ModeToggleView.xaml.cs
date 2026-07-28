using System.Windows;
using System.Windows.Controls;
using CurveAlign.App.Presentation;

namespace CurveAlign.App.Views;

public partial class ModeToggleView : UserControl
{
    private readonly MainViewModel _viewModel;

    public ModeToggleView(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private async void Mode_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.SetHardwareModeAsync(!_viewModel.HardwareMode);
}

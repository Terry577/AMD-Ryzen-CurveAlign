using System.Windows;
using CurveAlign.App.Presentation;

namespace CurveAlign.App.Views;

public partial class SiliconQualityCurveWindow : SmoothWindow, IDisposable
{
    private readonly SiliconQualityCurveViewModel _viewModel;
    private bool _disposed;

    public SiliconQualityCurveWindow(MainViewModel host)
    {
        InitializeComponent();
        _viewModel = new SiliconQualityCurveViewModel(host);
        DataContext = _viewModel;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e) =>
        await _viewModel.InitializeAsync();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closed(object sender, EventArgs e) => Dispose();

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _viewModel.Dispose();
        GC.SuppressFinalize(this);
    }
}

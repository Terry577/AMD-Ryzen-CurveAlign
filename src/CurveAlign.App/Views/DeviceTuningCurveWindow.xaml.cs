// SPDX-License-Identifier: GPL-3.0-only
using System.ComponentModel;
using System.Windows;
using CurveAlign.App.Presentation;

namespace CurveAlign.App.Views;

public partial class DeviceTuningCurveWindow : SmoothWindow, IAsyncDisposable
{
    private readonly DeviceTuningCurveViewModel _viewModel;
    private bool _allowClose;
    private bool _closeStarted;

    public DeviceTuningCurveWindow(MainViewModel host)
    {
        InitializeComponent();
        WindowLayout.Fit(this, Width, Height, MinWidth, MinHeight);
        _viewModel = new DeviceTuningCurveViewModel(host);
        DataContext = _viewModel;
        LoadControlsHost.Content =
            new ResultApplicationLoadControlsView(_viewModel.LoadControls);
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
        => await _viewModel.InitializeAsync();

    private void CurveChart_PointSelected(
        object? sender,
        DeviceTuningCurvePointEventArgs e) =>
        _viewModel.SelectPoint(e.Series, e.Point);

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
            return;
        e.Cancel = true;
        if (_closeStarted)
            return;
        _closeStarted = true;
        try
        {
            await DisposeAsync();
        }
        catch (Exception exception)
        {
            if (Owner is MainWindow mainWindow)
            {
                await mainWindow.ShowErrorAsync(
                    exception.Message,
                    _viewModel.L["error"]);
            }
        }
        finally
        {
            _allowClose = true;
            _ = Dispatcher.BeginInvoke(new Action(Close));
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _viewModel.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}

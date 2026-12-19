// SPDX-License-Identifier: GPL-3.0-only
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using CurveAlign.App.Presentation;

namespace CurveAlign.App.Views;

public partial class ResultApplicationWindow : Window, IAsyncDisposable
{
    private readonly ResultApplicationViewModel _viewModel;
    private bool _screenshotPrepared;
    private bool _allowClose;

    public ResultApplicationWindow(MainViewModel host)
    {
        InitializeComponent();
        WindowLayout.Fit(this, Width, Height, MinWidth, MinHeight);
        _viewModel = new ResultApplicationViewModel(host);
        DataContext = _viewModel;
        ResultSourceHost.Content = new ResultApplicationSourceView(_viewModel);
        ResultLoadControlsHost.Content =
            new ResultApplicationLoadControlsView(_viewModel);
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_screenshotPrepared)
            return;
        try
        {
            await _viewModel.InitializeAsync();
        }
        catch (Exception exception)
        {
            if (Owner is MainWindow mainWindow)
                await mainWindow.ShowErrorAsync(
                    exception.Message,
                    _viewModel.L["error"]);
        }
    }

    internal void PrepareForScreenshot() =>
        PrepareForScreenshot(ResultApplicationScreenshotFixture.Default);

    internal void PrepareForScreenshot(
        ResultApplicationScreenshotFixture fixture)
    {
        _screenshotPrepared = true;
        _viewModel.PrepareForScreenshot(fixture);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
            return;
        e.Cancel = true;
        try
        {
            await DisposeAsync();
        }
        catch (Exception exception)
        {
            if (Owner is MainWindow mainWindow)
                await mainWindow.ShowErrorAsync(
                    exception.Message,
                    _viewModel.L["error"]);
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

    private void CoreDecrease_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ApplicationCoreRow row })
            _viewModel.AdjustCore(row, -1);
    }

    private void CoreIncrease_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ApplicationCoreRow row })
            _viewModel.AdjustCore(row, 1);
    }

    private void CcdDecrease_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string text } && int.TryParse(text, out var ccdId))
            _viewModel.AdjustCcd(ccdId, -1);
    }

    private void CcdIncrease_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string text } && int.TryParse(text, out var ccdId))
            _viewModel.AdjustCcd(ccdId, 1);
    }

    private void FmaxDecrease_Click(object sender, RoutedEventArgs e) =>
        _viewModel.AdjustFmax(-1);

    private void FmaxIncrease_Click(object sender, RoutedEventArgs e) =>
        _viewModel.AdjustFmax(1);
}

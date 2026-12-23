// SPDX-License-Identifier: GPL-3.0-only
using System.ComponentModel;
using System.Windows;
using CurveAlign.Core;
using CurveAlign.App.Presentation;
using Microsoft.Win32;

namespace CurveAlign.App.Views;

public partial class TuningCheckupWindow : SmoothWindow, IAsyncDisposable
{
    private readonly MainViewModel _host;
    private readonly TuningCheckupViewModel _viewModel;
    private readonly bool _screenshotFixture;
    private bool _allowClose;
    private bool _closeStarted;
    private bool _openCurvesAfterClose;

    public TuningCheckupWindow(MainViewModel host, bool screenshotFixture = false)
    {
        InitializeComponent();
        _host = host;
        _screenshotFixture = screenshotFixture;
        _viewModel = new TuningCheckupViewModel(host);
        _host.RegisterTuningCheckupSession(_viewModel);
        _viewModel.OpenTuningCurvesRequested += ViewModel_OpenTuningCurvesRequested;
        DataContext = _viewModel;
        if (!screenshotFixture)
            SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
    }

    public event EventHandler? TuningCurvesRequested;

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var workArea = SystemParameters.WorkArea;
            var availableWidth = Math.Max(320, workArea.Width - 24);
            var availableHeight = Math.Max(240, workArea.Height - 24);
            MinWidth = Math.Min(MinWidth, availableWidth);
            MinHeight = Math.Min(MinHeight, availableHeight);
            Width = Math.Min(Width, availableWidth);
            Height = Math.Min(Height, availableHeight);
            ApplyResponsiveLayout(Width);
            if (_screenshotFixture)
            {
                _viewModel.PrepareForScreenshot();
                return;
            }
            await _viewModel.InitializeAsync();
        }
        catch (OperationCanceledException) when (_closeStarted)
        {
            // Closing revokes the initialization epoch and drains it before the
            // shared telemetry/report lifetime is released.
        }
        catch (Exception exception)
        {
            if (_closeStarted)
                return;
            if (Owner is MainWindow mainWindow)
                await mainWindow.ShowErrorAsync(exception.Message, ProductInfo.DisplayName);
        }
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) =>
        ApplyResponsiveLayout(e.NewSize.Width);

    private void ApplyResponsiveLayout(double windowWidth)
    {
        var contentWidth = Math.Max(0, windowWidth - 64);
        LiveCardsGrid.Columns = contentWidth >= 720 ? 2 : 1;
        EvidenceCardsGrid.Columns = contentWidth >= 960
            ? 3
            : contentWidth >= 640
                ? 2
                : 1;
    }

    internal void ShowEvidenceForScreenshot()
    {
        if (!_screenshotFixture)
            throw new InvalidOperationException("Screenshot fixture mode is required.");
        UpdateLayout();
        EvidenceCardsGrid.BringIntoView();
        RootScroller.UpdateLayout();
    }

    private async void DeleteReport_Click(object sender, RoutedEventArgs e)
    {
        if (_screenshotFixture || _host.IsScreenshotMode || _viewModel.IsTestRunning ||
            _viewModel.SelectedHistory?.Report is not { } report)
            return;
        var question = _host.L.Language == CurveAlign.Core.Domain.UiLanguage.ZhCn
            ? "删除所选体检记录？此操作无法撤销。" : "Permanently delete this checkup?";
        if (new ConfirmationWindow($"{question}\\n{report.CompletedAtUtc.ToLocalTime():g}", ProductInfo.DisplayName,
                _host.L.Language) { Owner = this }.ShowDialog() != true)
            return;
        try
        {
            await _viewModel.DeleteReportAsync(report.ReportId);
        }
        catch (Exception error)
        {
            ExchangeDialogs.ShowError(this, error);
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_screenshotFixture || _host.IsScreenshotMode)
            return;
        if (_viewModel.SelectedHistory?.Report is not { } report)
        {
            MessageBox.Show(this, _host.L.Language == CurveAlign.Core.Domain.UiLanguage.ZhCn
                ? "请先选择一份体检记录。" : "Choose a checkup record first.", ProductInfo.DisplayName);
            return;
        }
        var safe = report with { Identity = report.Identity with { EnvironmentId = "", TopologyHash = "" } };
        ExchangeDialogs.Export(this, $"CurveAlign-checkup-{report.ReportId:N}.json", safe);
    }

    private void ViewModel_OpenTuningCurvesRequested(object? sender, EventArgs e)
    {
        _openCurvesAfterClose = true;
        Close();
    }

    private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume)
            return;
        _ = Dispatcher.BeginInvoke(new Action(async () =>
        {
            try
            {
                await _viewModel.HandleSystemResumeAsync();
            }
            catch (Exception exception)
            {
                if (Owner is MainWindow mainWindow)
                    await mainWindow.ShowErrorAsync(exception.Message, ProductInfo.DisplayName);
            }
        }));
    }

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
                await mainWindow.ShowErrorAsync(exception.Message, ProductInfo.DisplayName);
        }
        finally
        {
            _allowClose = true;
            _ = Dispatcher.BeginInvoke(new Action(Close));
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (_openCurvesAfterClose)
            TuningCurvesRequested?.Invoke(this, EventArgs.Empty);
    }

    public async ValueTask DisposeAsync()
    {
        SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;
        _viewModel.OpenTuningCurvesRequested -= ViewModel_OpenTuningCurvesRequested;
        try
        {
            await _viewModel.DisposeAsync();
        }
        finally
        {
            _host.UnregisterTuningCheckupSession(_viewModel);
        }
        GC.SuppressFinalize(this);
    }
}

// SPDX-License-Identifier: GPL-3.0-only
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using CurveAlign.App.Presentation;
using CurveAlign.Core;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Persistence;
using CurveAlign.Infrastructure.Smu;

namespace CurveAlign.App.Views;

public partial class MainWindow : Window, IUserInteraction, IAsyncDisposable
{
    internal const double CompactWidth = 620;
    internal const double CompactHeight = 420;
    internal const double DetailedWidth = 1340;
    internal const double DetailedHeight = 830;
    private readonly MainViewModel _viewModel;
    private readonly TaskCompletionSource _initializationCompleted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _closeWhenIdle;
    private bool _isDetailedView;

    public MainWindow() : this(null, null, false)
    {
    }

    public MainWindow(
        string? componentRoot,
        string? dotnetRoot,
        bool isScreenshotMode = false)
    {
        InitializeComponent();
        Title = "CurveAlign";
        _viewModel = new MainViewModel(
            this,
            componentRoot,
            dotnetRoot,
            isScreenshotMode: isScreenshotMode);
        DataContext = _viewModel;
        var toolButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
        };
        var tuningCheckupButton = new TuningCheckupButtonView();
        tuningCheckupButton.Requested +=
            (_, _) => OpenTuningCheckupWindow();
        var tuningCurveButton = new DeviceTuningCurveButtonView();
        tuningCurveButton.Requested +=
            (_, _) => OpenDeviceTuningCurveWindow();
        var siliconQualityButton = new SiliconQualityCurveButtonView();
        siliconQualityButton.Requested +=
            (_, _) => OpenSiliconQualityCurveWindow();
        toolButtons.Children.Add(tuningCheckupButton);
        toolButtons.Children.Add(tuningCurveButton);
        toolButtons.Children.Add(siliconQualityButton);
        ToolButtonHost.Content = toolButtons;
        ProductOptionsHost.Content = new ProductOptionsView(_viewModel);
        _viewModel.ProfileColumnAdded += (_, header) => AddProfileColumn(header);
        _viewModel.ProfileColumnsReset += (_, _) => ResetProfileColumns();
        _viewModel.PropertyChanged += ViewModel_PropertyChanged;
        _viewModel.SoftwareSettingsRequested += (_, _) => OpenSettingsWindow();
        _viewModel.ResultApplicationRequested +=
            (_, _) => OpenResultApplicationWindow();
    }

    public Task InitializationCompleted => _initializationCompleted.Task;

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        SetDetailedView(false);
        try
        {
            await _viewModel.InitializeAsync();
            LocalizeResultHeaders();
            _initializationCompleted.TrySetResult();
        }
        catch (Exception exception)
        {
            _initializationCompleted.TrySetException(exception);
            if (!_viewModel.IsScreenshotMode)
            {
                await ShowErrorAsync(exception.Message, "CurveAlign");
                if (_viewModel.SettingsLoadFailed)
                    Close();
            }
        }
    }

    private void ToggleDetails_Click(object sender, RoutedEventArgs e) =>
        SetDetailedView(!_isDetailedView);

    internal void SetDetailedView(bool detailed)
    {
        _isDetailedView = detailed;
        CompactView.Visibility = detailed ? Visibility.Collapsed : Visibility.Visible;
        DetailedView.Visibility = detailed ? Visibility.Visible : Visibility.Collapsed;
        if (detailed)
        {
            WindowLayout.Fit(this, DetailedWidth, DetailedHeight, 960, 640, preserveCenter: true);
            WindowLayout.Scale(this, DetailedWidth, DetailedHeight);
        }
        else
        {
            WindowLayout.Fit(this, CompactWidth, CompactHeight, 560, 380, preserveCenter: true);
        }
    }

    internal void SetMinimumDetailedSizeForScreenshot()
    {
        if (!_viewModel.IsScreenshotMode)
            throw new InvalidOperationException("Screenshot mode is required.");
        SetDetailedView(true);
        Width = MinWidth;
        Height = MinHeight;
        WindowLayout.Scale(this, DetailedWidth, DetailedHeight);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_viewModel.IsInitializing)
        {
            e.Cancel = true;
            _closeWhenIdle = true;
            Hide();
            return;
        }
        if (_viewModel.IsBusy)
        {
            e.Cancel = true;
            if (_closeWhenIdle)
                return;
            _closeWhenIdle = true;
            if (!_viewModel.IsSmokeTestRunning)
                _viewModel.StopCommand.Execute(null);
            _ = ShowInformationAsync(
                _viewModel.L[
                    _viewModel.IsSmokeTestRunning
                        ? "smoke_close_wait"
                        : "run_close_wait"],
                "CurveAlign");
        }
    }

    private async void Window_Closed(object sender, EventArgs e) => await DisposeAsync();

    public async ValueTask DisposeAsync()
    {
        await _viewModel.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    private void Settings_Click(object sender, RoutedEventArgs e) =>
        _viewModel.RequestSoftwareSettings();

    private void HardwareInfo_Click(object sender, RoutedEventArgs e) =>
        OpenHardwareInfoWindow();

    private void Ccd0_Click(object sender, RoutedEventArgs e) =>
        _viewModel.SelectCcd(0);

    private void Ccd1_Click(object sender, RoutedEventArgs e) =>
        _viewModel.SelectCcd(1);

    private void OpenSettingsWindow()
    {
        var window = new SettingsWindow(_viewModel)
        {
            Owner = this,
        };
        _ = window.ShowDialog();
    }

    private void OpenHardwareInfoWindow()
    {
        var window = new HardwareInfoWindow(_viewModel)
        {
            Owner = this,
        };
        _ = window.ShowDialog();
    }

    private void OpenResultApplicationWindow()
    {
        var window = new ResultApplicationWindow(_viewModel)
        {
            Owner = this,
        };
        _ = window.ShowDialog();
    }

    private void OpenTuningCheckupWindow()
    {
        var window = new TuningCheckupWindow(_viewModel)
        {
            Owner = this,
        };
        window.TuningCurvesRequested += (_, _) => OpenDeviceTuningCurveWindow();
        _ = window.ShowDialog();
    }

    internal TuningCheckupWindow OpenTuningCheckupForScreenshot(bool narrow = false)
    {
        var window = new TuningCheckupWindow(_viewModel, screenshotFixture: true)
        {
            Owner = this,
        };
        if (narrow)
        {
            window.Width = 680;
            window.Height = 720;
        }
        window.Show();
        if (narrow)
            window.ShowEvidenceForScreenshot();
        return window;
    }

    private async void OpenDeviceTuningCurveWindow()
    {
        try
        {
            await _viewModel.StopHardwareActivityAsync(CancellationToken.None);
            var window = new DeviceTuningCurveWindow(_viewModel)
            {
                Owner = this,
            };
            _ = window.ShowDialog();
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(exception.Message, "CurveAlign");
        }
    }

    internal DeviceTuningCurveWindow OpenDeviceTuningCurveForScreenshot()
    {
        var window = new DeviceTuningCurveWindow(_viewModel)
        {
            Owner = this,
        };
        window.Show();
        return window;
    }

    private async void OpenSiliconQualityCurveWindow()
    {
        try
        {
            await _viewModel.StopHardwareActivityAsync(CancellationToken.None);
            var window = new SiliconQualityCurveWindow(_viewModel)
            {
                Owner = this,
            };
            _ = window.ShowDialog();
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(exception.Message, "CurveAlign");
        }
    }

    internal SiliconQualityCurveWindow OpenSiliconQualityCurveForScreenshot()
    {
        var window = new SiliconQualityCurveWindow(_viewModel)
        {
            Owner = this,
        };
        window.Show();
        return window;
    }

    internal SettingsWindow OpenSettingsForScreenshot(int tabIndex)
    {
        var window = new SettingsWindow(_viewModel)
        {
            Owner = this,
        };
        window.SelectTab(tabIndex);
        window.Show();
        return window;
    }

    internal ConfirmationWindow OpenConfirmationForScreenshot()
    {
        var window = CalculationConfirmation(
            _viewModel.L["start_warning"],
            _viewModel.L["run_confirm_title"],
            false, _viewModel.L.Format("sweep_preview", 272, 14), 5400, 5500);
        window.Show();
        return window;
    }

    internal HardwareInfoWindow OpenHardwareInfoForScreenshot()
    {
        var window = new HardwareInfoWindow(
            _viewModel,
            new HardwareInfoSnapshot
            {
                SchemaVersion = HardwareInfoSnapshot.CurrentSchemaVersion,
                CapturedAtUtc = new DateTimeOffset(
                    2026,
                    7,
                    29,
                    3,
                    0,
                    0,
                    TimeSpan.Zero),
                Source = new HardwareInfoSource
                {
                    Backend = HardwareInfoSnapshot.CurrentBackend,
                    Version = HardwareInfoSnapshot.CurrentBackendVersion,
                    Command = HardwareInfoSnapshot.CurrentCommand,
                },
                Hardware = new HardwareInfoDetails
                {
                    Cpu = "AMD Ryzen 7 9800X3D 8-Core Processor",
                    Cpuid = "B40F40 (GraniteRidge)",
                    Model = "44",
                    Package = "AM5",
                    Configuration = "1 CCD / 1 CCX / 8 physical cores",
                    MotherboardVendor = "Example",
                    MotherboardModel = "AM5 Demo Board",
                    Bios = "DEMO",
                    Firmware = "00000000",
                    Smu = "0.0.0",
                },
                Topology = new HardwareTopologyDetails
                {
                    CcdCount = 1,
                    CcxCount = 1,
                    PhysicalCoreCount = 8,
                    LogicalProcessorCount = 16,
                    ThreadsPerCore = 2,
                    SmtEnabled = true,
                },
            })
        {
            Owner = this,
        };
        window.Show();
        return window;
    }

    internal ResultApplicationWindow OpenResultApplicationForScreenshot() =>
        OpenResultApplicationForScreenshot(
            ResultApplicationScreenshotFixture.Default);

    internal ResultApplicationWindow OpenResultApplicationForScreenshot(
        ResultApplicationScreenshotFixture fixture)
    {
        _viewModel.PrepareResultApplicationForScreenshot(fixture);
        var window = new ResultApplicationWindow(_viewModel)
        {
            Owner = this,
        };
        window.PrepareForScreenshot(fixture);
        window.Show();
        return window;
    }

    internal void PrepareDualCcdForScreenshot(int ccdId) =>
        _viewModel.PrepareDualCcdForScreenshot(ccdId);

    internal Window OpenDialogForScreenshot(string option)
    {
        Window window = option switch
        {
            "--screenshot-error" => new NoticeWindow(
                _viewModel.L["ranking_invalid"],
                _viewModel.L["error"],
                _viewModel.L.Language,
                NoticeKind.Error),
            "--screenshot-information" => new NoticeWindow(
                _viewModel.L["ranking_empty_help"],
                _viewModel.L["core_ranking"],
                _viewModel.L.Language,
                NoticeKind.Information),
            "--screenshot-completion" => new NoticeWindow(
                _viewModel.L.Format(
                    "session_cancelled",
                    _viewModel.L.Format("fmax_restored_suffix", 5400)),
                "CurveAlign",
                _viewModel.L.Language,
                NoticeKind.Information),
            "--screenshot-phrase" => new PhraseConfirmationWindow(
                _viewModel.L["phrase_prompt"],
                "I UNDERSTAND",
                _viewModel.L["phrase_title"],
                _viewModel.L.Language),
            "--screenshot-sampling" => new CustomSamplingWindow(_viewModel),
            "--screenshot-co-floor" => new CustomCoFloorWindow(_viewModel),
            _ => throw new ArgumentOutOfRangeException(nameof(option)),
        };
        window.Owner = this;
        window.Show();
        return window;
    }

    internal void PrepareLiveStateForScreenshot() =>
        _viewModel.PrepareLiveStateForScreenshot();

    internal void PrepareCompletedStateForScreenshot() =>
        _viewModel.PrepareCompletedStateForScreenshot();

    private void AddProfileColumn(string header)
    {
        if (ResultsGrid.Columns.Any(column => Equals(column.Header, header)))
            return;
        ResultsGrid.Columns.Insert(ResultsGrid.Columns.Count - 1, new DataGridTextColumn
        {
            Header = header,
            Binding = new Binding($"Profiles[{header}]"),
            Width = new DataGridLength(68),
            ElementStyle = (Style)FindResource("ResultCellText"),
        });
    }

    private void ResetProfileColumns()
    {
        while (ResultsGrid.Columns.Count > 9)
            ResultsGrid.Columns.RemoveAt(ResultsGrid.Columns.Count - 2);
        StatusColumn.Visibility = _viewModel.ResultStatusVisible
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ResultStatusVisible))
        {
            StatusColumn.Visibility = _viewModel.ResultStatusVisible
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        else if ((e.PropertyName == nameof(MainViewModel.IsBusy) ||
                  e.PropertyName == nameof(MainViewModel.IsInitializing) ||
                  e.PropertyName == nameof(MainViewModel.IsSmokeTestRunning)) &&
                 !_viewModel.IsBusy &&
                 !_viewModel.IsInitializing &&
                 !_viewModel.IsSmokeTestRunning &&
                 _closeWhenIdle)
        {
            _closeWhenIdle = false;
            Dispatcher.BeginInvoke(new Action(Close));
        }
    }

    private void LocalizeResultHeaders()
    {
        var keys = new[]
        {
            "rank",
            "core",
            "type",
            "current_co",
            "test_co",
            "measured_voltage",
            "reference_voltage",
            "voltage_delta",
            "status",
        };
        for (var index = 0; index < keys.Length; index++)
            ResultsGrid.Columns[index].Header = _viewModel.L[keys[index]];
    }

    public Task<bool?> NextProfileAsync(string message, string title, CancellationToken token) =>
        OnUiThreadAsync<bool?>(() =>
        {
            token.ThrowIfCancellationRequested();
            var chinese = _viewModel.L.Language == UiLanguage.ZhCn;
            var dialog = new ConfirmationWindow(message, title, _viewModel.L.Language,
                chinese ? "继续下一档" : "Next profile", chinese ? "取消整个计算" : "Cancel run",
                chinese ? "结束搜索会保留已完成档位，并按本次选择处理扫频" : "Finish keeps completed profiles and runs the selected sweep")
            { Owner = this, Width = 590 };
            dialog.FinishButton.Visibility = Visibility.Visible;
            dialog.FinishButton.Content = chinese ? "结束搜索并保留" : "Finish and keep";
            dialog.SafeDefaultText.Visibility = Visibility.Collapsed;
            using var registration = token.Register(() => Dispatcher.InvokeAsync(() =>
            {
                if (dialog.IsVisible)
                    dialog.Close();
            }));
            var accepted = dialog.ShowDialog() == true;
            token.ThrowIfCancellationRequested();
            return accepted ? !dialog.FinishSearch : null;
        });

    private ConfirmationWindow CalculationConfirmation(string message, string title, bool measure,
        string description, int initialFmaxMhz, int standardFmaxMhz)
    {
        var dialog = new ConfirmationWindow(
            message + Environment.NewLine + _viewModel.L.Format("fmax_initial", initialFmaxMhz),
            title, _viewModel.L.Language) { Owner = this };
        if (initialFmaxMhz != standardFmaxMhz)
        {
            dialog.StandardFmaxDescription.Text =
                _viewModel.L.Format("fmax_standard_choice", standardFmaxMhz);
            dialog.StandardFmaxOption.Visibility = Visibility.Visible;
        }
        dialog.SweepDescription.Text = description;
        dialog.SweepOption.IsChecked = measure;
        dialog.SweepOption.Visibility = Visibility.Visible;
        return dialog;
    }

    public Task<CalculationChoice?> ConfirmCalculationAsync(
        string message, string title, bool measure, string description, int initialFmaxMhz, int standardFmaxMhz) =>
        OnUiThreadAsync<CalculationChoice?>(() =>
        {
            var dialog = CalculationConfirmation(message, title, measure, description, initialFmaxMhz, standardFmaxMhz);
            return dialog.ShowDialog() == true
                ? new CalculationChoice(dialog.SweepOption.IsChecked == true, dialog.StandardFmaxOption.IsChecked == true)
                : null;
        });

    public Task<bool> ConfirmAsync(string message, string title, CancellationToken cancellationToken = default) =>
        OnUiThreadAsync(() =>
        {
            var dialog = new ConfirmationWindow(
                message,
                title,
                _viewModel.L.Language)
            { Owner = this };
            cancellationToken.ThrowIfCancellationRequested();
            using var registration = cancellationToken.Register(() => Dispatcher.InvokeAsync(() =>
            {
                if (dialog.IsVisible)
                    dialog.Close();
            }));
            var confirmed = dialog.ShowDialog() == true;
            cancellationToken.ThrowIfCancellationRequested();
            return confirmed;
        });

    public Task<bool> RequirePhraseAsync(string prompt, string phrase, string title) =>
        OnUiThreadAsync(() =>
        {
            var dialog = new PhraseConfirmationWindow(
                prompt,
                phrase,
                title,
                _viewModel.L.Language)
            { Owner = this };
            return dialog.ShowDialog() == true;
        });

    public Task ShowInformationAsync(string message, string title) =>
        OnUiThreadAsync(() =>
        {
            var dialog = new NoticeWindow(
                message,
                title,
                _viewModel.L.Language,
                NoticeKind.Information)
            { Owner = this };
            _ = dialog.ShowDialog();
            return true;
        });

    public Task ShowErrorAsync(string message, string title) =>
        OnUiThreadAsync(() =>
        {
            var dialog = new NoticeWindow(
                message,
                title,
                _viewModel.L.Language,
                NoticeKind.Error)
            { Owner = this };
            _ = dialog.ShowDialog();
            return true;
        });

    public void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            ArgumentList = { path },
            UseShellExecute = true,
        });
    }

    private Task<T> OnUiThreadAsync<T>(Func<T> action)
    {
        if (Dispatcher.CheckAccess())
            return Task.FromResult(action());
        return Dispatcher.InvokeAsync(action).Task;
    }
}

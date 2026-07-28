using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using CurveAlign.App.Presentation;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Smu;

namespace CurveAlign.App.Views;

public partial class MainWindow : Window, IUserInteraction, IAsyncDisposable
{
    private readonly MainViewModel _viewModel;
    private readonly TaskCompletionSource _initializationCompleted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _closeWhenIdle;

    public MainWindow() : this(null, null)
    {
    }

    public MainWindow(string? componentRoot, string? dotnetRoot)
    {
        InitializeComponent();
        _viewModel = new MainViewModel(this, componentRoot, dotnetRoot);
        DataContext = _viewModel;
        ProductOptionsHost.Content = new ProductOptionsView(_viewModel);
        ModeToggleHost.Content = new ModeToggleView(_viewModel);
        _viewModel.ProfileColumnAdded += (_, header) => AddProfileColumn(header);
        _viewModel.ProfileColumnsReset += (_, _) => ResetProfileColumns();
        _viewModel.PropertyChanged += ViewModel_PropertyChanged;
        _viewModel.SoftwareSettingsRequested += (_, _) => OpenSettingsWindow();
    }

    public Task InitializationCompleted => _initializationCompleted.Task;

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(1340, Math.Max(960, workArea.Width - 24));
        Height = Math.Min(830, Math.Max(640, workArea.Height - 24));
        try
        {
            await _viewModel.InitializeAsync();
            LocalizeResultHeaders();
            _initializationCompleted.TrySetResult();
        }
        catch (Exception exception)
        {
            _initializationCompleted.TrySetException(exception);
            if (!Environment.GetCommandLineArgs().Contains("--screenshot", StringComparer.Ordinal))
                await ShowErrorAsync(exception.Message, "CurveAlign");
        }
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
        var window = new ConfirmationWindow(
            _viewModel.L["hardware_warning"],
            _viewModel.L["hardware_confirm_title"],
            _viewModel.L.Language)
        { Owner = this };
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
                    Package = "FPX",
                    Configuration = "1 CCD / 1 CCX / 8 physical cores",
                    MotherboardVendor = "Micro-Star International Co., Ltd.",
                    MotherboardModel = "MPG X870I EDGE TI EVO WIFI (MS-7E50)",
                    Bios = "1.A32",
                    Firmware = "0B404035",
                    Smu = "98.83.0",
                },
                Topology = new HardwareTopologyDetails
                {
                    CcdCount = 1,
                    CcxCount = 1,
                    PhysicalCoreCount = 8,
                },
            })
        {
            Owner = this,
        };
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
                    _viewModel.L["fmax_restored_suffix"]),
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

    public Task<bool> ConfirmAsync(string message, string title) =>
        OnUiThreadAsync(() =>
        {
            var dialog = new ConfirmationWindow(
                message,
                title,
                _viewModel.L.Language)
            { Owner = this };
            return dialog.ShowDialog() == true;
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

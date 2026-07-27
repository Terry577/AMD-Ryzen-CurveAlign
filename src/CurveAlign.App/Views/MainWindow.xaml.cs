using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using CurveAlign.App.Presentation;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Views;

public partial class MainWindow : Window, IUserInteraction, IAsyncDisposable
{
    private readonly MainViewModel _viewModel;
    private readonly TaskCompletionSource _initializationCompleted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _updatingHardwareCheck;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel(this);
        DataContext = _viewModel;
        _viewModel.ProfileColumnAdded += (_, header) => AddProfileColumn(header);
        _viewModel.SoftwareSettingsRequested += (_, _) => OpenSettingsWindow();
    }

    public Task InitializationCompleted => _initializationCompleted.Task;

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(1500, Math.Max(1000, workArea.Width - 24));
        Height = Math.Min(900, Math.Max(650, workArea.Height - 24));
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
        if (_viewModel.IsBusy)
        {
            e.Cancel = true;
            _viewModel.StopCommand.Execute(null);
            _ = ShowInformationAsync(
                _viewModel.L.Language == UiLanguage.ZhCn
                    ? "正在停止并恢复硬件状态。恢复完成后才能关闭窗口。"
                    : "Stopping and restoring hardware state. The window can close after recovery.",
                "CurveAlign");
        }
    }

    private async void Window_Closed(object sender, EventArgs e) => await DisposeAsync();

    public async ValueTask DisposeAsync()
    {
        await _viewModel.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    private async void Mode_Click(object sender, RoutedEventArgs e) =>
        await SetHardwareModeAsync(!_viewModel.HardwareMode);

    private async void HardwareWrite_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingHardwareCheck)
            return;
        await SetHardwareModeAsync(HardwareWriteCheckBox.IsChecked == true);
    }

    private async Task SetHardwareModeAsync(bool enabled)
    {
        await _viewModel.SetHardwareModeAsync(enabled);
        _updatingHardwareCheck = true;
        HardwareWriteCheckBox.IsChecked = _viewModel.HardwareMode;
        _updatingHardwareCheck = false;
    }

    private void Settings_Click(object sender, RoutedEventArgs e) =>
        _viewModel.RequestSoftwareSettings();

    private void OpenSettingsWindow()
    {
        var window = new SettingsWindow(_viewModel)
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

    private void Sampling_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _viewModel.SelectedSamplingPreset != SamplingPreset.Custom)
            return;
        var dialog = new CustomSamplingWindow(_viewModel) { Owner = this };
        _ = dialog.ShowDialog();
    }

    private void CoFloor_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _viewModel.SelectedCoFloorPreset != CoFloorPreset.Custom)
            return;
        var dialog = new CustomCoFloorWindow(_viewModel) { Owner = this };
        _ = dialog.ShowDialog();
    }

    private void AddProfileColumn(string header)
    {
        if (ResultsGrid.Columns.Any(column => Equals(column.Header, header)))
            return;
        ResultsGrid.Columns.Add(new DataGridTextColumn
        {
            Header = header,
            Binding = new Binding($"Profiles[{header}]"),
            Width = new DataGridLength(76),
        });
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
        };
        for (var index = 0; index < keys.Length; index++)
            ResultsGrid.Columns[index].Header = _viewModel.L[keys[index]];
    }

    public Task<bool> ConfirmAsync(string message, string title) =>
        OnUiThreadAsync(() =>
            MessageBox.Show(
                this,
                message,
                title,
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) == MessageBoxResult.Yes);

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
            MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        });

    public Task ShowErrorAsync(string message, string title) =>
        OnUiThreadAsync(() =>
        {
            MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Error);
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

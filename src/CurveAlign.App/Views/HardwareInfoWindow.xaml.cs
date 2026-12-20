// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using CurveAlign.App.Presentation;
using CurveAlign.Infrastructure.Smu;

namespace CurveAlign.App.Views;

public partial class HardwareInfoWindow : SmoothWindow, IDisposable
{
    private readonly MainViewModel _viewModel;
    private readonly HardwareInfoSnapshot? _initialSnapshot;
    private readonly CancellationTokenSource _lifetime = new();
    private HardwareInfoSnapshot? _snapshot;
    private bool _disposed;

    public HardwareInfoWindow(
        MainViewModel viewModel,
        HardwareInfoSnapshot? initialSnapshot = null)
    {
        _viewModel = viewModel;
        _initialSnapshot = initialSnapshot;
        InitializeComponent();
        WindowLayout.Fit(this, Width, Height, MinWidth, MinHeight);
        DataContext = viewModel;
        ShowEmptyValues();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialSnapshot is not null)
        {
            ShowSnapshot(_initialSnapshot);
            return;
        }

        SetBusy(true);
        try
        {
            var snapshot = await _viewModel.LoadHardwareInfoAsync(_lifetime.Token);
            if (snapshot is null)
            {
                StatusText.Text = string.IsNullOrWhiteSpace(_viewModel.HardwareInfoError)
                    ? _viewModel.L["hardware_info_unavailable"]
                    : $"{_viewModel.L["hardware_info_unavailable"]}\n" +
                      _viewModel.HardwareInfoError;
                return;
            }
            ShowSnapshot(snapshot);
            if (!string.IsNullOrWhiteSpace(_viewModel.HardwareInfoError))
                StatusText.Text = _viewModel.L.Format(
                    "hardware_info_cached_error",
                    _viewModel.HardwareInfoError);
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception exception)
        {
            StatusText.Text =
                $"{_viewModel.L["hardware_info_unavailable"]}\n{exception.Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        StatusText.Text = _viewModel.L["hardware_info_refreshing"];
        try
        {
            var snapshot = await _viewModel.RefreshHardwareInfoAsync(_lifetime.Token);
            ShowSnapshot(snapshot);
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception exception)
        {
            StatusText.Text = _snapshot is null
                ? $"{_viewModel.L["hardware_info_unavailable"]}\n{exception.Message}"
                : _viewModel.L.Format("hardware_info_cached_error", exception.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_snapshot is null)
            return;
        try
        {
            Clipboard.SetText(BuildReport(_snapshot));
            StatusText.Text = _viewModel.L["hardware_info_copied"];
        }
        catch (ExternalException exception)
        {
            StatusText.Text = exception.Message;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closed(object? sender, EventArgs e) => Dispose();

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
        GC.SuppressFinalize(this);
    }

    private void ShowSnapshot(HardwareInfoSnapshot snapshot)
    {
        _snapshot = snapshot;
        var hardware = snapshot.Hardware;
        CpuValue.Text = hardware.Cpu;
        CpuidValue.Text = hardware.Cpuid;
        ModelValue.Text = hardware.Model;
        PackageValue.Text = hardware.Package;
        ConfigurationValue.Text = hardware.Configuration;
        MotherboardVendorValue.Text = hardware.MotherboardVendor;
        MotherboardModelValue.Text = hardware.MotherboardModel;
        BiosValue.Text = hardware.Bios;
        FirmwareValue.Text = hardware.Firmware;
        SmuValue.Text = hardware.Smu;
        CapturedText.Text = _viewModel.L.Format(
            "hardware_info_captured",
            snapshot.CapturedAtUtc.ToLocalTime().ToString(
                "yyyy-MM-dd HH:mm:ss",
                CultureInfo.CurrentCulture));
        StatusText.Text = "";
        CopyButton.IsEnabled = true;
    }

    private void ShowEmptyValues()
    {
        foreach (var value in new[]
                 {
                     CpuValue,
                     CpuidValue,
                     ModelValue,
                     PackageValue,
                     ConfigurationValue,
                     MotherboardVendorValue,
                     MotherboardModelValue,
                     BiosValue,
                     FirmwareValue,
                     SmuValue,
                 })
            value.Text = "—";
        CapturedText.Text = "";
        CopyButton.IsEnabled = false;
    }

    private void SetBusy(bool busy)
    {
        BusyProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RefreshButton.IsEnabled = !busy;
        CopyButton.IsEnabled = !busy && _snapshot is not null;
    }

    private string BuildReport(HardwareInfoSnapshot snapshot)
    {
        var hardware = snapshot.Hardware;
        var lines = new[]
        {
            $"{_viewModel.L["hardware_cpu"]}: {hardware.Cpu}",
            $"{_viewModel.L["hardware_cpuid"]}: {hardware.Cpuid}",
            $"{_viewModel.L["hardware_model"]}: {hardware.Model}",
            $"{_viewModel.L["hardware_package"]}: {hardware.Package}",
            $"{_viewModel.L["hardware_configuration"]}: {hardware.Configuration}",
            $"{_viewModel.L["hardware_mb_vendor"]}: {hardware.MotherboardVendor}",
            $"{_viewModel.L["hardware_mb_model"]}: {hardware.MotherboardModel}",
            $"{_viewModel.L["hardware_bios"]}: {hardware.Bios}",
            $"{_viewModel.L["hardware_firmware"]}: {hardware.Firmware}",
            $"{_viewModel.L["hardware_smu"]}: {hardware.Smu}",
            "",
            _viewModel.L["hardware_info_source"],
            _viewModel.L.Format(
                "hardware_info_captured",
                snapshot.CapturedAtUtc.ToLocalTime().ToString(
                    "yyyy-MM-dd HH:mm:ss",
                    CultureInfo.CurrentCulture)),
        };
        return new StringBuilder().AppendJoin(Environment.NewLine, lines).ToString();
    }
}

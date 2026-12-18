// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.ObjectModel;
using System.Globalization;
using CurveAlign.Infrastructure.Persistence;

namespace CurveAlign.App.Presentation;

internal sealed record DeviceTuningCurveSelection(
    DeviceTuningCurveSeries Series,
    DeviceTuningCurvePoint Point);

internal sealed class DeviceTuningCurveViewModel : ObservableObject, IAsyncDisposable
{
    private readonly MainViewModel _host;
    private readonly CancellationTokenSource _lifetime = new();
    private DeviceTuningCurveResolution? _data;
    private DeviceTuningCurveSelection? _selection;
    private string _statusText;
    private bool _isWorking;
    private bool _isApplying;
    private bool _disposed;

    public DeviceTuningCurveViewModel(MainViewModel host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        L = host.L;
        LoadControls = new ResultApplicationViewModel(host);
        LoadControls.PropertyChanged += LoadControls_PropertyChanged;
        _statusText = L["tuning_curve_loading"];
        RefreshCommand = new AsyncCommand(
            LoadAsync,
            () => !IsWorking,
            host.HandleResultApplicationError);
        ApplyCommand = new AsyncCommand(
            ApplyAsync,
            () => CanApply,
            host.HandleResultApplicationError);
    }

    public Localizer L { get; }
    public ResultApplicationViewModel LoadControls { get; }
    public AsyncCommand RefreshCommand { get; }
    public AsyncCommand ApplyCommand { get; }
    public ObservableCollection<DeviceTuningCurveCoreOffset> SelectedOffsets { get; } = [];
    public DeviceTuningCurveResolution? Data
    {
        get => _data;
        private set
        {
            if (!SetProperty(ref _data, value))
                return;
            RaisePropertyChanged(nameof(CpuModel));
            RaisePropertyChanged(nameof(FmaxSummary));
            RaisePropertyChanged(nameof(ZeroOffsetLegend));
            RaisePropertyChanged(nameof(AlignedLegend));
            RaisePropertyChanged(nameof(AlignedMinus8Legend));
            RaisePropertyChanged(nameof(HasData));
        }
    }
    public DeviceTuningCurveSelection? Selection
    {
        get => _selection;
        private set
        {
            if (!SetProperty(ref _selection, value))
                return;
            SelectedOffsets.Clear();
            if (value is not null)
            {
                foreach (var offset in value.Series.Offsets)
                    SelectedOffsets.Add(offset);
            }
            RaisePropertyChanged(nameof(HasSelection));
            RaisePropertyChanged(nameof(SelectedPhaseText));
            RaisePropertyChanged(nameof(SelectedFmaxText));
            RaisePropertyChanged(nameof(SelectedVoltageText));
            RaisePropertyChanged(nameof(SelectedCoText));
            RaisePropertyChanged(nameof(CanApply));
            ApplyCommand.RaiseCanExecuteChanged();
        }
    }
    public string CpuModel => Data?.CpuModel ?? "—";
    public string FmaxSummary => Data is null
        ? "—"
        : L.Format(
            "tuning_curve_standard_fmax",
            Data.StandardFmaxMhz,
            Data.FmaxStartMhz,
            Data.FmaxEndMhz);
    public string ZeroOffsetLegend => LegendText(
        L["tuning_curve_phase_zero"],
        Data?.CurveSet?.ZeroOffset);
    public string AlignedLegend => LegendText(
        L["tuning_curve_phase_aligned"],
        Data?.CurveSet?.Aligned);
    public string AlignedMinus8Legend => LegendText(
        L["tuning_curve_phase_aligned_minus8"],
        Data?.CurveSet?.AlignedMinus8);
    public string SelectedPhaseText => Selection is null
        ? "—"
        : PhaseText(Selection.Series.Phase);
    public string SelectedFmaxText => Selection is null
        ? "—"
        : $"{Selection.Point.FmaxMhz.ToString(CultureInfo.CurrentCulture)} MHz";
    public string SelectedVoltageText => Selection is null
        ? "—"
        : $"{(Selection.Point.RepresentativeMicrovolts / 1_000_000d).ToString("F4", CultureInfo.CurrentCulture)} V";
    public string SelectedCoText => Selection is null
        ? "—"
        : FormatOffsets(Selection.Series);
    public bool HasData => Data?.CurveSet is not null;
    public bool HasSelection => Selection is not null;
    public bool CanApply =>
        HasSelection &&
        !IsWorking &&
        !IsApplying &&
        _host.ProductionActionsAllowed &&
        _host.DeviceTuningCurveApplicationAvailable &&
        !LoadControls.IsLoadRunning &&
        !LoadControls.IsHeavyLoadRunning &&
        !LoadControls.IsLoadTransitioning &&
        !LoadControls.IsHeavyLoadTransitioning;
    public bool CanUseLoadControls => !IsApplying;
    public bool UsesArcaBackend => _host.DeviceTuningCurveUsesArcaBackend;
    public string ApplyAvailabilityText => !UsesArcaBackend
        ? L["tuning_curve_legacy_disabled"]
        : _host.DeviceTuningCurveApplicationAvailable
            ? L["tuning_curve_apply_hint"]
            : L["tuning_curve_fmax_unavailable"];
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }
    public bool IsWorking
    {
        get => _isWorking;
        private set
        {
            if (!SetProperty(ref _isWorking, value))
                return;
            RaisePropertyChanged(nameof(CanApply));
            RefreshCommand.RaiseCanExecuteChanged();
            ApplyCommand.RaiseCanExecuteChanged();
        }
    }
    public bool IsApplying
    {
        get => _isApplying;
        private set
        {
            if (!SetProperty(ref _isApplying, value))
                return;
            LoadControls.ExternalOperationBusy = value;
            RaisePropertyChanged(nameof(CanUseLoadControls));
            RaisePropertyChanged(nameof(CanApply));
            ApplyCommand.RaiseCanExecuteChanged();
        }
    }

    public Task InitializeAsync() => LoadAsync();

    internal void SelectPoint(
        DeviceTuningCurveSeries series,
        DeviceTuningCurvePoint point)
    {
        var curveSet = Data?.CurveSet;
        if (_disposed || IsWorking || curveSet is null)
            return;
        var isCurrentSeries = ReferenceEquals(series, curveSet.ZeroOffset) ||
                              ReferenceEquals(series, curveSet.Aligned) ||
                              ReferenceEquals(series, curveSet.AlignedMinus8);
        if (!isCurrentSeries || !series.Points.Any(candidate => ReferenceEquals(candidate, point)))
            return;
        Selection = new DeviceTuningCurveSelection(series, point);
        StatusText = L["tuning_curve_selected"];
    }

    private async Task LoadAsync()
    {
        if (_disposed)
            return;
        IsWorking = true;
        Selection = null;
        Data = null;
        StatusText = L["tuning_curve_loading"];
        try
        {
            Data = await _host.LoadDeviceTuningCurvesAsync(_lifetime.Token);
            StatusText = Data.CurveSet is null
                ? L["tuning_curve_no_data"]
                : $"{L["tuning_curve_ready"]}   {Data.CompletedAt?.ToLocalTime():g}";
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception exception)
        {
            Data = null;
            StatusText = L.Format("tuning_curve_error", exception.Message);
        }
        finally
        {
            IsWorking = false;
        }
    }

    private async Task ApplyAsync()
    {
        var selected = Selection;
        if (selected is null)
            return;
        IsApplying = true;
        IsWorking = true;
        try
        {
            var offsets = selected.Series.Offsets.ToDictionary(
                offset => offset.CoreIndex,
                offset => offset.Offset);
            if (await _host.ApplyDeviceTuningConfigurationAsync(
                    offsets,
                    selected.Point.FmaxMhz,
                    selected.Series.Phase,
                    CancellationToken.None,
                    LoadControls.NotifyHardwareConfigurationVerified))
            {
                StatusText = L["tuning_curve_apply_complete"];
            }
        }
        finally
        {
            IsWorking = false;
            IsApplying = false;
        }
    }

    private void LoadControls_PropertyChanged(
        object? sender,
        System.ComponentModel.PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName is
            nameof(ResultApplicationViewModel.IsLoadRunning) or
            nameof(ResultApplicationViewModel.IsHeavyLoadRunning) or
            nameof(ResultApplicationViewModel.IsLoadTransitioning) or
            nameof(ResultApplicationViewModel.IsHeavyLoadTransitioning))
        {
            RaisePropertyChanged(nameof(CanApply));
            ApplyCommand.RaiseCanExecuteChanged();
        }
    }

    private static string LegendText(
        string phase,
        DeviceTuningCurveSeries? series) =>
        series is null ? phase : $"{phase} · {FormatOffsets(series)}";

    private static string FormatOffsets(DeviceTuningCurveSeries series)
    {
        var minimum = series.Offsets.Min(offset => offset.Offset);
        var maximum = series.Offsets.Max(offset => offset.Offset);
        return minimum == maximum
            ? $"CO {minimum.ToString(CultureInfo.CurrentCulture)}"
            : $"CO {minimum.ToString(CultureInfo.CurrentCulture)}…" +
              maximum.ToString(CultureInfo.CurrentCulture);
    }

    private string PhaseText(string phase) => L[
        phase switch
        {
            CurveGrid.ZeroOffsetPhase => "tuning_curve_phase_zero",
            CurveGrid.AlignedPhase => "tuning_curve_phase_aligned",
            CurveGrid.AlignedMinus8Phase =>
                "tuning_curve_phase_aligned_minus8",
            _ => "tuning_curve_phase_unknown",
        }];

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        _lifetime.Cancel();
        while (IsWorking)
            await Task.Delay(TimeSpan.FromMilliseconds(25));
        LoadControls.PropertyChanged -= LoadControls_PropertyChanged;
        await LoadControls.DisposeAsync();
        _lifetime.Dispose();
        GC.SuppressFinalize(this);
    }
}

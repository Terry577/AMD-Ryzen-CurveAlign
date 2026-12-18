// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Persistence;

namespace CurveAlign.App.Presentation;

internal sealed class SiliconQualityCurveViewModel : ObservableObject, IDisposable
{
    private readonly MainViewModel _host;
    private readonly CancellationTokenSource _lifetime = new();
    private SiliconQualityCurveResolution? _data;
    private string _statusText;
    private bool _isLoading;
    private bool _disposed;

    public SiliconQualityCurveViewModel(MainViewModel host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        L = host.L;
        _statusText = L["silicon_quality_loading"];
        RefreshCommand = new AsyncCommand(
            LoadAsync,
            () => !IsLoading,
            exception => StatusText = L.Format(
                "silicon_quality_error",
                exception.Message));
    }

    public Localizer L { get; }
    public AsyncCommand RefreshCommand { get; }
    public SiliconQualityCurveResolution? Data
    {
        get => _data;
        private set
        {
            if (!SetProperty(ref _data, value))
                return;
            RaisePropertyChanged(nameof(AllowExchange));
            RaisePropertyChanged(nameof(CpuModel));
            RaisePropertyChanged(nameof(FmaxSummary));
        }
    }
    public string CpuModel => Data?.CpuModel ?? "—";
    public string FmaxSummary => Data is null
        ? "—"
        : L.Format(
            "silicon_quality_standard_fmax",
            Data.StandardFmaxMhz,
            Data.FmaxStartMhz,
            Data.FmaxEndMhz);
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }
    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
            {
                RefreshCommand.RaiseCanExecuteChanged();
                RaisePropertyChanged(nameof(AllowExchange));
            }
        }
    }

    public bool AllowExchange => !_host.IsScreenshotMode && !_disposed && !IsLoading && Data is not null;

    public System.Collections.ObjectModel.ObservableCollection<ImportedReference> References { get; } = [];

    private void ReloadReferences()
    {
        References.Clear();
        if (Data is null || _host.IsScreenshotMode)
            return;
        foreach (var item in LocalHistory.References(Data))
            References.Add(item);
    }

    public ImportedReference? CompareReference(string path)
    {
        if (!AllowExchange || Data is null)
            return null;
        var entry = LocalHistory.AddReference(path, Data);
        ReloadReferences();
        return References.Single(item => item.Digest == entry.Digest);
    }

    public void ShowReference(ImportedReference? entry)
    {
        if (Data is null)
            return;
        Data = Data with { Reference = entry is null ? null : new SiliconQualityCurveSeries(entry.Curve.Points) };
        if (entry is not null)
            StatusText = L.Language == UiLanguage.ZhCn
                ? $"紫色为只读参考 · 导入于 {entry.ImportedAt.ToLocalTime():g} · 17 点。刷新可隐藏，不参与本机统计或应用。"
                : $"Read-only reference in purple · imported {entry.ImportedAt.ToLocalTime():g} · 17 points. Refresh to hide. Excluded from local statistics and settings.";
    }

    public Task InitializeAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        if (_disposed)
            return;
        IsLoading = true;
        StatusText = L["silicon_quality_loading"];
        try
        {
            Data = await _host.LoadSiliconQualityCurvesAsync(_lifetime.Token);
            ReloadReferences();
            StatusText = Data.SampleCount == 1
                ? L.Language == UiLanguage.ZhCn
                    ? $"本机仅有一次完整测量（{Data.LatestAt?.ToLocalTime():g}），尚无历史对照。"
                    : $"One local measurement ({Data.LatestAt?.ToLocalTime():g}). More runs are needed for comparison."
                : Data.Best is null
                ? L["silicon_quality_no_population"]
                : Data.Current is null
                    ? L["silicon_quality_no_current"]
                    : Data.LatestAt is null ? L["silicon_quality_hint"]
                    : L.Format("silicon_quality_ready", Data.SampleCount, Data.LatestAt.Value.ToLocalTime());
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception exception)
        {
            Data = null;
            StatusText = L.Format("silicon_quality_error", exception.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}

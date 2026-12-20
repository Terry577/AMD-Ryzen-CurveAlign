// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.ObjectModel;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Presentation;

public sealed record ChoiceItem<T>(T Value, string Label);

public sealed class SensorOption(
    string sensorId,
    string hardwareId,
    string hardwareName,
    string sensorName,
    double? currentVoltageV) : ObservableObject
{
    public string SensorId { get; } = sensorId;
    public string HardwareId { get; } = hardwareId;
    public string HardwareName { get; } = hardwareName;
    public string SensorName { get; } = sensorName;
    public double? CurrentVoltageV { get; } = currentVoltageV;
    public string VoltageText => CurrentVoltageV is null ? "—" : $"{CurrentVoltageV:F4} V";
    public string DisplayName
    {
        get
        {
            return string.IsNullOrWhiteSpace(HardwareName)
                ? $"{SensorName}    {VoltageText}"
                : $"{SensorName}    {VoltageText}    {HardwareName}";
        }
    }
}

public sealed class CoreResultRow : ObservableObject
{
    private int _rank;
    private string _type = "";
    private string _baseType = "";
    private int _currentCo;
    private int? _testCo;
    private double? _measuredVoltage;
    private double? _referenceVoltage;
    private double? _voltageDelta;
    private string _status = "";

    public required int CoreId { get; init; }
    public int CcdId { get; init; }
    public int Rank { get => _rank; set => SetProperty(ref _rank, value); }
    public string Type { get => _type; set => SetProperty(ref _type, value); }
    public string BaseType => _baseType;
    public int CurrentCo { get => _currentCo; set => SetProperty(ref _currentCo, value); }
    public int? TestCo { get => _testCo; set => SetProperty(ref _testCo, value); }
    public double? MeasuredVoltage
    {
        get => _measuredVoltage;
        set
        {
            if (SetProperty(ref _measuredVoltage, value))
                RaisePropertyChanged(nameof(MeasuredVoltageText));
        }
    }
    public double? ReferenceVoltage
    {
        get => _referenceVoltage;
        set
        {
            if (SetProperty(ref _referenceVoltage, value))
                RaisePropertyChanged(nameof(ReferenceVoltageText));
        }
    }
    public double? VoltageDelta
    {
        get => _voltageDelta;
        set
        {
            if (SetProperty(ref _voltageDelta, value))
                RaisePropertyChanged(nameof(VoltageDeltaText));
        }
    }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public Dictionary<string, string> Profiles { get; } = new(StringComparer.Ordinal);
    public string MeasuredVoltageText => MeasuredVoltage is null ? "—" : $"{MeasuredVoltage:F4} V";
    public string ReferenceVoltageText => ReferenceVoltage is null ? "—" : $"{ReferenceVoltage:F4} V";
    public string VoltageDeltaText => VoltageDelta is null ? "—" : $"{VoltageDelta * 1000:+0.0;-0.0;+0.0} mV";

    public void SetBaseType(string value)
    {
        _baseType = value;
        Type = value;
    }

    public void MarkAsReference(string referenceLabel) =>
        Type = $"{_baseType}  {referenceLabel}";

    public void ClearReference() => Type = _baseType;

    public void SetProfile(string header, int offset)
    {
        Profiles[header] = offset.ToString(System.Globalization.CultureInfo.InvariantCulture);
        RaisePropertyChanged(nameof(Profiles));
        RaisePropertyChanged("Item[]");
    }
}

public sealed record CalculationChoice(bool MeasureCurves, bool UseStandardFmaxOnSuccess);

public interface IUserInteraction
{
    Task<bool> ConfirmAsync(string message, string title, CancellationToken cancellationToken = default);
    Task<bool?> NextProfileAsync(string message, string title, CancellationToken token);
    Task<CalculationChoice?> ConfirmCalculationAsync(
        string message, string title, bool measure, string description,
        int initialFmaxMhz, int standardFmaxMhz);
    Task<bool> RequirePhraseAsync(string prompt, string phrase, string title);
    Task ShowInformationAsync(string message, string title);
    Task ShowErrorAsync(string message, string title);
    void OpenFolder(string path);
}

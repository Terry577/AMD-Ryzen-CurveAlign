// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Domain;
using System.Text.Json.Serialization;

namespace CurveAlign.Core.Configuration;

public static class ProductLimits
{
    // The SMU can report pre-existing positive Curve Optimizer values even
    // though CurveAlign only calculates and applies non-positive targets.
    // Keep the hardware transport range separate so a session can preserve
    // and restore the exact state that existed before it started.
    public const int MinimumHardwareCoOffset = -50;
    public const int MaximumHardwareCoOffset = 50;
    public const int MinimumApplicableCoOffset = -50;
    public const int MaximumApplicableCoOffset = 0;
    public const int MinimumCoOffset = MinimumApplicableCoOffset;
    public const int MaximumCoOffset = MaximumApplicableCoOffset;
    public const int OffsetStep = -1;
    public const int MinimumFmaxMhz = 1_000;
    public const int FmaxStepMhz = 25;
    // 0xFFFFF is the transport field width, not a credible processor clock.
    // Enforce the independent write limit even if a calculation returns malformed data.
    public const int MaximumFmaxMhz = 10_000;
    public const int MaximumSamplesPerVoltageWindow = 512;
    public const double InternalMemoryAllocationPercent = 5.0;
}

public sealed record AlgorithmSettings
{
    public int MinimumOffset { get; init; } = -30;
    public int MaximumOffset { get; init; }
    public int OffsetStep { get; init; } = -1;
    public double VoltageToleranceV { get; init; } = 0.003;
    public TimeSpan SettleTime { get; init; } = TimeSpan.FromSeconds(1.5);
    public TimeSpan SampleWindow { get; init; } = TimeSpan.FromSeconds(3);
    public int MinimumValidSamples { get; init; } = 15;
    public double MaximumSampleStandardDeviationV { get; init; } = 1.0;
    public int MeasurementRetryCount { get; init; }
    public bool UseMeasuredRanking { get; init; }
    public bool EnableVoltageLimitTest { get; init; }

    public void Validate()
    {
        if (MinimumOffset is < ProductLimits.MinimumCoOffset or >= 0)
            throw new ArgumentOutOfRangeException(nameof(MinimumOffset));
        if (MaximumOffset != 0 || OffsetStep != -1)
            throw new ArgumentException("CO maximum and step are mandatory safety invariants.");
        if (!double.IsFinite(VoltageToleranceV) ||
            VoltageToleranceV <= 0 ||
            SettleTime < TimeSpan.Zero ||
            SampleWindow <= TimeSpan.Zero ||
            MinimumValidSamples < 2 ||
            !double.IsFinite(MaximumSampleStandardDeviationV) ||
            MaximumSampleStandardDeviationV <= 0 ||
            MeasurementRetryCount < 0)
            throw new ArgumentException("Invalid measurement settings.");
    }
}

public sealed record SamplingSettings
{
    public TimeSpan TargetInterval { get; init; } = TimeSpan.FromMilliseconds(150);
    public TimeSpan StaleAfter { get; init; } = TimeSpan.FromMilliseconds(500);
    public int MaximumConsecutiveStaleSamples { get; init; } = 3;

    public void Validate()
    {
        if (TargetInterval <= TimeSpan.Zero ||
            StaleAfter <= TimeSpan.Zero ||
            MaximumConsecutiveStaleSamples < 1)
            throw new ArgumentException("Invalid sampling timing settings.");
    }
}

public sealed record ProductSettings
{
    [JsonPropertyName("selected_sensor_id")]
    public string SelectedSensorId { get; init; } = "";
    [JsonPropertyName("selected_hardware_id")]
    public string SelectedHardwareId { get; init; } = "";
    [JsonPropertyName("selected_sensor_name")]
    public string SelectedSensorName { get; init; } = "";
    [JsonPropertyName("core_ranking")]
    public IReadOnlyList<int> CoreRanking { get; init; } = [];
    [JsonPropertyName("ranking_environment_id")]
    public string RankingEnvironmentId { get; init; } = "";
    [JsonPropertyName("sampling_preset")]
    public SamplingPreset SamplingPreset { get; init; } = SamplingPreset.Fast;
    [JsonPropertyName("sample_interval_ms")]
    public int SampleIntervalMilliseconds { get; init; } = 100;
    [JsonPropertyName("settle_time_seconds")]
    public double SettleTimeSeconds { get; init; } = 0.5;
    [JsonPropertyName("sample_window_seconds")]
    public double SampleWindowSeconds { get; init; } = 1.5;
    [JsonPropertyName("voltage_tolerance_v")]
    public double VoltageToleranceV { get; init; } = 0.003;
    [JsonPropertyName("use_internal_workload")]
    public bool UseInternalWorkload { get; init; } = true;
    [JsonPropertyName("use_measured_ranking")]
    public bool UseMeasuredRanking { get; init; }
    [JsonPropertyName("apply_saved_configuration_at_startup")]
    public bool ApplySavedConfigurationAtStartup { get; init; }
    [JsonPropertyName("apply_fmax_at_startup")]
    public bool ApplyFmaxAtStartup { get; init; }
    [JsonPropertyName("measure_curve_sweep")]
    public bool MeasureCurveSweep { get; init; }
    [JsonPropertyName("enable_voltage_limit_test")]
    public bool EnableVoltageLimitTest { get; init; }
    [JsonPropertyName("co_floor_preset")]
    public CoFloorPreset CoFloorPreset { get; init; } = CoFloorPreset.Medium;
    [JsonPropertyName("minimum_co_offset")]
    public int MinimumCoOffset { get; init; } = -40;
    [JsonPropertyName("smu_backend")]
    public SmuBackendKind SmuBackend { get; init; } = SmuBackendKind.Arca;
    [JsonPropertyName("voltage_source")]
    public VoltageSourceKind VoltageSource { get; init; } = VoltageSourceKind.Smu;
    [JsonPropertyName("ui_language")]
    public UiLanguage UiLanguage { get; init; } = UiLanguage.System;
    [JsonPropertyName("advanced_mode_enabled")]
    public bool AdvancedModeEnabled { get; init; }
    public void Validate()
    {
        if (SelectedSensorId is null ||
            SelectedHardwareId is null ||
            SelectedSensorName is null ||
            CoreRanking is null ||
            RankingEnvironmentId is null)
            throw new ArgumentException("Settings text and collection values cannot be null.");
        if (CoreRanking.Count != CoreRanking.Distinct().Count() || CoreRanking.Any(id => id < 0))
            throw new ArgumentException("Core ranking must contain unique non-negative IDs.");
        if (RankingEnvironmentId.Length != 0 &&
            (RankingEnvironmentId.Length != 64 ||
             RankingEnvironmentId.Any(character => !Uri.IsHexDigit(character))))
            throw new ArgumentException(
                "Ranking environment ID must be an empty value or a SHA-256 digest.");
        if (MinimumCoOffset is < ProductLimits.MinimumCoOffset or >= 0)
            throw new ArgumentOutOfRangeException(nameof(MinimumCoOffset));
        if (SampleIntervalMilliseconds is < 10 or > 5000)
            throw new ArgumentOutOfRangeException(nameof(SampleIntervalMilliseconds));
        if (!double.IsFinite(SettleTimeSeconds) ||
            SettleTimeSeconds is < 0 or > 60)
            throw new ArgumentOutOfRangeException(nameof(SettleTimeSeconds));
        if (!double.IsFinite(SampleWindowSeconds) ||
            SampleWindowSeconds is <= 0 or > 120)
            throw new ArgumentOutOfRangeException(nameof(SampleWindowSeconds));
        var derivedSampleCount = checked((int)Math.Ceiling(
            SampleWindowSeconds * 1_000d / SampleIntervalMilliseconds) + 1);
        if (derivedSampleCount > ProductLimits.MaximumSamplesPerVoltageWindow)
            throw new ArgumentOutOfRangeException(
                nameof(SampleWindowSeconds),
                "The sampling window and interval produce too many samples.");
        if (!double.IsFinite(VoltageToleranceV) ||
            VoltageToleranceV is <= 0 or > 0.1)
            throw new ArgumentOutOfRangeException(nameof(VoltageToleranceV));
    }


    public AlgorithmSettings ToAlgorithmSettings() => new()
    {
        MinimumOffset = MinimumCoOffset,
        VoltageToleranceV = VoltageToleranceV,
        SettleTime = TimeSpan.FromSeconds(SettleTimeSeconds),
        SampleWindow = TimeSpan.FromSeconds(SampleWindowSeconds),
        MinimumValidSamples = Math.Max(2, (int)(SampleWindowSeconds * 1000 / SampleIntervalMilliseconds)),
        EnableVoltageLimitTest = EnableVoltageLimitTest,
        UseMeasuredRanking = UseMeasuredRanking,
    };

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822",
        Justification = "The configuration-specific API intentionally has the same instance shape.")]
    public SamplingSettings ToSamplingSettings() => new()
    {
        TargetInterval = TimeSpan.FromMilliseconds(SampleIntervalMilliseconds),
    };
}

public static class SamplingProfiles
{
    public static (int IntervalMs, double SettleSeconds, double WindowSeconds, double ToleranceV)
        Get(SamplingPreset preset) => preset switch
        {
            SamplingPreset.Fast => (100, 0.5, 1.5, 0.003),
            SamplingPreset.Standard => (100, 0.5, 3.0, 0.003),
            SamplingPreset.Precise => (100, 0.5, 4.0, 0.002),
            _ => throw new ArgumentException("Custom sampling values are stored directly."),
        };

    public static ProductSettings NormalizePreset(ProductSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.SamplingPreset == SamplingPreset.Custom)
            return settings;
        var profile = Get(settings.SamplingPreset);
        if (settings.SampleIntervalMilliseconds == profile.IntervalMs &&
            settings.SettleTimeSeconds == profile.SettleSeconds &&
            settings.SampleWindowSeconds == profile.WindowSeconds &&
            settings.VoltageToleranceV == profile.ToleranceV)
        {
            return settings;
        }
        return settings with
        {
            SampleIntervalMilliseconds = profile.IntervalMs,
            SettleTimeSeconds = profile.SettleSeconds,
            SampleWindowSeconds = profile.WindowSeconds,
            VoltageToleranceV = profile.ToleranceV,
        };
    }

    public static int CoFloor(CoFloorPreset preset) => preset switch
    {
        CoFloorPreset.Low => -30,
        CoFloorPreset.Medium => -40,
        CoFloorPreset.High => -50,
        _ => throw new ArgumentException("Custom CO floor is stored directly."),
    };
}

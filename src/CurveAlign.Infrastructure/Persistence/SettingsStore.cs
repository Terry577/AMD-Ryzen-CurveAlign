// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CurveAlign.Core;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Persistence;

[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "Per-path gates intentionally live for the process lifetime so all SettingsStore instances serialize the same protected file.")]
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = CreateOptions();
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> PathGates =
        new(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
    private readonly string _path;
    private readonly SemaphoreSlim _gate;

    public SettingsStore(string path)
    {
        _path = Path.GetFullPath(path);
        _gate = PathGates.GetOrAdd(_path, static _ => new SemaphoreSlim(1, 1));
    }

    public static ProductSettings ImportPreferences(string path, ProductSettings current,
        IReadOnlyList<int>? currentCores = null, string? environment = null,
        IReadOnlyList<(string SensorId, string HardwareId, string Name)>? sensors = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        var root = JsonNode.Parse(LocalExchange.ReadBounded(path, 1024 * 1024)) as JsonObject
            ?? throw new InvalidDataException("Expected a settings file.");
        var allowed = new JsonObject();
        foreach (var name in new[] { "ui_language", "smu_backend", "voltage_source", "sampling_preset",
            "sample_interval_ms", "sample_window_seconds", "settle_time_seconds", "voltage_tolerance_v",
            "co_floor_preset", "minimum_co_offset", "use_measured_ranking", "use_internal_workload",
            "enable_voltage_limit_test" })
        {
            if (root.TryGetPropertyValue(name, out var value) && value is not null)
                allowed.Add(name, value.DeepClone());
        }
        // Rebind only an exact permutation of the current physical cores. Discard old installation IDs.
        if (currentCores is { Count: > 0 } && LocalPaths.ValidKey(environment) &&
            root["core_ranking"] is JsonArray rank && rank.Count == currentCores.Count &&
            rank.Deserialize<int[]>(JsonOptions) is { } list && list.Order().SequenceEqual(currentCores.Order()))
        {
            allowed.Add("core_ranking", rank.DeepClone());
            allowed.Add("ranking_environment_id", environment);
        }
        var source = allowed["voltage_source"]?.Deserialize<VoltageSourceKind>(JsonOptions) ?? current.VoltageSource;
        var backend = allowed["smu_backend"]?.Deserialize<SmuBackendKind>(JsonOptions) ?? current.SmuBackend;
        if (sensors is not null && source == current.VoltageSource && backend == current.SmuBackend)
        {
            foreach (var sensor in sensors)
            {
                if (sensor.SensorId != root["selected_sensor_id"]?.GetValue<string>() ||
                    sensor.HardwareId != root["selected_hardware_id"]?.GetValue<string>() ||
                    sensor.Name != root["selected_sensor_name"]?.GetValue<string>())
                    continue;
                allowed.Add("selected_sensor_id", sensor.SensorId);
                allowed.Add("selected_hardware_id", sensor.HardwareId);
                allowed.Add("selected_sensor_name", sensor.Name);
                break;
            }
        }
        if (allowed.Count == 0)
            throw new InvalidDataException("No compatible settings.");
        var merged = JsonSerializer.SerializeToNode(current, JsonOptions)!.AsObject();
        foreach (var pair in allowed)
            merged[pair.Key] = pair.Value!.DeepClone();
        var imported = merged.Deserialize<ProductSettings>(JsonOptions) ?? throw new InvalidDataException();
        imported.Validate();
        return imported;
    }

    public async Task<ProductSettings> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await LoadCoreAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<ProductSettings> LoadCoreAsync(CancellationToken cancellationToken)
    {
        MachineOnlyFileAcl.RejectReparsePoints(_path);
        if (!File.Exists(_path))
            return new ProductSettings();
        try
        {
            var json = await File.ReadAllBytesAsync(_path, cancellationToken);
            var root = JsonNode.Parse(json) as JsonObject ??
                       throw new JsonException("Settings must be a JSON object.");
            // v0.7.2 persisted the removed Dry Run
            // selection. Ignore only that known legacy member before applying
            // the normal strict unknown-member policy to every other field.
            if (root.TryGetPropertyValue(
                    "hardware_mode_enabled",
                    out var legacyHardwareMode))
            {
                if (legacyHardwareMode is not JsonValue legacyValue ||
                    !legacyValue.TryGetValue<bool>(out _))
                {
                    throw new JsonException(
                        "Legacy hardware_mode_enabled must be a Boolean value.");
                }
                root.Remove("hardware_mode_enabled");
            }
            var settings = root.Deserialize<ProductSettings>(JsonOptions) ??
                           new ProductSettings();
            settings.Validate();
            return settings;
        }
        catch (Exception exception) when (
            exception is JsonException or ArgumentException or IOException)
        {
            throw new InvalidDataException($"Could not load settings: {exception.Message}", exception);
        }
    }

    public async Task SaveAsync(ProductSettings settings, CancellationToken cancellationToken)
    {
        settings.Validate();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var directory = Path.GetDirectoryName(_path)!;
            MachineOnlyFileAcl.RejectReparsePoints(directory);
            Directory.CreateDirectory(directory);
            MachineOnlyFileAcl.RejectReparsePoints(directory);
            if (File.Exists(_path))
                MachineOnlyFileAcl.RejectReparsePoints(_path);
            var temporary = Path.Combine(
                directory,
                $".{Path.GetFileName(_path)}.{Guid.NewGuid():N}.tmp");
            try
            {
                MachineOnlyFileAcl.RejectReparsePoints(directory);
                await using (var stream = new FileStream(
                                 temporary,
                                 FileMode.CreateNew,
                                 FileAccess.Write,
                                 FileShare.None,
                                 4096,
                                 FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await JsonSerializer.SerializeAsync(
                        stream,
                        settings,
                        JsonOptions,
                        cancellationToken);
                    await stream.WriteAsync("\n"u8.ToArray(), cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }
                MachineOnlyFileAcl.RejectReparsePoints(directory);
                MachineOnlyFileAcl.RejectReparsePoints(temporary);
                if (File.Exists(_path))
                    MachineOnlyFileAcl.RejectReparsePoints(_path);
                File.Move(temporary, _path, overwrite: true);
                MachineOnlyFileAcl.RejectReparsePoints(_path);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    MachineOnlyFileAcl.RejectReparsePoints(temporary);
                    File.Delete(temporary);
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            WriteIndented = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };
        options.Converters.Add(new ProductEnumConverterFactory());
        return options;
    }

    private sealed class ProductEnumConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsEnum &&
            typeToConvert.Namespace == typeof(UiLanguage).Namespace;

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            var converterType = typeof(ProductEnumConverter<>).MakeGenericType(typeToConvert);
            return (JsonConverter)Activator.CreateInstance(converterType)!;
        }
    }

    private sealed class ProductEnumConverter<TEnum> : JsonConverter<TEnum>
        where TEnum : struct, Enum
    {
        public override TEnum Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options)
        {
            var text = reader.GetString() ??
                       throw new JsonException($"Missing {typeof(TEnum).Name} value.");
            foreach (var value in Enum.GetValues<TEnum>())
            {
                if (string.Equals(ToWireValue(value), text, StringComparison.OrdinalIgnoreCase))
                    return value;
            }
            throw new JsonException($"Unknown {typeof(TEnum).Name} value {text}.");
        }

        public override void Write(
            Utf8JsonWriter writer,
            TEnum value,
            JsonSerializerOptions options) =>
            writer.WriteStringValue(ToWireValue(value));

        private static string ToWireValue(TEnum value)
        {
            if (value is UiLanguage language)
                return language switch
                {
                    UiLanguage.ZhCn => "zh_CN",
                    UiLanguage.English => "en",
                    _ => "system",
                };
            var name = value.ToString();
            return string.Concat(name.Select((character, index) =>
                index > 0 && char.IsUpper(character)
                    ? "_" + char.ToLowerInvariant(character)
                    : char.ToLowerInvariant(character).ToString()));
        }
    }
}

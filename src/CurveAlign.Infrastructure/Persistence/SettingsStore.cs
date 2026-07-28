using System.Text.Json;
using System.Text.Json.Serialization;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Persistence;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = CreateOptions();
    private readonly string _path;

    public SettingsStore(string path) => _path = Path.GetFullPath(path);

    public async Task<ProductSettings> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
            return new ProductSettings();
        try
        {
            await using var stream = File.OpenRead(_path);
            var settings = await JsonSerializer.DeserializeAsync<ProductSettings>(
                               stream,
                               JsonOptions,
                               cancellationToken)
                           ?? new ProductSettings();
            settings.Validate();
            return settings with { HardwareModeEnabled = false };
        }
        catch (Exception exception) when (
            exception is JsonException or ArgumentException or IOException)
        {
            throw new InvalidDataException($"Could not load settings: {exception.Message}", exception);
        }
    }

    public async Task SaveAsync(ProductSettings settings, CancellationToken cancellationToken)
    {
        var safe =
            settings with { HardwareModeEnabled = false };
        safe.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        await using (var stream = new FileStream(
                         temporary,
                         FileMode.Create,
                         FileAccess.Write,
                         FileShare.None,
                         4096,
                         FileOptions.Asynchronous))
        {
            await JsonSerializer.SerializeAsync(stream, safe, JsonOptions, cancellationToken);
            await stream.WriteAsync("\n"u8.ToArray(), cancellationToken);
        }
        File.Move(temporary, _path, overwrite: true);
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

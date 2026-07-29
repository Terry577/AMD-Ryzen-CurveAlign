using System.Text.Json;
using CurveAlign.Infrastructure.Smu;

namespace CurveAlign.Infrastructure.Persistence;

public sealed class HardwareInfoStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition =
            System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _path;

    public HardwareInfoStore(string path) => _path = Path.GetFullPath(path);

    public async Task<HardwareInfoSnapshot?> LoadAsync(
        CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
            return null;
        try
        {
            await using var stream = File.OpenRead(_path);
            var snapshot = await JsonSerializer.DeserializeAsync<HardwareInfoSnapshot>(
                stream,
                JsonOptions,
                cancellationToken);
            if (snapshot is null)
                throw new InvalidDataException("Hardware information cache is empty.");
            snapshot.Validate();
            return snapshot;
        }
        catch (Exception exception) when (
            exception is JsonException or IOException or ArgumentException)
        {
            throw new InvalidDataException(
                $"Could not load hardware information: {exception.Message}",
                exception);
        }
    }

    public async Task SaveAsync(
        HardwareInfoSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        snapshot.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = $"{_path}.{Guid.NewGuid():N}.tmp";
        try
        {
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
                    snapshot,
                    JsonOptions,
                    cancellationToken);
                await stream.WriteAsync("\n"u8.ToArray(), cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}

public sealed class HardwareInfoCache(
    HardwareInfoStore store,
    IHardwareInfoProvider provider)
{
    public HardwareInfoSnapshot? Current { get; private set; }

    public async Task<HardwareInfoSnapshot?> LoadAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            Current = await store.LoadAsync(cancellationToken);
        }
        catch (InvalidDataException)
        {
            Current = null;
        }
        return Current;
    }

    public async Task<HardwareInfoSnapshot?> EnsureCurrentAsync(
        bool captureAllowed,
        CancellationToken cancellationToken)
    {
        return await EnsureCurrentAsync(
            captureAllowed,
            expectedDeviceId: null,
            cancellationToken);
    }

    public async Task<HardwareInfoSnapshot?> EnsureCurrentAsync(
        bool captureAllowed,
        string? expectedDeviceId,
        CancellationToken cancellationToken)
    {
        var existing = await LoadAsync(cancellationToken);
        var identityMatches =
            expectedDeviceId is null ||
            string.Equals(
                existing?.DeviceId,
                expectedDeviceId,
                StringComparison.OrdinalIgnoreCase);
        if (existing?.IsCurrent == true && identityMatches)
            return existing;
        if (!captureAllowed)
            return identityMatches ? existing : null;
        return await RefreshAsync(expectedDeviceId, cancellationToken);
    }

    public async Task<HardwareInfoSnapshot> RefreshAsync(
        CancellationToken cancellationToken)
    {
        return await RefreshAsync(
            deviceId: null,
            cancellationToken);
    }

    public async Task<HardwareInfoSnapshot> RefreshAsync(
        string? deviceId,
        CancellationToken cancellationToken)
    {
        var candidate = await provider.CaptureAsync(cancellationToken) with
        {
            DeviceId = deviceId,
        };
        await store.SaveAsync(candidate, cancellationToken);
        Current = candidate;
        return candidate;
    }

    public async Task ClearDeviceBindingAsync(
        CancellationToken cancellationToken)
    {
        var existing = Current ?? await LoadAsync(cancellationToken);
        if (existing?.DeviceId is null)
            return;
        var unbound = existing with { DeviceId = null };
        await store.SaveAsync(unbound, cancellationToken);
        Current = unbound;
    }
}

// SPDX-License-Identifier: GPL-3.0-only
using System.Security.Cryptography;
using System.Text.Json;
using CurveAlign.Core;
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Persistence;

/// <summary>Protects the last applied or boot snapshot, each in a separate file.</summary>
public sealed class LastAppliedConfigurationStore
{
    private const int CurrentCacheSchemaVersion = 1;
    private const int MaximumProtectedCacheBytes = 1024 * 1024;
    private static readonly byte[] CacheMagic =
        "CURVEALIGN-LOCAL-BOOT\0\x01"u8.ToArray();
    private static readonly JsonSerializerOptions JsonOptions = new(
        JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };
    private readonly string _path;
    private readonly IMachineDataProtector _protector;
    private readonly Action<string> _applyAcl;

    public LastAppliedConfigurationStore(string path)
        : this(
            path,
            new WindowsDpapiMachineDataProtector(
                "CurveAlign/local-last-applied-configuration-cache/v1"u8),
            MachineOnlyFileAcl.Apply)
    {
    }

    internal LastAppliedConfigurationStore(
        string path,
        IMachineDataProtector protector,
        Action<string> applyAcl)
    {
        _path = Path.GetFullPath(path);
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        _applyAcl = applyAcl ?? throw new ArgumentNullException(nameof(applyAcl));
    }

    public async Task<AppliedConfiguration?> LoadAsync(
        CancellationToken cancellationToken)
    {
        MachineOnlyFileAcl.RejectReparsePoints(_path);
        if (!File.Exists(_path))
            return null;

        try
        {
            var fileLength = new FileInfo(_path).Length;
            if (fileLength <= CacheMagic.Length ||
                fileLength > MaximumProtectedCacheBytes)
            {
                throw new InvalidDataException(
                    "The last-applied configuration cache size is invalid.");
            }

            var protectedBytes = await File.ReadAllBytesAsync(_path, cancellationToken);
            if (!protectedBytes.AsSpan(0, CacheMagic.Length).SequenceEqual(CacheMagic))
            {
                throw new InvalidDataException(
                    "The last-applied configuration cache header is invalid.");
            }

            var plaintext = _protector.Unprotect(
                protectedBytes.AsSpan(CacheMagic.Length));
            try
            {
                var cache = JsonSerializer.Deserialize<CachedLastAppliedConfiguration>(
                                plaintext,
                                JsonOptions) ??
                            throw new InvalidDataException(
                                "The last-applied configuration cache is empty.");
                if (cache.CacheSchemaVersion != CurrentCacheSchemaVersion || cache.Configuration is null)
                    throw new InvalidDataException("Unsupported local boot snapshot.");
                return ApplicationConfigStore.Validate(cache.Configuration);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
        catch (Exception exception) when (
            exception is JsonException or
                ArgumentException or
                IOException or
                CryptographicException or
                PlatformNotSupportedException)
        {
            throw new InvalidDataException(
                "Could not load the last-applied configuration: " +
                exception.Message,
                exception);
        }
    }

    // The boot snapshot commits last. A rejected boot change must not leave
    // a new "last applied" record after the caller rolls hardware back.
    public async Task SaveWithBootUpdateAsync(
        AppliedConfiguration configuration, Func<CancellationToken, Task> updateBoot,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(updateBoot);
        var previous = await LoadAsync(cancellationToken);
        await SaveAsync(configuration, cancellationToken);
        try
        {
            await updateBoot(cancellationToken);
        }
        catch (Exception failure)
        {
            try
            {
                if (previous is null)
                    Delete();
                else
                    await SaveAsync(previous, CancellationToken.None);
            }
            catch (Exception restoreError)
            {
                throw new AggregateException("Could not restore the previous applied snapshot.",
                    failure, restoreError);
            }
            throw;
        }
    }

    public async Task SaveAsync(
        AppliedConfiguration configuration,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ApplicationConfigStore.Validate(configuration);

        var cache = new CachedLastAppliedConfiguration
        {
            CacheSchemaVersion = CurrentCacheSchemaVersion,
            Configuration = configuration,
        };
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(cache, JsonOptions);
        byte[]? protectedBytes = null;
        try
        {
            protectedBytes = _protector.Protect(plaintext);
            if (checked(CacheMagic.Length + protectedBytes.Length) >
                MaximumProtectedCacheBytes)
            {
                throw new InvalidDataException(
                    "The last-applied configuration cache is too large.");
            }

            var directory = Path.GetDirectoryName(_path)!;
            MachineOnlyFileAcl.RejectReparsePoints(_path);
            Directory.CreateDirectory(directory);
            _applyAcl(directory);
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
                    await stream.WriteAsync(CacheMagic, cancellationToken);
                    await stream.WriteAsync(protectedBytes, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }
                _applyAcl(temporary);
                MachineOnlyFileAcl.RejectReparsePoints(_path);
                // The temporary file already carries the final ACL. Keep the
                // atomic move as the commit point: nothing may throw after the
                // previous cache has been replaced.
                File.Move(temporary, _path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
        catch (Exception exception) when (
            exception is IOException or
                UnauthorizedAccessException or
                CryptographicException or
                PlatformNotSupportedException)
        {
            throw new InvalidDataException(
                "Could not save the last-applied configuration: " +
                exception.Message,
                exception);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            if (protectedBytes is not null)
                CryptographicOperations.ZeroMemory(protectedBytes);
        }
    }

    public void Delete()
    {
        MachineOnlyFileAcl.RejectReparsePoints(_path);
        if (File.Exists(_path))
            File.Delete(_path);
    }

    private sealed record CachedLastAppliedConfiguration
    {
        public int CacheSchemaVersion { get; init; }
        public AppliedConfiguration? Configuration { get; init; }
    }
}

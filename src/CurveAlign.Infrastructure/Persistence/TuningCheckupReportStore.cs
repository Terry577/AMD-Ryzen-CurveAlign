using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Cloud;

namespace CurveAlign.Infrastructure.Persistence;

public sealed class TuningCheckupReportStore : IAsyncDisposable
{
    public const int MaximumReportCount = 20;
    private const int CacheSchemaVersion = 1;
    private const int MaximumProtectedBytes = 4 * 1024 * 1024;
    private static readonly byte[] CacheMagic =
        "CURVEALIGN-TUNING-CHECKUP\0\x01"u8.ToArray();
    private static readonly JsonSerializerOptions JsonOptions = new(
        JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = false,
    };
    private readonly string _path;
    private readonly IMachineDataProtector _protector;
    private readonly Action<string> _applyAcl;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _disposed;

    public TuningCheckupReportStore(string path)
        : this(
            path,
            new WindowsDpapiMachineDataProtector(
                "CurveAlign/tuning-checkup-local-reports/v1"u8),
            MachineOnlyFileAcl.Apply)
    {
    }

    internal TuningCheckupReportStore(
        string path,
        IMachineDataProtector protector,
        Action<string> applyAcl)
    {
        _path = Path.GetFullPath(path);
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        _applyAcl = applyAcl ?? throw new ArgumentNullException(nameof(applyAcl));
    }

    public async Task<IReadOnlyList<TuningCheckupLocalReport>> LoadAsync(
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            ThrowIfDisposed();
            return await LoadCoreAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IReadOnlyList<TuningCheckupLocalReport>> LoadCoreAsync(
        CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
            return [];
        try
        {
            MachineOnlyFileAcl.RejectReparsePoints(_path);
            var length = new FileInfo(_path).Length;
            if (length <= CacheMagic.Length || length > MaximumProtectedBytes)
                throw new InvalidDataException("The tuning-checkup cache size is invalid.");
            var bytes = await File.ReadAllBytesAsync(_path, cancellationToken);
            if (!bytes.AsSpan(0, CacheMagic.Length).SequenceEqual(CacheMagic))
                throw new InvalidDataException("The tuning-checkup cache header is invalid.");
            var plaintext = _protector.Unprotect(bytes.AsSpan(CacheMagic.Length));
            try
            {
                var cache = JsonSerializer.Deserialize<StoredReports>(plaintext, JsonOptions) ??
                            throw new InvalidDataException(
                                "The tuning-checkup cache payload is empty.");
                ValidateCache(cache);
                return cache.Reports
                    .OrderByDescending(report => report.CompletedAtUtc)
                    .ToArray();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
        catch (Exception exception) when (exception is
            JsonException or ArgumentException or IOException or
            CryptographicException or PlatformNotSupportedException)
        {
            throw new InvalidDataException(
                "Could not load tuning-checkup reports: " + exception.Message,
                exception);
        }
    }

    public async Task SaveAsync(
        TuningCheckupLocalReport report,
        CancellationToken cancellationToken)
    {
        ValidateReport(report);
        ThrowIfDisposed();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            ThrowIfDisposed();
            var reports = (await LoadCoreAsync(cancellationToken))
                .Where(existing => existing.ReportId != report.ReportId)
                .Append(report)
                .OrderByDescending(existing => existing.CompletedAtUtc)
                .Take(MaximumReportCount)
                .ToArray();
            await WriteCoreAsync(
                new StoredReports(CacheSchemaVersion, reports),
                cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task MarkUploadedAsync(
        Guid reportId,
        CancellationToken cancellationToken)
    {
        if (reportId == Guid.Empty)
            throw new ArgumentException("The report ID is required.", nameof(reportId));
        ThrowIfDisposed();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            ThrowIfDisposed();
            var reports = (await LoadCoreAsync(cancellationToken)).ToArray();
            var index = Array.FindIndex(reports, report => report.ReportId == reportId);
            if (index < 0)
                return;
            reports[index] = reports[index] with { UploadPending = false };
            await WriteCoreAsync(
                new StoredReports(CacheSchemaVersion, reports),
                cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task WriteCoreAsync(
        StoredReports cache,
        CancellationToken cancellationToken)
    {
        ValidateCache(cache);
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(cache, JsonOptions);
        byte[]? protectedBytes = null;
        try
        {
            protectedBytes = _protector.Protect(plaintext);
            if (checked(CacheMagic.Length + protectedBytes.Length) > MaximumProtectedBytes)
                throw new InvalidDataException("The tuning-checkup cache is too large.");
            var directory = Path.GetDirectoryName(_path)!;
            Directory.CreateDirectory(directory);
            _applyAcl(directory);
            MachineOnlyFileAcl.RejectReparsePoints(directory);
            var temporary = _path + $".{Guid.NewGuid():N}.tmp";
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
                    await stream.WriteAsync(CacheMagic, cancellationToken);
                    await stream.WriteAsync(protectedBytes, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }
                _applyAcl(temporary);
                MachineOnlyFileAcl.RejectReparsePoints(directory);
                MachineOnlyFileAcl.RejectReparsePoints(temporary);
                if (File.Exists(_path))
                    MachineOnlyFileAcl.RejectReparsePoints(_path);
                File.Move(temporary, _path, overwrite: true);
                MachineOnlyFileAcl.RejectReparsePoints(_path);
                _applyAcl(_path);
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
        catch (Exception exception) when (exception is
            IOException or UnauthorizedAccessException or CryptographicException or
            PlatformNotSupportedException)
        {
            throw new InvalidDataException(
                "Could not save tuning-checkup reports: " + exception.Message,
                exception);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            if (protectedBytes is not null)
                CryptographicOperations.ZeroMemory(protectedBytes);
        }
    }

    private static void ValidateCache(StoredReports cache)
    {
        if (cache.SchemaVersion != CacheSchemaVersion ||
            cache.Reports is null ||
            cache.Reports.Count > MaximumReportCount ||
            cache.Reports.Select(report => report.ReportId).Distinct().Count() !=
            cache.Reports.Count)
        {
            throw new InvalidDataException("The tuning-checkup cache is invalid.");
        }
        foreach (var report in cache.Reports)
            ValidateReport(report);
    }

    public static void ValidateReport(TuningCheckupLocalReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var identity = report.Identity ??
                       throw new InvalidDataException("The checkup identity is missing.");
        if (report.ReportId == Guid.Empty ||
            report.StartedAtUtc.Offset != TimeSpan.Zero ||
            report.CompletedAtUtc.Offset != TimeSpan.Zero ||
            report.CompletedAtUtc < report.StartedAtUtc ||
            report.PhysicalCoreCount is < 1 or > 256 ||
            report.CcdCount is < 1 or > 2 ||
            report.PhysicalCoreCount < report.CcdCount ||
            report.StandardFmaxMhz is < 1_000 or > 10_000 ||
            report.FmaxMhz is < 1_000 or > 10_000 ||
            report.MaximumOperatingTemperatureCelsius is < 40 or > 125 ||
            string.IsNullOrWhiteSpace(report.TemperatureReferenceRevision) ||
            !IsSha256(report.ProfilePayloadSha256) ||
            string.IsNullOrWhiteSpace(report.ArcaVersion) ||
            string.IsNullOrWhiteSpace(report.TelemetrySchemaVersion) ||
            string.IsNullOrWhiteSpace(report.WorkloadProfile) ||
            report.WorkloadRevision < 1 ||
            report.WorkerCount is < 1 or > 256 ||
            report.MinimumActiveWorkers is < 0 or > 256 ||
            report.MinimumActiveWorkers > report.WorkerCount ||
            report.WorkloadHeartbeatCount < 0 ||
            report.TelemetrySampleIntervalMilliseconds != 500 ||
            report.ExpectedTelemetrySampleCount < 1 ||
            report.ValidTelemetrySampleCount is < 0 ||
            report.Offsets is null ||
            report.Offsets.Count != report.PhysicalCoreCount ||
            !Enumerable.Range(0, report.PhysicalCoreCount).All(core =>
                report.Offsets.TryGetValue(core, out var offset) &&
                offset is >= -50 and <= 50) ||
            report.Stages is null ||
            report.Stages.Count != 4 ||
            !report.Stages.Select(value => value.Phase).SequenceEqual([
                "baseline_observation",
                "boost_probe",
                "heavy_warmup",
                "steady_load",
            ]) ||
            report.CoreBoost is null ||
            report.CoreBoost.Count != report.PhysicalCoreCount ||
            !report.CoreBoost.Select(value => value.CoreIndex)
                .SequenceEqual(Enumerable.Range(0, report.PhysicalCoreCount)) ||
            report.CoreBoost.Any(value =>
                value.AverageEffectiveFrequencyMhz is < 1 or > 10_000 ||
                value.PeakEffectiveFrequencyMhz is < 1 or > 10_000 ||
                value.PeakEffectiveFrequencyMhz < value.AverageEffectiveFrequencyMhz ||
                value.AverageVcoreMicrovolts is < 1 or > 2_000_000) ||
            report.Trend5Seconds is null ||
            report.Trend5Seconds.Count > 640 ||
            report.Evidence is null ||
            !IsSha256(identity.DeviceId) ||
            string.IsNullOrWhiteSpace(identity.CpuModel) ||
            !IsSha256(identity.EnvironmentId) ||
            !IsSha256(identity.TopologyHash) ||
            !IsSha256(identity.ConfigurationHash) ||
            string.IsNullOrWhiteSpace(identity.ProtocolVersion))
        {
            throw new InvalidDataException("The tuning-checkup report is invalid.");
        }
        TuningCheckupClient.ValidateReportRequest(
            TuningCheckupClient.CreateReportRequest(report));
    }

    private static bool IsSha256(string value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private sealed record StoredReports(
        int SchemaVersion,
        IReadOnlyList<TuningCheckupLocalReport> Reports);

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        // Wait for the current protected read/modify/write to leave the gate.
        // The semaphore itself remains undisposed so an already queued caller
        // can acquire, observe the disposed state, and release without ODE.
        await _gate.WaitAsync(CancellationToken.None);
        _gate.Release();
        GC.SuppressFinalize(this);
    }
}

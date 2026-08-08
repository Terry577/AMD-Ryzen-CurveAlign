using System.Text.Json;
using CurveAlign.Compute.Node.Configuration;
using Microsoft.Extensions.Options;

namespace CurveAlign.Compute.Node.Persistence;

public sealed class AtomicStateStore(
    IOptions<NodeOptions> options,
    JsonSerializerOptions jsonOptions,
    ILogger<AtomicStateStore> logger)
{
    private static readonly Action<ILogger, string, Exception?> LogInvalidStateFile =
        LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(1001, nameof(LogInvalidStateFile)),
            "Invalid node state file {StateFile}");
    private static readonly Action<ILogger, string, Exception?> LogStateStoreUnavailable =
        LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(1002, nameof(LogStateStoreUnavailable)),
            "Node state store became unavailable while accessing {StatePath}");

    private readonly string _stateDirectory = Path.GetFullPath(
        options.Value.StateDirectory);
    private readonly string _assignmentDirectory = Path.Combine(
        Path.GetFullPath(options.Value.StateDirectory), "assignments");
    private readonly string _sessionDirectory = Path.Combine(
        Path.GetFullPath(options.Value.StateDirectory), "sessions");
    private volatile bool _initialized;

    public bool IsReady => _initialized;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_stateDirectory);
        EnsureDirectoryPathHasNoReparsePoints(_stateDirectory);
        Directory.CreateDirectory(_assignmentDirectory);
        Directory.CreateDirectory(_sessionDirectory);
        EnsureDirectoryPathHasNoReparsePoints(_assignmentDirectory);
        EnsureDirectoryPathHasNoReparsePoints(_sessionDirectory);
        TryRestrictDirectoryPermissions(_stateDirectory);
        TryRestrictDirectoryPermissions(_assignmentDirectory);
        TryRestrictDirectoryPermissions(_sessionDirectory);
        RestrictExistingFilePermissions(_assignmentDirectory);
        RestrictExistingFilePermissions(_sessionDirectory);
        ProbeDirectory(_assignmentDirectory);
        ProbeDirectory(_sessionDirectory);
        _initialized = true;
        try
        {
            // A corrupt retained session must fail startup instead of letting
            // readiness claim that calculation recovery is available.
            _ = await ReadAssignmentsAsync(cancellationToken);
            _ = await ReadSessionsAsync(cancellationToken);
        }
        catch
        {
            _initialized = false;
            throw;
        }
    }

    public Task SaveAssignmentAsync(
        AssignmentRecord assignment,
        CancellationToken cancellationToken = default) =>
        WriteAsync(
            AssignmentPath(assignment.AssignmentId),
            assignment,
            cancellationToken);

    public async Task<AssignmentRecord?> ReadAssignmentAsync(
        Guid assignmentId,
        CancellationToken cancellationToken = default)
    {
        var value = await ReadAsync<AssignmentRecord>(
            AssignmentPath(assignmentId),
            cancellationToken);
        if (value is not null && value.AssignmentId != assignmentId)
            ThrowInvalidIdentity(AssignmentPath(assignmentId));
        return value;
    }

    public Task DeleteAssignmentAsync(Guid assignmentId) =>
        DeleteAsync(AssignmentPath(assignmentId));

    public Task SaveSessionAsync(
        SessionRecord session,
        CancellationToken cancellationToken = default) =>
        WriteAsync(SessionPath(session.SessionId), session, cancellationToken);

    public async Task<SessionRecord?> ReadSessionAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        var value = await ReadAsync<SessionRecord>(
            SessionPath(sessionId),
            cancellationToken);
        if (value is not null && value.SessionId != sessionId)
            ThrowInvalidIdentity(SessionPath(sessionId));
        return value;
    }

    public Task DeleteSessionAsync(Guid sessionId) =>
        DeleteAsync(SessionPath(sessionId));

    public Task<IReadOnlyList<AssignmentRecord>> ReadAssignmentsAsync(
        CancellationToken cancellationToken = default) =>
        ReadDirectoryAsync<AssignmentRecord>(
            _assignmentDirectory,
            value => value.AssignmentId,
            cancellationToken);

    public Task<IReadOnlyList<SessionRecord>> ReadSessionsAsync(
        CancellationToken cancellationToken = default) =>
        ReadDirectoryAsync<SessionRecord>(
            _sessionDirectory,
            value => value.SessionId,
            cancellationToken);

    private async Task WriteAsync<T>(
        string path,
        T value,
        CancellationToken cancellationToken)
    {
        EnsureInitialized();
        var directory = Path.GetDirectoryName(path)!;
        var temporary = Path.Combine(
            directory,
            $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(value, jsonOptions);
            await using (var stream = new FileStream(
                             temporary,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             64 * 1024,
                             FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }
            TryRestrictPermissions(temporary);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException or
                NotSupportedException)
        {
            MarkUnavailable(path, exception);
            throw;
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private async Task<T?> ReadAsync<T>(
        string path,
        CancellationToken cancellationToken)
    {
        EnsureInitialized();
        try
        {
            if (!File.Exists(path))
                return default;
            if (IsReparsePoint(path))
                ThrowInvalidIdentity(path);
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                64 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var value = await JsonSerializer.DeserializeAsync<T>(
                stream,
                jsonOptions,
                cancellationToken);
            if (value is null)
                ThrowInvalidIdentity(path);
            return value;
        }
        catch (FileNotFoundException)
        {
            // Cleanup may atomically remove a file after the existence check.
            return default;
        }
        catch (JsonException exception)
        {
            MarkInvalid(path, exception);
            throw new InvalidDataException("A retained node state file is invalid.", exception);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            MarkUnavailable(path, exception);
            throw;
        }
    }

    private async Task<IReadOnlyList<T>> ReadDirectoryAsync<T>(
        string directory,
        Func<T, Guid> identity,
        CancellationToken cancellationToken)
    {
        EnsureInitialized();
        var values = new List<T>();
        string[] paths;
        try
        {
            paths = Directory.EnumerateFiles(directory, "*.json")
                .Order(StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
                NotSupportedException)
        {
            MarkUnavailable(directory, exception);
            throw;
        }
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var value = await ReadAsync<T>(path, cancellationToken);
                if (value is not null)
                {
                    var fileName = Path.GetFileNameWithoutExtension(path);
                    if (!Guid.TryParseExact(fileName, "N", out var fileId) ||
                        fileId == Guid.Empty ||
                        identity(value) != fileId)
                    {
                        ThrowInvalidIdentity(path);
                    }
                    values.Add(value);
                }
            }
            catch (InvalidDataException)
            {
                throw;
            }
        }
        return values;
    }

    private Task DeleteAsync(string path)
    {
        EnsureInitialized();
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            MarkUnavailable(path, exception);
            throw;
        }
        return Task.CompletedTask;
    }

    private string AssignmentPath(Guid id) =>
        Path.Combine(_assignmentDirectory, $"{id:N}.json");

    private string SessionPath(Guid id) =>
        Path.Combine(_sessionDirectory, $"{id:N}.json");

    private void EnsureInitialized()
    {
        if (!_initialized)
            throw new InvalidOperationException("The node state store is not initialized.");
    }

    private void ThrowInvalidIdentity(string path)
    {
        var exception = new InvalidDataException(
            "A retained node state record does not match its file identity.");
        MarkInvalid(path, exception);
        throw exception;
    }

    private void MarkInvalid(string path, Exception exception)
    {
        _initialized = false;
        LogInvalidStateFile(logger, path, exception);
    }

    private void MarkUnavailable(string path, Exception exception)
    {
        _initialized = false;
        LogStateStoreUnavailable(logger, path, exception);
    }

    private static void ProbeDirectory(string directory)
    {
        var path = Path.Combine(directory, $".probe-{Guid.NewGuid():N}");
        using (File.Create(path, 1, FileOptions.WriteThrough))
        {
        }
        File.Delete(path);
    }

    private static void TryRestrictPermissions(string path)
    {
        if (OperatingSystem.IsWindows())
            return;
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    private static void RestrictExistingFilePermissions(string directory)
    {
        foreach (var path in Directory.EnumerateFiles(directory))
        {
            if (IsReparsePoint(path))
            {
                throw new InvalidDataException(
                    "A retained node state path cannot be a symbolic link.");
            }
            TryRestrictPermissions(path);
        }
    }

    private static bool IsReparsePoint(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static void EnsureDirectoryPathHasNoReparsePoints(string path)
    {
        for (var current = new DirectoryInfo(path);
             current is not null;
             current = current.Parent)
        {
            if ((current.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException(
                    "A node state directory path cannot contain a symbolic link.");
            }
        }
    }

    private static void TryRestrictDirectoryPermissions(string path)
    {
        if (OperatingSystem.IsWindows())
            return;
        File.SetUnixFileMode(
            path,
            UnixFileMode.UserRead |
            UnixFileMode.UserWrite |
            UnixFileMode.UserExecute);
    }
}

# `src/CurveAlign.Infrastructure/Cloud/TelemetryOutboxStore.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public async Task EnqueueAsync(
        TelemetryUploadRequest payload,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);
        await _mutex.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(_pendingDirectory);
            var target = Path.Combine(
                _pendingDirectory,
                $"{payload.ExternalSessionId:D}.json");
            var temporary = target + $".{Guid.NewGuid():N}.tmp";
            try
            {
                await using (var stream = new FileStream(
                                 temporary,
                                 FileMode.CreateNew,
                                 FileAccess.Write,
                                 FileShare.None,
                                 64 * 1024,
                                 FileOptions.Asynchronous |
                                 FileOptions.WriteThrough))
                {
                    await JsonSerializer.SerializeAsync(
                        stream,
                        payload,
                        CloudJson.Options,
                        cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }
                File.Move(temporary, target, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
        finally
        {
            _mutex.Release();
        }
    }

    public async Task<IReadOnlyList<TelemetryOutboxItem>> LoadPendingAsync(
        CancellationToken cancellationToken)
    {
        await _mutex.WaitAsync(cancellationToken);
        try
        {
            if (!Directory.Exists(_pendingDirectory))
                return [];
            var result = new List<TelemetryOutboxItem>();
            foreach (var path in Directory.EnumerateFiles(
                         _pendingDirectory,
                         "*.json",
                         SearchOption.TopDirectoryOnly)
                     .OrderBy(path => File.GetCreationTimeUtc(path))
                     .ThenBy(path => path, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await using var stream = new FileStream(
                        path,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read,
                        64 * 1024,
                        FileOptions.Asynchronous | FileOptions.SequentialScan);
                    var payload =
                        await JsonSerializer.DeserializeAsync<TelemetryUploadRequest>(
                            stream,
                            CloudJson.Options,
                            cancellationToken);
                    if (payload is null)
                        throw new InvalidDataException(
                            $"Telemetry outbox item is empty: {Path.GetFileName(path)}.");
                    result.Add(new TelemetryOutboxItem(path, payload));
                }
                catch (Exception exception) when (
                    exception is JsonException or
                    InvalidDataException or
                    NotSupportedException)
                {
                    RejectPath(path);
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException)
                {
                    // A temporarily locked item remains pending for a later attempt.
                }
            }
            return result;
        }
        finally
        {
            _mutex.Release();
        }
    }

    private async Task MutateItemAsync(
        TelemetryOutboxItem item,
        Action<string> action,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        await _mutex.WaitAsync(cancellationToken);
        try
        {
            var fullPath = Path.GetFullPath(item.Path);
            var relative = Path.GetRelativePath(_pendingDirectory, fullPath);
            if (relative.StartsWith("..", StringComparison.Ordinal) ||
                Path.IsPathRooted(relative))
            {
                throw new InvalidOperationException(
                    "Telemetry item is outside the pending outbox.");
            }
            action(fullPath);
        }
        finally
        {
            _mutex.Release();
        }
    }
```

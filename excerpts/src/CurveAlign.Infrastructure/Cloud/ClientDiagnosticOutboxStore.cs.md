# `src/CurveAlign.Infrastructure/Cloud/ClientDiagnosticOutboxStore.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public async Task EnqueueAsync(
        BlockingDiagnosticEventRequest payload,
        CancellationToken cancellationToken)
    {
        Validate(payload);
        await _mutex.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(_pendingDirectory);
            var target = Path.Combine(
                _pendingDirectory,
                $"{payload.OccurredAt:yyyyMMddHHmmssfff}-" +
                $"{payload.ExternalEventId:D}.json");
            var temporary = target + $".{Guid.NewGuid():N}.tmp";
            try
            {
                await using (var stream = new FileStream(
                                 temporary,
                                 FileMode.CreateNew,
                                 FileAccess.Write,
                                 FileShare.None,
                                 16 * 1024,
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
                PruneOldest();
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

    public async Task<IReadOnlyList<ClientDiagnosticOutboxItem>> LoadPendingAsync(
        CancellationToken cancellationToken)
    {
        await _mutex.WaitAsync(cancellationToken);
        try
        {
            if (!Directory.Exists(_pendingDirectory))
                return [];
            var result = new List<ClientDiagnosticOutboxItem>();
            foreach (var path in PendingPaths())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await using var stream = new FileStream(
                        path,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read,
                        16 * 1024,
                        FileOptions.Asynchronous | FileOptions.SequentialScan);
                    var payload =
                        await JsonSerializer.DeserializeAsync<
                            BlockingDiagnosticEventRequest>(
                            stream,
                            CloudJson.Options,
                            cancellationToken);
                    if (payload is null)
                        throw new InvalidDataException("Diagnostic outbox item is empty.");
                    Validate(payload);
                    result.Add(new ClientDiagnosticOutboxItem(path, payload));
                }
                catch (Exception exception) when (
                    exception is JsonException or
                    InvalidDataException or
                    NotSupportedException or
                    ArgumentException)
                {
                    File.Delete(path);
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException)
                {
                    // Locked files remain pending for the next delivery attempt.
                }
            }
            return result;
        }
        finally
        {
            _mutex.Release();
        }
    }
```

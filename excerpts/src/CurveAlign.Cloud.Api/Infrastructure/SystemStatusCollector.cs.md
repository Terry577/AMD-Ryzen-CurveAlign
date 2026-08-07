# `src/CurveAlign.Cloud.Api/Infrastructure/SystemStatusCollector.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static async Task<SystemStatusResponse> CollectAsync(
        NpgsqlDataSource dataSource,
        CancellationToken cancellationToken)
    {
        // Every probe is isolated: a failed collector degrades its field to
        // null instead of turning the read-only watchdog into a 500.
        return new SystemStatusResponse(
            await TryCollectDatabaseAsync(dataSource, cancellationToken),
            TryCollectMemory(),
            TryCollectDisk(),
            await TryCollectCpuAsync(cancellationToken),
            new SystemUptimeStatus(
                TryReadHostUptimeSeconds(),
                ProcessUptimeSeconds()),
            DateTimeOffset.UtcNow);
    }

    private static SystemMemoryStatus? TryCollectMemory()
    {
        try
        {
            // /proc/meminfo inside a container still reports the HOST's
            // memory, which is exactly what this single-host watchdog wants.
            long? totalKilobytes = null;
            long? availableKilobytes = null;
            foreach (var line in File.ReadLines("/proc/meminfo"))
            {
                if (line.StartsWith("MemTotal:", StringComparison.Ordinal))
                    totalKilobytes = ParseMeminfoKilobytes(line);
                else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal))
                    availableKilobytes = ParseMeminfoKilobytes(line);
                if (totalKilobytes is not null && availableKilobytes is not null)
                    break;
            }

            return totalKilobytes is not null && availableKilobytes is not null
                ? new SystemMemoryStatus(
                    totalKilobytes.Value * 1024,
                    availableKilobytes.Value * 1024)
                : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Non-Linux hosts have no /proc/meminfo.
            return null;
        }
    }

    private static SystemDiskStatus? TryCollectDisk()
    {
        try
        {
            // In a container the overlay mount's DriveInfo reflects the HOST
            // root filesystem — the disk that actually fills up on the box.
            var drive = new DriveInfo("/");
            return new SystemDiskStatus(drive.TotalSize, drive.AvailableFreeSpace);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    private static double ProcessUptimeSeconds()
    {
        try
        {
            return (DateTimeOffset.UtcNow -
                Process.GetCurrentProcess().StartTime.ToUniversalTime())
                .TotalSeconds;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return (DateTimeOffset.UtcNow - ProcessStartedAt).TotalSeconds;
        }
    }
```

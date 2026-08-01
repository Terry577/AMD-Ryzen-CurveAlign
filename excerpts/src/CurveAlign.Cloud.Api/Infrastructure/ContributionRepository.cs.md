# `src/CurveAlign.Cloud.Api/Infrastructure/ContributionRepository.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private ContributionTarget ReadTarget(NpgsqlDataReader reader)
    {
        var ccdCount = reader.GetInt16(5);
        var coreCount = reader.GetInt16(6);
        return new ContributionTarget(
            reader.GetGuid(0),
            reader.GetGuid(1),
            reader.GetString(2).Trim(),
            reader.GetString(3),
            reader.GetString(4),
            ccdCount,
            coreCount,
            reader.GetInt32(7),
            reader.GetInt32(8),
            reader.GetInt32(9),
            TryReadCoreCcdMap(reader.GetString(10), ccdCount, coreCount),
            reader.GetFieldValue<DateTimeOffset>(11),
            reader.GetString(12));
    }

    private Dictionary<int, int>? TryReadCoreCcdMap(
        string hardwareJson,
        int ccdCount,
        int coreCount)
    {
        try
        {
            var hardware = JsonSerializer.Deserialize<HardwareSnapshot>(
                hardwareJson,
                jsonOptions);
            if (hardware is null ||
                hardware.CcdCount != ccdCount ||
                hardware.PhysicalCoreCount != coreCount ||
                hardware.PhysicalCores is null ||
                hardware.PhysicalCores.Count != coreCount)
            {
                return null;
            }

            var result = new Dictionary<int, int>(coreCount);
            foreach (var core in hardware.PhysicalCores)
            {
                if (core is null ||
                    core.CoreIndex < 0 ||
                    core.CoreIndex >= coreCount ||
                    core.CcdIndex < 0 ||
                    core.CcdIndex >= ccdCount ||
                    !result.TryAdd(core.CoreIndex, core.CcdIndex))
                {
                    return null;
                }
            }
            return result.Count == coreCount ? result : null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private static bool CoLayoutsMatch(
        IReadOnlyList<ContributionCoOffset>? established,
        IReadOnlyList<ContributionCoOffset>? candidate,
        int coreCount)
    {
        if (!TryIndexCoLayout(established, coreCount, out var expected) ||
            !TryIndexCoLayout(candidate, coreCount, out var actual))
        {
            return false;
        }

        return Enumerable.Range(0, coreCount).All(coreIndex =>
            expected.TryGetValue(coreIndex, out var expectedOffset) &&
            actual.TryGetValue(coreIndex, out var actualOffset) &&
            expectedOffset == actualOffset);
    }

    private static bool TryIndexCoLayout(
        IReadOnlyList<ContributionCoOffset>? offsets,
        int coreCount,
        out Dictionary<int, (int CcdIndex, int CoValue)> result)
    {
        result = new Dictionary<int, (int CcdIndex, int CoValue)>(coreCount);
        if (offsets is null || offsets.Count != coreCount)
            return false;

        foreach (var offset in offsets)
        {
            if (offset is null ||
                offset.CoreIndex < 0 ||
                offset.CoreIndex >= coreCount ||
                !result.TryAdd(
                    offset.CoreIndex,
                    (offset.CcdIndex, offset.CoValue)))
            {
                return false;
            }
        }

        return result.Count == coreCount;
    }

    private static bool TryIndexMeasurementCores(
        IReadOnlyList<ContributionMeasurement>? measurements,
        int ccdCount,
        out Dictionary<int, int> result)
    {
        result = new Dictionary<int, int>(ccdCount);
        if (measurements is null || measurements.Count != ccdCount)
            return false;

        foreach (var measurement in measurements)
        {
            if (measurement is null ||
                measurement.CcdIndex < 0 ||
                measurement.CcdIndex >= ccdCount ||
                measurement.CoreIndex is not { } coreIndex ||
                !result.TryAdd(measurement.CcdIndex, coreIndex))
            {
                return false;
            }
        }

        return result.Count == ccdCount;
    }
```

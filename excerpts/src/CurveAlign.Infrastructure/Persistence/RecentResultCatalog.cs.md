# `src/CurveAlign.Infrastructure/Persistence/RecentResultCatalog.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static bool TryReadFinalCandidate(
        JsonElement root,
        string path,
        out ResultApplicationCandidate candidate)
    {
        candidate = null!;
        if (!root.TryGetProperty("schema_version", out var schema) ||
            schema.GetInt32() != 2 ||
            !root.TryGetProperty("session", out var session) ||
            session.GetProperty("status").GetString() != "completed" ||
            !session.GetProperty("restored_all_cores_to_zero").GetBoolean() ||
            !root.TryGetProperty("configuration", out var configuration) ||
            configuration.GetProperty("mode").GetString() != "hardware" ||
            !root.TryGetProperty("cpu", out var cpu) ||
            !root.TryGetProperty("results", out var results))
            return false;

        var physicalCoreCount = cpu.GetProperty("physical_cores").GetInt32();
        var ccdCount = cpu.GetProperty("ccd_count").GetInt32();
        var offsets = new Dictionary<int, int>();
        var coreToCcd = new Dictionary<int, int>();
        foreach (var result in results.EnumerateArray())
        {
            var coreId = result.GetProperty("physical_core_id").GetInt32();
            var offset = result.GetProperty("offset").GetInt32();
            Limits.ValidateCoOffset(offset);
            if (!offsets.TryAdd(coreId, offset) ||
                !coreToCcd.TryAdd(coreId, result.GetProperty("ccd_id").GetInt32()))
                return false;
        }
        if (!offsets.Keys.Order().SequenceEqual(Enumerable.Range(0, physicalCoreCount)))
            return false;

        var targetVoltages = new Dictionary<int, double>();
        if (root.TryGetProperty("ccd_references", out var references))
        {
            foreach (var reference in references.EnumerateArray())
                targetVoltages[reference.GetProperty("ccd_id").GetInt32()] =
                    reference.GetProperty("reference_voltage_v").GetDouble();
        }
        var completedAt = session.GetProperty("completed_at").GetDateTimeOffset();
        var sessionId = session.GetProperty("id").GetString() ?? "";
        int? fmax = session.TryGetProperty("test_fmax_mhz", out var fmaxElement) &&
                    fmaxElement.ValueKind == JsonValueKind.Number
            ? fmaxElement.GetInt32()
            : null;
        candidate = new ResultApplicationCandidate
        {
            Id = $"{sessionId}:alignment",
            CompletedAtUtc = completedAt,
            SourceKind = "alignment",
            SourceReportPath = Path.GetFullPath(path),
            CpuManufacturer = cpu.GetProperty("manufacturer").GetString() ?? "",
            CpuModel = cpu.GetProperty("model").GetString() ?? "",
            PhysicalCoreCount = physicalCoreCount,
            LogicalProcessorCount = cpu.GetProperty("logical_processors").GetInt32(),
            CcdCount = ccdCount,
            CoreToCcd = coreToCcd,
            Offsets = offsets,
            TargetVoltagesByCcd = targetVoltages,
            FmaxMhz = fmax,
        };
        return true;
    }
```

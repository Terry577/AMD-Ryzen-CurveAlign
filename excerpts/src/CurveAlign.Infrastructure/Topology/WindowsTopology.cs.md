# `src/CurveAlign.Infrastructure/Topology/WindowsTopology.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static string CreateEnvironmentIdentity(
        string installationId,
        string cpuVendor,
        string cpuModel,
        int physicalCoreCount,
        int logicalProcessorCount)
    {
        var source = string.Join(
            "\n",
            installationId.Trim(),
            cpuVendor.Trim(),
            cpuModel.Trim(),
            physicalCoreCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            logicalProcessorCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(source)))
            .ToLowerInvariant();
    }

    public static WindowsTopologySnapshot CollectTopology()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Windows topology APIs require Windows.");
        var groupCount = GetActiveProcessorGroupCount();
        if (groupCount == 0)
            throw new InvalidOperationException("Windows reported no active processor groups.");
        var activeCounts = Enumerable.Range(0, groupCount)
            .Select(group => checked((int)GetActiveProcessorCount((ushort)group)))
            .ToArray();
        var coreBytes = ReadRelationshipBuffer(RelationProcessorCore);
        var numaBytes = ReadNumaRelationshipBuffer();
        var numaNodeMappings = ParseNumaNodeMappings(numaBytes, activeCounts);
        return new WindowsTopologySnapshot(
            activeCounts,
            ParseProcessorCores(coreBytes, activeCounts))
        {
            NumaNodes = numaNodeMappings.Select(node => node.NodeId).ToArray(),
            NumaNodeMappings = numaNodeMappings,
        };
    }

    public static IReadOnlyList<PhysicalCoreInfo> ParseProcessorCores(
        ReadOnlySpan<byte> bytes,
        IReadOnlyList<int> activeProcessorsPerGroup)
    {
        var offsets = CreateGroupOffsets(activeProcessorsPerGroup);
        var cores = new List<PhysicalCoreInfo>();
        var position = 0;
        var affinitySize = IntPtr.Size + 8;
        while (position < bytes.Length)
        {
            if (bytes.Length - position < 8)
                throw new InvalidDataException("Truncated topology relationship header.");
            var relationship = BitConverter.ToUInt32(bytes[position..(position + 4)]);
            var size = checked((int)BitConverter.ToUInt32(bytes[(position + 4)..(position + 8)]));
            if (size < 8 || position + size > bytes.Length)
                throw new InvalidDataException("Invalid topology relationship size.");
            if (relationship == RelationProcessorCore)
            {
                var record = bytes[position..(position + size)];
                if (record.Length < 32)
                    throw new InvalidDataException("Truncated processor relationship.");
                var flags = record[8];
                var efficiencyClass = record[9];
                var groupCount = BitConverter.ToUInt16(record[30..32]);
                if (groupCount == 0 || record.Length < 32 + groupCount * affinitySize)
                    throw new InvalidDataException("Truncated processor group affinity.");
                var logical = new List<LogicalProcessorLocation>();
                for (var groupIndex = 0; groupIndex < groupCount; groupIndex++)
                {
                    var affinityOffset = 32 + groupIndex * affinitySize;
                    var mask = IntPtr.Size == 8
                        ? BitConverter.ToUInt64(record[affinityOffset..(affinityOffset + 8)])
                        : BitConverter.ToUInt32(record[affinityOffset..(affinityOffset + 4)]);
                    var group = BitConverter.ToUInt16(
                        record[(affinityOffset + IntPtr.Size)..(affinityOffset + IntPtr.Size + 2)]);
                    if (group >= activeProcessorsPerGroup.Count)
                        throw new InvalidDataException($"Unknown processor group {group}.");
                    for (var processor = 0;
                         processor < activeProcessorsPerGroup[group];
                         processor++)
                    {
                        if ((mask & (1UL << processor)) != 0)
                            logical.Add(new LogicalProcessorLocation(
                                offsets[group] + processor,
                                group,
                                checked((byte)processor)));
                    }
                }
                if (logical.Count == 0)
                    throw new InvalidDataException("Physical core has no logical processors.");
                cores.Add(new PhysicalCoreInfo(
                    cores.Count,
                    logical,
                    efficiencyClass,
                    (flags & 1) != 0 && logical.Count > 1));
            }
            position += size;
        }
        if (cores.Count == 0)
            throw new InvalidDataException("No processor-core relationships found.");
        var normalized = cores
            .OrderBy(core => core.LogicalProcessors.Min(processor => processor.GlobalId))
            .Select((core, index) => core with { PhysicalCoreId = index })
            .ToArray();
        if (normalized
            .SelectMany(core => core.LogicalProcessors)
            .GroupBy(processor => processor.GlobalId)
            .Any(group => group.Count() != 1))
            throw new InvalidDataException(
                "A logical processor was assigned to more than one physical core.");
        return normalized;
    }

    private static int[] CreateGroupOffsets(
        IReadOnlyList<int> activeProcessorsPerGroup)
    {
        if (activeProcessorsPerGroup.Count == 0 ||
            activeProcessorsPerGroup.Any(count => count is < 1 or > 64))
        {
            throw new InvalidDataException(
                "Processor groups must contain between 1 and 64 active processors.");
        }
        var offsets = new int[activeProcessorsPerGroup.Count];
        for (var index = 1; index < offsets.Length; index++)
            offsets[index] = offsets[index - 1] + activeProcessorsPerGroup[index - 1];
        return offsets;
    }

    private static byte[] ReadRelationshipBuffer(int relationship)
    {
        var length = 0u;
        _ = GetLogicalProcessorInformationEx(relationship, IntPtr.Zero, ref length);
        var error = Marshal.GetLastWin32Error();
        if (error != ErrorInsufficientBuffer || length == 0)
            throw new Win32Exception(error, "Topology buffer sizing failed.");
        var pointer = Marshal.AllocHGlobal(checked((int)length));
        try
        {
            if (!GetLogicalProcessorInformationEx(relationship, pointer, ref length))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Topology query failed.");
            var bytes = new byte[length];
            Marshal.Copy(pointer, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }
```

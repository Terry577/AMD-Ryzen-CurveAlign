// SPDX-License-Identifier: GPL-3.0-only
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using CurveAlign.Core.Domain;
using Microsoft.Win32;

namespace CurveAlign.Infrastructure.Topology;

public sealed record LogicalProcessorLocation(int GlobalId, ushort Group, byte ProcessorNumber);

public sealed record NumaNodeInfo(
    int NodeId,
    IReadOnlyList<LogicalProcessorLocation> LogicalProcessors);

public sealed record PhysicalCoreInfo(
    int PhysicalCoreId,
    IReadOnlyList<LogicalProcessorLocation> LogicalProcessors,
    byte EfficiencyClass,
    bool SmtEnabled);

public sealed record WindowsTopologySnapshot(
    IReadOnlyList<int> ActiveProcessorsPerGroup,
    IReadOnlyList<PhysicalCoreInfo> PhysicalCores)
{
    public IReadOnlyList<int> NumaNodes { get; init; } = [];
    public IReadOnlyList<NumaNodeInfo> NumaNodeMappings { get; init; } = [];
    public int LogicalProcessorCount => ActiveProcessorsPerGroup.Sum();
    public bool SmtEnabled => PhysicalCores.Any(core => core.SmtEnabled);

    public CoreTopology ToCoreTopology() => CoreTopology.Create(
        PhysicalCores.ToDictionary(
            core => core.PhysicalCoreId,
            core => core.LogicalProcessors.Select(processor => processor.GlobalId)));

    public IReadOnlyList<LogicalProcessorLocation> LogicalProcessors =>
        PhysicalCores.SelectMany(core => core.LogicalProcessors).OrderBy(item => item.GlobalId).ToArray();
}

public sealed record SystemSnapshot(
    bool IsWindows,
    bool WindowsSupported,
    bool IsAdministrator,
    string Architecture,
    string CpuVendor,
    string CpuModel,
    bool IsAmd,
    bool IsRyzen);

public static partial class WindowsSystemProbe
{
    private const int RelationProcessorCore = 0;
    private const int RelationNumaNode = 1;
    private const int RelationNumaNodeEx = 6;
    private const int ErrorInsufficientBuffer = 122;
    private const int ErrorInvalidParameter = 87;
    private const int ErrorNotSupported = 50;
    private const int ErrorGenFailure = 31;

    public static SystemSnapshot CollectSystemSnapshot()
    {
        var isWindows = OperatingSystem.IsWindows();
        var architecture = RuntimeInformation.OSArchitecture.ToString();
        var vendor = "";
        var model = "";
        var installationType = "";
        if (isWindows)
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            vendor = key?.GetValue("VendorIdentifier")?.ToString() ?? "";
            model = key?.GetValue("ProcessorNameString")?.ToString()?.Trim() ?? "";
            using var currentVersion = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            installationType = currentVersion?.GetValue("InstallationType")?.ToString() ?? "";
        }
        var isAdministrator = isWindows && IsUserAnAdmin();
        var isAmd = vendor.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
                    model.Contains("AMD", StringComparison.OrdinalIgnoreCase);
        var isRyzen = IsRyzenProcessor(isAmd, model);
        var isServer = installationType.Contains("Server", StringComparison.OrdinalIgnoreCase);
        return new SystemSnapshot(
            isWindows,
            IsSupportedWindows(
                isWindows,
                RuntimeInformation.OSArchitecture,
                Environment.OSVersion.Version,
                isServer),
            isAdministrator,
            architecture,
            vendor,
            model,
            isAmd,
            isRyzen);
    }

    public static bool IsSupportedWindows(
        bool isWindows,
        Architecture architecture,
        Version version,
        bool isServer) =>
        isWindows &&
        architecture == Architecture.X64 &&
        version.Major == 10 &&
        !isServer;

    public static bool HasMinimumPhysicalCoreCount(int physicalCoreCount) =>
        physicalCoreCount >= 2;

    public static bool IsRyzenProcessor(bool isAmd, string model) =>
        isAmd && model.Contains("Ryzen", StringComparison.OrdinalIgnoreCase);

    public static string ComputeEnvironmentIdentity(
        SystemSnapshot system,
        CpuInfo cpu,
        CoreCcdTopology ccdTopology)
    {
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(ccdTopology);
        var installationId = ReadWindowsInstallationId(system.IsWindows);
        return string.IsNullOrWhiteSpace(installationId)
            ? ""
            : CreateEnvironmentIdentity(installationId, cpu, ccdTopology);
    }

    public static string CreateEnvironmentIdentity(
        string installationId,
        CpuInfo cpu,
        CoreCcdTopology ccdTopology)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(ccdTopology);
        if (cpu.PhysicalCoreCount != ccdTopology.PhysicalCoreToCcd.Count)
            throw new ArgumentException(
                "The SMU CPU information and CCD topology contain different core counts.",
                nameof(ccdTopology));

        var ccdMap = string.Join(
            ",",
            ccdTopology.PhysicalCoreToCcd
                .OrderBy(pair => pair.Key)
                .Select(pair => $"{pair.Key}:{pair.Value}"));
        var source = string.Join(
            "\n",
            installationId.Trim(),
            cpu.Manufacturer.Trim(),
            cpu.Model.Trim(),
            cpu.PhysicalCoreCount.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ccdTopology.CcdCount.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ccdMap);
        return Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(source)))
            .ToLowerInvariant();
    }

    private static string ReadWindowsInstallationId(bool isWindows) =>
        isWindows ? CurveAlign.Infrastructure.Persistence.LocalPaths.Installation : "";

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

    public static IReadOnlyList<int> ParseNumaNodes(ReadOnlySpan<byte> bytes)
    {
        var nodes = new SortedSet<int>();
        var position = 0;
        while (position < bytes.Length)
        {
            if (bytes.Length - position < 8)
                throw new InvalidDataException("Truncated topology relationship header.");
            var relationship = BitConverter.ToUInt32(bytes[position..(position + 4)]);
            var size = checked((int)BitConverter.ToUInt32(bytes[(position + 4)..(position + 8)]));
            if (size < 8 || position + size > bytes.Length)
                throw new InvalidDataException("Invalid topology relationship size.");
            if (relationship is RelationNumaNode or RelationNumaNodeEx)
            {
                if (size < 12)
                    throw new InvalidDataException("Truncated NUMA relationship.");
                nodes.Add(checked((int)BitConverter.ToUInt32(bytes[(position + 8)..(position + 12)])));
            }
            position += size;
        }
        return nodes.ToArray();
    }

    public static IReadOnlyList<NumaNodeInfo> ParseNumaNodeMappings(
        ReadOnlySpan<byte> bytes,
        IReadOnlyList<int> activeProcessorsPerGroup)
    {
        var groupOffsets = CreateGroupOffsets(activeProcessorsPerGroup);
        var affinitySize = IntPtr.Size + 8;
        var nodes = new Dictionary<int, Dictionary<int, LogicalProcessorLocation>>();
        var logicalProcessorOwners = new Dictionary<int, int>();
        var position = 0;
        while (position < bytes.Length)
        {
            if (bytes.Length - position < 8)
                throw new InvalidDataException("Truncated topology relationship header.");
            var relationship = BitConverter.ToUInt32(bytes[position..(position + 4)]);
            var size = checked((int)BitConverter.ToUInt32(bytes[(position + 4)..(position + 8)]));
            if (size < 8 || position + size > bytes.Length)
                throw new InvalidDataException("Invalid topology relationship size.");
            if (relationship is RelationNumaNode or RelationNumaNodeEx)
            {
                var record = bytes[position..(position + size)];
                if (record.Length < 32 + affinitySize)
                    throw new InvalidDataException("Truncated NUMA relationship.");
                var nodeId = checked((int)BitConverter.ToUInt32(record[8..12]));
                var reportedGroupCount = BitConverter.ToUInt16(record[30..32]);
                var groupCount = reportedGroupCount == 0 ? 1 : reportedGroupCount;
                if (record.Length < 32 + groupCount * affinitySize)
                    throw new InvalidDataException("Truncated NUMA group affinity.");
                if (!nodes.TryGetValue(nodeId, out var nodeProcessors))
                {
                    nodeProcessors = new Dictionary<int, LogicalProcessorLocation>();
                    nodes.Add(nodeId, nodeProcessors);
                }

                for (var groupIndex = 0; groupIndex < groupCount; groupIndex++)
                {
                    var affinityOffset = 32 + groupIndex * affinitySize;
                    var mask = ReadAffinityMask(record, affinityOffset);
                    var group = BitConverter.ToUInt16(
                        record[(affinityOffset + IntPtr.Size)..(affinityOffset + IntPtr.Size + 2)]);
                    if (group >= activeProcessorsPerGroup.Count)
                        throw new InvalidDataException($"Unknown processor group {group}.");
                    for (var processor = 0;
                         processor < activeProcessorsPerGroup[group];
                         processor++)
                    {
                        if ((mask & (1UL << processor)) == 0)
                            continue;
                        var globalId = groupOffsets[group] + processor;
                        if (logicalProcessorOwners.TryGetValue(globalId, out var ownerNode) &&
                            ownerNode != nodeId)
                        {
                            throw new InvalidDataException(
                                $"Logical processor {globalId} belongs to multiple NUMA nodes.");
                        }
                        logicalProcessorOwners[globalId] = nodeId;
                        nodeProcessors[globalId] = new LogicalProcessorLocation(
                            globalId,
                            group,
                            checked((byte)processor));
                    }
                }
            }
            position += size;
        }

        if (nodes.Values.Any(node => node.Count == 0))
            throw new InvalidDataException("NUMA node has no logical processors.");
        return nodes
            .OrderBy(node => node.Key)
            .Select(node => new NumaNodeInfo(
                node.Key,
                node.Value.Values.OrderBy(processor => processor.GlobalId).ToArray()))
            .ToArray();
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

    private static ulong ReadAffinityMask(
        ReadOnlySpan<byte> record,
        int affinityOffset) =>
        IntPtr.Size == 8
            ? BitConverter.ToUInt64(record[affinityOffset..(affinityOffset + 8)])
            : BitConverter.ToUInt32(record[affinityOffset..(affinityOffset + 4)]);

    private static byte[] ReadNumaRelationshipBuffer()
    {
        try
        {
            return ReadRelationshipBuffer(RelationNumaNodeEx);
        }
        catch (Win32Exception exception) when (
            IsUnsupportedNumaNodeExRequest(exception.NativeErrorCode))
        {
            return ReadRelationshipBuffer(RelationNumaNode);
        }
    }

    // RelationNumaNodeEx as a request is only understood by Windows 11 /
    // Server 2022 and later. Older systems reject the sizing call with
    // ERROR_INVALID_PARAMETER or ERROR_NOT_SUPPORTED, and Windows 10 22H2
    // (build 19045) answers with ERROR_GEN_FAILURE (31). All of them support
    // the classic RelationNumaNode request, so fall back to it.
    internal static bool IsUnsupportedNumaNodeExRequest(int nativeErrorCode) =>
        nativeErrorCode is ErrorInvalidParameter or ErrorNotSupported or ErrorGenFailure;

    private static byte[] ReadRelationshipBuffer(int relationship)
    {
        const int maximumAttempts = 4;
        for (var attempt = 1; attempt <= maximumAttempts; attempt++)
        {
            var length = 0u;
            var sizingSucceeded = GetLogicalProcessorInformationEx(
                relationship,
                IntPtr.Zero,
                ref length);
            var sizingError = Marshal.GetLastWin32Error();
            if ((!sizingSucceeded && sizingError != ErrorInsufficientBuffer) ||
                length == 0)
            {
                throw new Win32Exception(
                    sizingError,
                    $"Topology buffer sizing failed for relationship " +
                    $"{relationship} (attempt {attempt}/{maximumAttempts}).");
            }

            var pointer = Marshal.AllocHGlobal(checked((int)length));
            try
            {
                var returnedLength = length;
                if (GetLogicalProcessorInformationEx(
                        relationship,
                        pointer,
                        ref returnedLength))
                {
                    if (returnedLength == 0 || returnedLength > length)
                    {
                        throw new InvalidDataException(
                            "Windows returned an invalid topology buffer length.");
                    }
                    var bytes = new byte[returnedLength];
                    Marshal.Copy(pointer, bytes, 0, bytes.Length);
                    return bytes;
                }

                var queryError = Marshal.GetLastWin32Error();
                if (queryError != ErrorInsufficientBuffer ||
                    attempt == maximumAttempts)
                {
                    throw new Win32Exception(
                        queryError,
                        $"Topology query failed for relationship {relationship} " +
                        $"(attempt {attempt}/{maximumAttempts}).");
                }
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }
        }

        throw new InvalidOperationException(
            "Windows topology query exhausted its retry budget.");
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLogicalProcessorInformationEx(
        int relationshipType,
        IntPtr buffer,
        ref uint returnedLength);

    [LibraryImport("kernel32.dll")]
    private static partial ushort GetActiveProcessorGroupCount();

    [LibraryImport("kernel32.dll")]
    private static partial uint GetActiveProcessorCount(ushort groupNumber);

    [LibraryImport("shell32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsUserAnAdmin();
}

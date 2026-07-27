using System.ComponentModel;
using System.Runtime.InteropServices;
using CurveAlign.Core.Domain;
using Microsoft.Win32;

namespace CurveAlign.Infrastructure.Topology;

public sealed record LogicalProcessorLocation(int GlobalId, ushort Group, byte ProcessorNumber);

public sealed record PhysicalCoreInfo(
    int PhysicalCoreId,
    IReadOnlyList<LogicalProcessorLocation> LogicalProcessors,
    byte EfficiencyClass,
    bool SmtEnabled);

public sealed record WindowsTopologySnapshot(
    IReadOnlyList<int> ActiveProcessorsPerGroup,
    IReadOnlyList<PhysicalCoreInfo> PhysicalCores)
{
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
    bool IsAmd);

public static partial class WindowsSystemProbe
{
    private const int RelationProcessorCore = 0;
    private const int ErrorInsufficientBuffer = 122;

    public static SystemSnapshot CollectSystemSnapshot()
    {
        var isWindows = OperatingSystem.IsWindows();
        var architecture = RuntimeInformation.OSArchitecture.ToString();
        var vendor = "";
        var model = "";
        if (isWindows)
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            vendor = key?.GetValue("VendorIdentifier")?.ToString() ?? "";
            model = key?.GetValue("ProcessorNameString")?.ToString()?.Trim() ?? "";
        }
        var isAdministrator = isWindows && IsUserAnAdmin();
        var isAmd = vendor.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
                    model.Contains("AMD", StringComparison.OrdinalIgnoreCase);
        return new SystemSnapshot(
            isWindows,
            isWindows && Environment.Is64BitOperatingSystem &&
            OperatingSystem.IsWindowsVersionAtLeast(10),
            isAdministrator,
            architecture,
            vendor,
            model,
            isAmd);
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
        var length = 0u;
        _ = GetLogicalProcessorInformationEx(RelationProcessorCore, IntPtr.Zero, ref length);
        var error = Marshal.GetLastWin32Error();
        if (error != ErrorInsufficientBuffer || length == 0)
            throw new Win32Exception(error, "Topology buffer sizing failed.");
        var pointer = Marshal.AllocHGlobal(checked((int)length));
        try
        {
            if (!GetLogicalProcessorInformationEx(RelationProcessorCore, pointer, ref length))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Topology query failed.");
            var bytes = new byte[length];
            Marshal.Copy(pointer, bytes, 0, bytes.Length);
            return new WindowsTopologySnapshot(activeCounts, ParseProcessorCores(bytes, activeCounts));
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    public static IReadOnlyList<PhysicalCoreInfo> ParseProcessorCores(
        ReadOnlySpan<byte> bytes,
        IReadOnlyList<int> activeProcessorsPerGroup)
    {
        var offsets = new int[activeProcessorsPerGroup.Count];
        for (var index = 1; index < offsets.Length; index++)
            offsets[index] = offsets[index - 1] + activeProcessorsPerGroup[index - 1];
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
                    for (byte processor = 0;
                         processor < activeProcessorsPerGroup[group];
                         processor++)
                    {
                        if ((mask & (1UL << processor)) != 0)
                            logical.Add(new LogicalProcessorLocation(
                                offsets[group] + processor,
                                group,
                                processor));
                    }
                }
                if (logical.Count == 0)
                    throw new InvalidDataException("Physical core has no logical processors.");
                cores.Add(new PhysicalCoreInfo(
                    cores.Count,
                    logical,
                    efficiencyClass,
                    (flags & 1) != 0));
            }
            position += size;
        }
        if (cores.Count == 0)
            throw new InvalidDataException("No processor-core relationships found.");
        return cores;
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

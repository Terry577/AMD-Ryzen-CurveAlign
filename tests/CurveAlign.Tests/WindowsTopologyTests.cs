using CurveAlign.Infrastructure.Topology;

namespace CurveAlign.Tests;

public sealed class WindowsTopologyTests
{
    [Fact]
    public void NumaMappingsIncludeGlobalGroupAndProcessorNumbers()
    {
        var nodeTwo = NumaNodeRecord(
            6,
            2,
            2,
            (0b0101, 0),
            (0b1010, 1));
        var nodeOne = NumaNodeRecord(
            6,
            1,
            2,
            (0b1010, 0),
            (0b0101, 1));

        var mappings = WindowsSystemProbe.ParseNumaNodeMappings(
            [.. nodeTwo, .. nodeOne],
            [4, 4]);

        Assert.Equal([1, 2], mappings.Select(node => node.NodeId));
        Assert.Equal(
            [1, 3, 4, 6],
            mappings[0].LogicalProcessors.Select(processor => processor.GlobalId));
        Assert.Equal(
            [(0, 1), (0, 3), (1, 0), (1, 2)],
            mappings[0].LogicalProcessors.Select(processor =>
                ((int)processor.Group, (int)processor.ProcessorNumber)));
        Assert.Equal(
            [0, 2, 5, 7],
            mappings[1].LogicalProcessors.Select(processor => processor.GlobalId));
    }

    [Fact]
    public void LegacyNumaRelationshipWithZeroGroupCountUsesItsSingleAffinity()
    {
        var record = NumaNodeRecord(
            1,
            7,
            0,
            (0b0110, 0));

        var mapping = Assert.Single(
            WindowsSystemProbe.ParseNumaNodeMappings(record, [4]));

        Assert.Equal(7, mapping.NodeId);
        Assert.Equal(
            [1, 2],
            mapping.LogicalProcessors.Select(processor => processor.GlobalId));
    }

    [Fact]
    public void NumaMappingRejectsLogicalProcessorAssignedToMultipleNodes()
    {
        var first = NumaNodeRecord(6, 0, 1, (0b0001, 0));
        var second = NumaNodeRecord(6, 1, 1, (0b0001, 0));

        Assert.Throws<InvalidDataException>(() =>
            WindowsSystemProbe.ParseNumaNodeMappings(
                [.. first, .. second],
                [4]));
    }

    [Theory]
    [InlineData(87, true)]   // ERROR_INVALID_PARAMETER: pre-Windows 11
    [InlineData(50, true)]   // ERROR_NOT_SUPPORTED
    [InlineData(31, true)]   // ERROR_GEN_FAILURE: Windows 10 22H2 (build 19045)
    [InlineData(122, false)] // ERROR_INSUFFICIENT_BUFFER is normal sizing flow
    [InlineData(0, false)]
    [InlineData(5, false)]   // ERROR_ACCESS_DENIED must stay blocking
    public void NumaNodeExFallbackMatchesUnsupportedRequestErrors(
        int nativeErrorCode,
        bool expected) =>
        Assert.Equal(
            expected,
            WindowsSystemProbe.IsUnsupportedNumaNodeExRequest(nativeErrorCode));

    private static byte[] NumaNodeRecord(
        uint relationship,
        uint nodeId,
        ushort reportedGroupCount,
        params (ulong Mask, ushort Group)[] affinities)
    {
        var affinitySize = IntPtr.Size + 8;
        var bytes = new byte[32 + affinities.Length * affinitySize];
        BitConverter.GetBytes(relationship).CopyTo(bytes, 0);
        BitConverter.GetBytes((uint)bytes.Length).CopyTo(bytes, 4);
        BitConverter.GetBytes(nodeId).CopyTo(bytes, 8);
        BitConverter.GetBytes(reportedGroupCount).CopyTo(bytes, 30);
        for (var index = 0; index < affinities.Length; index++)
        {
            var offset = 32 + index * affinitySize;
            if (IntPtr.Size == 8)
                BitConverter.GetBytes(affinities[index].Mask).CopyTo(bytes, offset);
            else
                BitConverter.GetBytes(checked((uint)affinities[index].Mask))
                    .CopyTo(bytes, offset);
            BitConverter.GetBytes(affinities[index].Group)
                .CopyTo(bytes, offset + IntPtr.Size);
        }
        return bytes;
    }
}

using CurveAlign.Core.Configuration;

namespace CurveAlign.Core.Algorithm;

public static class Limits
{
    public static int ValidateCoOffset(int offset)
    {
        if (offset is < ProductLimits.MinimumCoOffset or > ProductLimits.MaximumCoOffset)
            throw new ArgumentOutOfRangeException(
                nameof(offset),
                $"CO offset must be in [{ProductLimits.MinimumCoOffset}, 0].");
        return offset;
    }

    public static int ValidateHardwareCoOffset(int offset)
    {
        if (offset is < ProductLimits.MinimumHardwareCoOffset or
            > ProductLimits.MaximumHardwareCoOffset)
        {
            throw new ArgumentOutOfRangeException(
                nameof(offset),
                $"Hardware CO offset must be in " +
                $"[{ProductLimits.MinimumHardwareCoOffset}, " +
                $"{ProductLimits.MaximumHardwareCoOffset}].");
        }
        return offset;
    }

    public static int ValidateFmax(int megahertz)
    {
        if (megahertz is < ProductLimits.FmaxStepMhz or > ProductLimits.MaximumFmaxMhz ||
            megahertz % ProductLimits.FmaxStepMhz != 0)
            throw new ArgumentOutOfRangeException(
                nameof(megahertz),
                "FMax must be positive and aligned to 25 MHz.");
        return megahertz;
    }

    public static IReadOnlyDictionary<int, int> ValidateOffsets(
        IReadOnlyDictionary<int, int> offsets)
    {
        ValidateOffsetLayout(offsets);
        foreach (var pair in offsets)
            ValidateCoOffset(pair.Value);
        return offsets;
    }

    public static IReadOnlyDictionary<int, int> ValidateHardwareOffsets(
        IReadOnlyDictionary<int, int> offsets)
    {
        ValidateOffsetLayout(offsets);
        foreach (var pair in offsets)
            ValidateHardwareCoOffset(pair.Value);
        return offsets;
    }

    private static void ValidateOffsetLayout(
        IReadOnlyDictionary<int, int> offsets)
    {
        if (offsets.Count == 0)
            throw new ArgumentException("At least one physical core is required.", nameof(offsets));
        foreach (var pair in offsets)
        {
            if (pair.Key < 0)
                throw new ArgumentException("Physical core IDs cannot be negative.", nameof(offsets));
        }
    }

    public static IReadOnlyList<int> CandidateOffsets(int minimum, int start = 0)
    {
        ValidateCoOffset(minimum);
        ValidateCoOffset(start);
        if (start < minimum)
            throw new ArgumentException("Search start cannot be below the configured floor.");
        return Enumerable.Range(minimum, start - minimum + 1).Reverse().ToArray();
    }
}

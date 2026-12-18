// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Configuration;

namespace CurveAlign.Core.Application;

/// <summary>
/// Generic transport-level validation for values crossing the hardware
/// executor boundary. The calculation engine owns the calculation policy.
/// </summary>
public static class HardwareSafety
{
    public static int ValidateHardwareCoOffset(int offset)
    {
        if (offset is < ProductLimits.MinimumHardwareCoOffset or
            > ProductLimits.MaximumHardwareCoOffset)
        {
            throw new ArgumentOutOfRangeException(nameof(offset));
        }
        return offset;
    }

    public static int ValidateAppliedCoOffset(int offset)
    {
        if (offset is < ProductLimits.MinimumApplicableCoOffset or
            > ProductLimits.MaximumApplicableCoOffset)
        {
            throw new ArgumentOutOfRangeException(nameof(offset));
        }
        return offset;
    }

    public static int ValidateFmax(int megahertz)
    {
        if (megahertz is < ProductLimits.MinimumFmaxMhz or
            > ProductLimits.MaximumFmaxMhz ||
            megahertz % ProductLimits.FmaxStepMhz != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(megahertz));
        }
        return megahertz;
    }

    public static IReadOnlyDictionary<int, int> ValidateAppliedOffsets(
        IReadOnlyDictionary<int, int> offsets)
    {
        ValidateLayout(offsets);
        foreach (var value in offsets.Values)
            ValidateAppliedCoOffset(value);
        return offsets;
    }

    public static IReadOnlyDictionary<int, int> ValidateHardwareOffsets(
        IReadOnlyDictionary<int, int> offsets)
    {
        ValidateLayout(offsets);
        foreach (var value in offsets.Values)
            ValidateHardwareCoOffset(value);
        return offsets;
    }

    private static void ValidateLayout(IReadOnlyDictionary<int, int> offsets)
    {
        ArgumentNullException.ThrowIfNull(offsets);
        if (offsets.Count == 0 || offsets.Keys.Any(core => core < 0))
            throw new ArgumentException("Invalid physical-core layout.", nameof(offsets));
    }
}

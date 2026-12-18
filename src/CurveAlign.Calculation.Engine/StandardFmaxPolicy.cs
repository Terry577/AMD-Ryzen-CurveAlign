// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Calculation.Engine;

internal static class StandardFmaxPolicy
{
    public const int MinimumSupportedFmaxMhz = 1_000;
    public const int MaximumSupportedFmaxMhz = 10_000;

    public static int Resolve(string? cpuModel, int liveFmaxMhz)
    {
        ValidateFmax(liveFmaxMhz);
        return CpuProfilePolicy.TryResolve(cpuModel, out var profile)
            ? profile.StandardFmaxMhz
            : liveFmaxMhz;
    }

    public static bool TryResolve(string? cpuModel, out int fmaxMhz) =>
        TryResolveCore(cpuModel, out fmaxMhz);

    public static int ValidateFmax(int megahertz)
    {
        if (megahertz is < MinimumSupportedFmaxMhz or
            > MaximumSupportedFmaxMhz ||
            megahertz % 25 != 0)
            throw new ArgumentOutOfRangeException(nameof(megahertz));
        return megahertz;
    }

    private static bool TryResolveCore(string? cpuModel, out int fmaxMhz)
    {
        if (CpuProfilePolicy.TryResolve(cpuModel, out var profile))
        {
            fmaxMhz = profile.StandardFmaxMhz;
            return true;
        }
        fmaxMhz = 0;
        return false;
    }
}

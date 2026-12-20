// SPDX-License-Identifier: GPL-3.0-only
using System.Text.Json;
using CurveAlign.Calculation.Engine;

namespace CurveAlign.Infrastructure.Persistence;

public sealed partial class LocalHistory
{
    private sealed record Sweep(DeviceTuningCurveSet Curves, decimal Score, int[] CcdLayout, DateTimeOffset CompletedAt);

    private static Sweep? MakeCurves(CalculationResult result, CalculationCpu cpu, DateTimeOffset finished)
    {
        if (result.ContributionCheckpoints is not { Count: CurveGrid.CurvePointCount * 4 })
            return null;
        var aligned = result.AlignmentResults.ToDictionary(c => c.PhysicalCoreId, c => c.Offset);
        if (!aligned.Keys.Order().SequenceEqual(Enumerable.Range(0, cpu.PhysicalCoreCount)))
            return null;
        var mapping = cpu.Cores.ToDictionary(c => c.PhysicalCoreId, c => c.CcdId);
        DeviceTuningCurveSeries? Series(string phase, int delta)
        {
            var rows = result.ContributionCheckpoints.Where(c => c.Phase == phase).OrderBy(c => c.FmaxMhz).ToList();
            if (rows.Count != CurveGrid.CurvePointCount)
                return null;
            var offsets = aligned.OrderBy(p => p.Key).Select(p => new DeviceTuningCurveCoreOffset(
                p.Key, phase == CurveGrid.ZeroOffsetPhase ? 0 : Math.Clamp(p.Value + delta, CurveGrid.AlignedMinus8Floor, 0))).ToArray();
            var points = new List<DeviceTuningCurvePoint>();
            foreach (var row in rows)
            {
                var expected = result.EffectiveFmaxMhz - CurveGrid.CurveRadiusMhz + points.Count * CurveGrid.CurveStepMhz;
                if (row.FmaxMhz != expected || row.RequestedOffsetDelta != delta ||
                    row.Offsets.Count != offsets.Length ||
                    offsets.Any(c => !row.Offsets.TryGetValue(c.CoreIndex, out var offset) || offset != c.Offset) ||
                    !row.Measurements.Select(m => m.CcdId).Order().SequenceEqual(Enumerable.Range(0, cpu.CcdCount)) ||
                    row.Measurements.Any(m => !mapping.TryGetValue(m.PhysicalCoreId, out var ccd) || ccd != m.CcdId ||
                        m.Offset != row.Offsets[m.PhysicalCoreId] || !double.IsFinite(m.RepresentativeMicrovolts) ||
                        m.RepresentativeMicrovolts is < 500000 or > 2000000))
                    return null;
                points.Add(new DeviceTuningCurvePoint(row.FmaxMhz,
                    (int)Math.Round(row.Measurements.Average(m => m.RepresentativeMicrovolts), MidpointRounding.AwayFromZero)));
            }
            return new DeviceTuningCurveSeries(phase, delta, offsets, points);
        }
        var zero = Series(CurveGrid.ZeroOffsetPhase, 0);
        var current = Series(CurveGrid.AlignedPhase, 0);
        var lower = Series(CurveGrid.AlignedMinus8Phase, -8);
        if (zero is null || current is null || lower is null || Series("aligned_minus_4", -4) is null)
            return null;
        var score = result.ContributionCheckpoints.Where(c => c.Phase == CurveGrid.ZeroOffsetPhase)
            .Sum(c => c.Measurements.Average(m => (decimal)m.RepresentativeMicrovolts));
        return new Sweep(new DeviceTuningCurveSet(zero, current, lower), score,
            mapping.OrderBy(m => m.Key).Select(m => m.Value).ToArray(), finished);
    }

    private static IEnumerable<Sweep> Sweeps(string model, string environment, string topology,
        int cores, int ccd, int standardFmax)
    {
        using var db = Open();
        using var statement = db.CreateCommand();
        // Sweep points use the catalog grid even when the user restores a different entry FMax.
        // Older requests without a restore preference always returned to the standard FMax.
        statement.CommandText = """
            SELECT request,curves FROM sessions WHERE restored IS NOT NULL
                AND json_valid(request) AND json_valid(restored)
                AND json_extract(restored,'$.FmaxMhz') = CASE
                    WHEN json_extract(request,'$.RestoreInitialFmaxOnSuccess') = 1
                    THEN json_extract(request,'$.InitialHardware.FmaxMhz') ELSE $2 END
                AND status='complete' AND environment=$0
                AND topology=$1 AND curves IS NOT NULL ORDER BY finished DESC, id
            """;
        statement.Parameters.AddWithValue("$0", environment);
        statement.Parameters.AddWithValue("$1", topology);
        statement.Parameters.AddWithValue("$2", standardFmax);
        using var rows = statement.ExecuteReader();
        while (rows.Read())
        {
            if (TryReadSweep(rows.GetString(0), rows.GetString(1), model, cores, ccd, standardFmax) is { } sweep)
                yield return sweep;
        }
    }

    private static Sweep? TryReadSweep(string requestJson, string sweepJson, string model, int cores, int ccd, int standardFmax)
    {
        try
        {
            var cpu = JsonSerializer.Deserialize<CalculationStartRequest>(requestJson)?.Cpu;
            if (cpu is null || cpu.Model != model || cpu.CcdCount != ccd || cpu.PhysicalCoreCount != cores)
                return null;
            var sweep = JsonSerializer.Deserialize<Sweep>(sweepJson);
            if (sweep is null || !sweep.CcdLayout.SequenceEqual(cpu.Cores.OrderBy(c => c.PhysicalCoreId).Select(c => c.CcdId)))
                return null;
            var set = sweep.Curves;
            bool Valid(DeviceTuningCurveSeries series, string phase, int delta) =>
                series.Phase == phase && series.RequestedOffsetDelta == delta &&
                series.Offsets.Count == cores && series.Points.Count == CurveGrid.CurvePointCount &&
                !series.Offsets.Where((p, i) => p.CoreIndex != i || p.Offset is < CurveGrid.AlignedMinus8Floor or > 0).Any() &&
                !series.Points.Where((p, i) => p.FmaxMhz != standardFmax - CurveGrid.CurveRadiusMhz + i * CurveGrid.CurveStepMhz ||
                    p.RepresentativeMicrovolts is < 500000 or > 2000000).Any();
            if (Valid(set.ZeroOffset, CurveGrid.ZeroOffsetPhase, 0) && Valid(set.Aligned, CurveGrid.AlignedPhase, 0) &&
                Valid(set.AlignedMinus8, CurveGrid.AlignedMinus8Phase, -8) &&
                set.ZeroOffset.Offsets.All(c => c.Offset == 0) &&
                set.AlignedMinus8.Offsets.All(c => c.Offset == Math.Max(CurveGrid.AlignedMinus8Floor, set.Aligned.Offsets[c.CoreIndex].Offset - 8)))
                return sweep;
            return null;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or NullReferenceException)
        {
            // Skip damaged display projections. Execution revalidates offsets and hardware independently.
            return null;
        }
    }

    public static DeviceTuningCurveResolution Tuning(string model, string environment, string topology,
        int cores, int ccd, int standardFmax)
    {
        var latest = Sweeps(model, environment, topology, cores, ccd, standardFmax).FirstOrDefault();
        return new(model, environment, topology, cores, ccd, standardFmax,
            standardFmax - CurveGrid.CurveRadiusMhz, standardFmax + CurveGrid.CurveRadiusMhz,
            CurveGrid.CurveStepMhz, CurveGrid.CurvePointCount,
            latest?.Curves, latest?.CompletedAt);
    }

    public static SiliconQualityCurveResolution Quality(string model, string environment, string topology,
        int cores, int ccd, int standardFmax)
    {
        var history = Sweeps(model, environment, topology, cores, ccd, standardFmax).ToArray();
        static SiliconQualityCurveSeries? Series(Sweep? sweep) => sweep is null ? null :
            new SiliconQualityCurveSeries(sweep.Curves.ZeroOffset.Points.Select(p =>
                new SiliconQualityCurvePoint(p.FmaxMhz, p.RepresentativeMicrovolts)).ToArray());
        var latest = history.FirstOrDefault();
        return new(model, standardFmax, standardFmax - CurveGrid.CurveRadiusMhz, standardFmax + CurveGrid.CurveRadiusMhz,
            CurveGrid.CurveStepMhz, CurveGrid.CurvePointCount,
            history.Length > 1 ? Series(history.MinBy(s => s.Score)) : null,
            history.Length > 1 ? Series(history.MaxBy(s => s.Score)) : null,
            Series(latest), SampleCount: history.Length, LatestAt: latest?.CompletedAt, CcdLayout: latest?.CcdLayout);
    }
}

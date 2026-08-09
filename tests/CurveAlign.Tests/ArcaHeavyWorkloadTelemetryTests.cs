using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Sensors;

namespace CurveAlign.Tests;

public sealed class ArcaHeavyWorkloadTelemetryTests
{
    private const string Canonical =
        "{\"kind\":\"telemetry\",\"schemaVersion\":1," +
        "\"sequence\":0,\"elapsedMilliseconds\":125," +
        "\"timestampUtc\":\"2026-08-10T01:02:03.4567890+00:00\"," +
        "\"vcoreVolts\":1.184," +
        "\"cpuTemperatureCelsius\":74.625," +
        "\"temperatureSource\":\"tctl-tdie\"}";

    [Fact]
    public void StrictProtocolParsesTheCanonicalSample()
    {
        var sample = ArcaHeavyWorkloadTelemetryProtocol.Parse(Canonical);

        Assert.Equal(0, sample.Sequence);
        Assert.Equal(125, sample.ElapsedMilliseconds);
        Assert.Equal(TimeSpan.Zero, sample.WallTimeUtc.Offset);
        Assert.Equal(1.184, sample.VcoreVolts);
        Assert.Equal(74.625, sample.CpuTemperatureCelsius);
        Assert.Equal("tctl-tdie", sample.Source);
    }

    public static TheoryData<string> InvalidSamples => new()
    {
        Canonical.Replace("\"telemetry\"", "\"cpu-telemetry\"", StringComparison.Ordinal),
        Canonical.Replace("\"schemaVersion\":1", "\"schemaVersion\":2", StringComparison.Ordinal),
        Canonical.Replace("\"schemaVersion\":1", "\"schemaVersion\":\"1\"", StringComparison.Ordinal),
        Canonical.Replace("\"sequence\":0", "\"sequence\":-1", StringComparison.Ordinal),
        Canonical.Replace("\"elapsedMilliseconds\":125", "\"elapsedMilliseconds\":-1", StringComparison.Ordinal),
        Canonical.Replace("+00:00", "Z", StringComparison.Ordinal),
        Canonical.Replace("+00:00", "+01:00", StringComparison.Ordinal),
        Canonical.Replace("\"vcoreVolts\":1.184", "\"vcoreVolts\":0", StringComparison.Ordinal),
        Canonical.Replace("\"vcoreVolts\":1.184", "\"vcoreVolts\":2.001", StringComparison.Ordinal),
        Canonical.Replace("\"vcoreVolts\":1.184", "\"vcoreVolts\":\"1.184\"", StringComparison.Ordinal),
        Canonical.Replace("\"cpuTemperatureCelsius\":74.625", "\"cpuTemperatureCelsius\":-50.001", StringComparison.Ordinal),
        Canonical.Replace("\"cpuTemperatureCelsius\":74.625", "\"cpuTemperatureCelsius\":150.001", StringComparison.Ordinal),
        Canonical.Replace("\"tctl-tdie\"", "\"ccd1\"", StringComparison.Ordinal),
        Canonical.Replace("\"kind\":\"telemetry\",", "", StringComparison.Ordinal),
        Canonical.Replace("\"kind\":\"telemetry\",", "\"kind\":\"telemetry\",\"kind\":\"telemetry\",", StringComparison.Ordinal),
        Canonical.Replace("\"schemaVersion\":1,", "\"unknown\":0,\"schemaVersion\":1,", StringComparison.Ordinal),
        Canonical.Replace("\"kind\":\"telemetry\",\"schemaVersion\":1", "\"schemaVersion\":1,\"kind\":\"telemetry\"", StringComparison.Ordinal),
        "[]",
        "not-json",
        "",
    };

    [Theory]
    [MemberData(nameof(InvalidSamples))]
    public void StrictProtocolRejectsAnyContractDeviation(string sample)
    {
        Assert.Throws<SensorException>(() =>
            ArcaHeavyWorkloadTelemetryProtocol.Parse(sample));
    }

    [Fact]
    public void StrictProtocolAcceptsOnlyTheClosedNumericRanges()
    {
        var minimum = Canonical
            .Replace("\"vcoreVolts\":1.184", "\"vcoreVolts\":0.0001", StringComparison.Ordinal)
            .Replace("\"cpuTemperatureCelsius\":74.625", "\"cpuTemperatureCelsius\":-50", StringComparison.Ordinal);
        var maximum = Canonical
            .Replace("\"vcoreVolts\":1.184", "\"vcoreVolts\":2", StringComparison.Ordinal)
            .Replace("\"cpuTemperatureCelsius\":74.625", "\"cpuTemperatureCelsius\":150", StringComparison.Ordinal);

        Assert.Equal(-50, ArcaHeavyWorkloadTelemetryProtocol.Parse(minimum)
            .CpuTemperatureCelsius);
        Assert.Equal(2, ArcaHeavyWorkloadTelemetryProtocol.Parse(maximum)
            .VcoreVolts);
    }

    [Fact]
    public void TrackerRequiresSequenceZeroThenExactContinuityAndIncreasingTime()
    {
        var tracker = new ArcaHeavyWorkloadTelemetryTracker();
        var first = Sample(sequence: 0, elapsed: 0);
        tracker.Advance(first);
        tracker.Advance(Sample(sequence: 1, elapsed: 500));

        Assert.Throws<SensorException>(() =>
            tracker.Advance(Sample(sequence: 3, elapsed: 1000)));

        tracker.Reset();
        Assert.Throws<SensorException>(() =>
            tracker.Advance(Sample(sequence: 1, elapsed: 0)));
        tracker.Reset();
        tracker.Advance(first);
        Assert.Throws<SensorException>(() =>
            tracker.Advance(Sample(sequence: 1, elapsed: 0)));
    }

    [Fact]
    public void ProviderPinsCadenceAndStaleBoundary()
    {
        Assert.Equal(
            500,
            ArcaHeavyWorkloadTelemetryProvider.StreamIntervalMilliseconds);
        Assert.Equal(
            TimeSpan.FromSeconds(1.5),
            ArcaHeavyWorkloadTelemetryProvider.StaleAfter);
        Assert.Equal(
            TimeSpan.FromSeconds(5),
            ArcaHeavyWorkloadTelemetryProvider.CleanupTimeout);
    }

    private static HeavyWorkloadTelemetrySample Sample(
        long sequence,
        long elapsed) =>
        new(
            sequence,
            elapsed,
            DateTimeOffset.UnixEpoch,
            1.1,
            70,
            "tctl-tdie");
}

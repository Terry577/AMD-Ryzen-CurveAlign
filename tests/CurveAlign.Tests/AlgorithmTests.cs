using CurveAlign.Core.Algorithm;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Application;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Mock;
using CurveAlign.Infrastructure.Ranking;

namespace CurveAlign.Tests;

public sealed class AlgorithmTests
{
    [Fact]
    public void SensorSelectionUsesSavedChoiceBeforeAutomaticDefault()
    {
        var sensors = Sensors();
        Assert.Equal(
            "chipset",
            SensorSelection.SelectPreferred(
                sensors,
                "chipset",
                "/lpc/0",
                "Chipset")?.SensorId);
    }

    [Fact]
    public void SensorSelectionAcceptsLegacyHardwareNameIdentity()
    {
        var sensors = Sensors();
        Assert.Equal(
            "chipset",
            SensorSelection.SelectPreferred(
                sensors,
                "chipset",
                "Nuvoton",
                "Chipset")?.SensorId);
    }

    [Fact]
    public void SensorSelectionRejectsSavedIdentityFromDifferentHardware()
    {
        var sensors = Sensors();
        Assert.Equal(
            "vcore",
            SensorSelection.SelectPreferred(
                sensors,
                "chipset",
                "/different/0",
                "Chipset")?.SensorId);
    }

    [Fact]
    public void SensorSelectionDefaultsToVcore()
    {
        var sensors = Sensors();
        Assert.Equal("vcore", SensorSelection.SelectPreferred(sensors, "")?.SensorId);
    }

    [Fact]
    public void SensorSelectionDoesNotGuessWhenVcoreIsUnavailable()
    {
        var sensors = Sensors().Where(sensor => sensor.SensorId != "vcore").ToArray();
        Assert.Null(SensorSelection.SelectPreferred(sensors, ""));
    }

    [Fact]
    public void SensorSelectionPrefersUsableCpuVcore()
    {
        var sensors = new[]
        {
            new VoltageSensor("board", "Board", "Vcore", "Voltage", 1.2, "test")
            {
                HardwareId = "/board/0",
                HardwareType = "Motherboard",
            },
            new VoltageSensor("cpu", "CPU", "CPU Vcore", "Voltage", 1.21, "test")
            {
                HardwareId = "/cpu/0",
                HardwareType = "Cpu",
            },
        };

        Assert.Equal("cpu", SensorSelection.SelectPreferred(sensors, "")?.SensorId);
    }

    [Fact]
    public void SensorSelectionDoesNotAutoSelectUnavailableVcore()
    {
        var sensors = new[]
        {
            new VoltageSensor("vcore", "CPU", "Vcore", "Voltage", null, "test")
            {
                HardwareId = "/cpu/0",
                HardwareType = "Cpu",
            },
        };

        Assert.Null(SensorSelection.SelectPreferred(sensors, ""));
        Assert.Null(SensorSelection.SelectPreferred(
            sensors,
            "vcore",
            "/cpu/0",
            "Vcore"));
    }

    [Theory]
    [InlineData(-50)]
    [InlineData(-1)]
    [InlineData(0)]
    public void CoOffsetsAcceptProductBoundary(int value) =>
        Assert.Equal(value, Limits.ValidateCoOffset(value));

    [Theory]
    [InlineData(-51)]
    [InlineData(1)]
    public void CoOffsetsRejectOutsideProductBoundary(int value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Limits.ValidateCoOffset(value));

    [Theory]
    [InlineData(-50)]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(50)]
    public void HardwareCoOffsetsAcceptObservedAndRestorableBoundary(int value) =>
        Assert.Equal(value, Limits.ValidateHardwareCoOffset(value));

    [Theory]
    [InlineData(-51)]
    [InlineData(51)]
    public void HardwareCoOffsetsRejectValuesTheSmuCannotRepresent(int value) =>
        Assert.Throws<ArgumentOutOfRangeException>(
            () => Limits.ValidateHardwareCoOffset(value));

    [Fact]
    public void CandidateOffsetsDescendToConfiguredFloor() =>
        Assert.Equal([0, -1, -2, -3], Limits.CandidateOffsets(-3));

    [Fact]
    public void NearestCandidateBreaksTieTowardZero()
    {
        var stats = Statistics();
        var first = Measurement(-3, 1.21, 1.20, stats);
        var second = Measurement(-4, 1.19, 1.20, stats);
        Assert.Equal(-3, Matching.SelectNearest(first, second).Offset);
    }

    [Fact]
    public void VoltageTargetsFollowFiftyThenTwentyMillivoltGrid()
    {
        Assert.Equal(1.20, VoltageProfiles.NextLowerTarget(1.2216), 4);
        Assert.Equal(1.15, VoltageProfiles.NextLowerTarget(1.20), 4);
        Assert.Equal(1.18, VoltageProfiles.FollowingTarget(1.20), 4);
    }

    [Fact]
    public void SamplingUsesMiddleFiftyPercentMean()
    {
        var samples = Enumerable.Range(0, 20)
            .Select(index => new VoltageSample(
                1_000_000L * (index + 1),
                DateTimeOffset.UnixEpoch.AddMilliseconds(index),
                index is 0 ? 0.5 : index is 19 ? 2.0 : 1.2,
                "sensor",
                "test"))
            .ToArray();
        var result = Sampling.Calculate(samples);
        Assert.Equal(1.2, result.TrimmedMeanV, 6);
    }

    [Fact]
    public void SamplingTrimsTwentyFivePercentFromEachTail()
    {
        var result = Sampling.Calculate(VoltageSamples(
            0.5,
            1.1,
            1.2,
            1.3,
            1.4,
            1.5,
            1.6,
            2.0));

        Assert.Equal(1.35, result.TrimmedMeanV, 6);
    }

    [Fact]
    public void SamplingUsesSymmetricFloorTrimForNonMultipleOfFour()
    {
        var result = Sampling.Calculate(VoltageSamples(
            0.5,
            1.1,
            1.2,
            1.3,
            1.4,
            2.0));

        Assert.Equal(1.25, result.TrimmedMeanV, 6);
    }

    [Fact]
    public void SamplingKeepsSmallValidWindowsInsteadOfTrimmingEverything()
    {
        var result = Sampling.Calculate(VoltageSamples(1.1, 1.3));

        Assert.Equal(1.2, result.TrimmedMeanV, 6);
    }

    [Fact]
    public async Task MockBackendRejectsIncompleteCoreLayout()
    {
        var backend = new MockCurveOptimizerBackend(Topology(4));
        await Assert.ThrowsAsync<BackendException>(
            () => backend.SetOffsetsAsync(
                new Dictionary<int, int> { [0] = 0, [1] = -1 },
                CancellationToken.None));
    }

    [Fact]
    public async Task MockSessionCompletesAndRestoresCoAndFmax()
    {
        var topology = Topology(4);
        var backend = new MockCurveOptimizerBackend(topology);
        var originalOffsets = new Dictionary<int, int>
        {
            [0] = 10,
            [1] = -4,
            [2] = 0,
            [3] = 6,
        };
        await backend.SetOffsetsAsync(originalOffsets, CancellationToken.None);
        var workload = new MockWorkloadController(topology);
        var targets = new Dictionary<int, int>
        {
            [0] = -1,
            [1] = -4,
            [2] = -7,
            [3] = -10,
        };
        var provider = new MockVoltageProvider(backend, workload, targets);
        var engine = new AlignmentEngine(
            backend,
            provider,
            workload,
            new ManualCoreRankingProvider(topology, [0, 1, 2, 3]),
            new CpuInfo("AuthenticAMD", "Mock CPU", 4, 8, true),
            new AlgorithmSettings
            {
                MinimumOffset = -15,
                MinimumValidSamples = 2,
                SampleWindow = TimeSpan.FromMilliseconds(1),
                SettleTime = TimeSpan.Zero,
            },
            new SamplingSettings { TargetInterval = TimeSpan.FromMilliseconds(1) },
            backend,
            5250,
            (_, _) => Task.CompletedTask);

        var result = await engine.RunAsync("mock/core-voltage", CancellationToken.None);

        Assert.Equal("completed", result.Status);
        Assert.True(result.RestoredToZero);
        Assert.True(result.RestoredOriginalHardwareState);
        Assert.Equal(
            originalOffsets.OrderBy(pair => pair.Key),
            result.InitialOffsets.OrderBy(pair => pair.Key));
        Assert.Equal(
            originalOffsets.OrderBy(pair => pair.Key),
            result.RestoredOffsets.OrderBy(pair => pair.Key));
        Assert.True(result.RestoredFmax);
        Assert.Equal(4, result.Results.Count);
        var zeroOffsetBaseline = Assert.Single(result.ZeroOffsetBaselines);
        Assert.Equal(0, zeroOffsetBaseline.CcdId);
        Assert.Equal(0, zeroOffsetBaseline.PhysicalCoreId);
        Assert.Equal(
            zeroOffsetBaseline.Measurement.Statistics.SampleCount,
            zeroOffsetBaseline.Measurement.Samples.Count);
        Assert.NotEmpty(zeroOffsetBaseline.Measurement.Samples);
        Assert.Equal(4, result.RankingBaselines.Count);
        Assert.Equal(
            [0, 1, 2, 3],
            result.RankingBaselines.Select(item => item.PhysicalCoreId));
        Assert.All(
            result.RankingBaselines,
            baseline => Assert.NotEmpty(baseline.Measurement.Samples));
        var defaultProfile = Assert.Single(result.VoltageProfiles);
        Assert.True(defaultProfile.IsDefaultProfile);
        Assert.All(defaultProfile.Results, core => Assert.Equal(0, core.Offset));
        Assert.Equal(
            originalOffsets.OrderBy(pair => pair.Key),
            (await backend.GetOffsetsAsync(CancellationToken.None))
            .OrderBy(pair => pair.Key));
        Assert.Equal(5225, await backend.GetFmaxAsync(CancellationToken.None));
    }

    [Fact]
    public async Task FirmwareClampedFmaxUsesActualValueForCompletedSession()
    {
        var topology = Topology(2);
        var inner = new MockCurveOptimizerBackend(topology, initialFmaxMhz: 5200);
        var backend = new ClampedFmaxBackend(inner, maximumFmaxMhz: 5225);
        var workload = new MockWorkloadController(topology);
        var provider = new MockVoltageProvider(
            inner,
            workload,
            new Dictionary<int, int> { [0] = -2, [1] = -4 });
        var appliedEvents = new List<AlignmentEvent>();
        var engine = new AlignmentEngine(
            backend,
            provider,
            workload,
            new ManualCoreRankingProvider(topology, [0, 1]),
            new CpuInfo("AuthenticAMD", "Mock CPU", 2, 4, true),
            new AlgorithmSettings
            {
                MinimumOffset = -5,
                MinimumValidSamples = 2,
                SampleWindow = TimeSpan.FromMilliseconds(1),
                SettleTime = TimeSpan.Zero,
            },
            new SamplingSettings { TargetInterval = TimeSpan.FromMilliseconds(1) },
            backend,
            5250,
            (_, _) => Task.CompletedTask);
        engine.EventEmitted += (_, message) =>
        {
            if (message.Name == "fmax_applied")
                appliedEvents.Add(message);
        };

        var result = await engine.RunAsync(
            "mock/core-voltage",
            CancellationToken.None);

        Assert.Equal("completed", result.Status);
        Assert.Equal(5200, result.OriginalFmaxMhz);
        Assert.Equal(5225, result.TestFmaxMhz);
        Assert.True(result.RestoredFmax);
        Assert.Equal(5200, await backend.GetFmaxAsync(CancellationToken.None));
        var applied = Assert.Single(appliedEvents);
        Assert.Equal(5250, applied.Data["requested_fmax_mhz"]);
        Assert.Equal(5225, applied.Data["actual_fmax_mhz"]);
        Assert.Equal(true, applied.Data["firmware_clamped"]);
    }

    [Fact]
    public async Task CancellationStillRestoresAllCoreOffsets()
    {
        var topology = Topology(2);
        var backend = new MockCurveOptimizerBackend(topology);
        var originalOffsets = new Dictionary<int, int> { [0] = 10, [1] = -4 };
        await backend.SetOffsetsAsync(originalOffsets, CancellationToken.None);
        var workload = new MockWorkloadController(topology);
        var provider = new MockVoltageProvider(
            backend,
            workload,
            new Dictionary<int, int> { [0] = -2, [1] = -4 });
        using var cancellation = new CancellationTokenSource();
        var engine = new AlignmentEngine(
            backend,
            provider,
            workload,
            new ManualCoreRankingProvider(topology, [0, 1]),
            new CpuInfo("AuthenticAMD", "Mock CPU", 2, 4, true),
            new AlgorithmSettings
            {
                MinimumOffset = -5,
                MinimumValidSamples = 2,
                SampleWindow = TimeSpan.FromMilliseconds(1),
                SettleTime = TimeSpan.Zero,
            },
            new SamplingSettings { TargetInterval = TimeSpan.FromMilliseconds(1) },
            settleOverride: (_, _) => Task.CompletedTask);
        engine.EventEmitted += (_, message) =>
        {
            if (message.Name == "candidate_started")
                cancellation.Cancel();
        };

        var result = await engine.RunAsync("mock/core-voltage", cancellation.Token);

        Assert.Equal("cancelled", result.Status);
        Assert.True(result.RestoredToZero);
        Assert.Equal(
            originalOffsets.OrderBy(pair => pair.Key),
            result.InitialOffsets.OrderBy(pair => pair.Key));
        Assert.Equal(
            originalOffsets.OrderBy(pair => pair.Key),
            result.RestoredOffsets.OrderBy(pair => pair.Key));
        Assert.Equal(
            originalOffsets.OrderBy(pair => pair.Key),
            (await backend.GetOffsetsAsync(CancellationToken.None))
            .OrderBy(pair => pair.Key));
    }

    [Fact]
    public async Task TwelveCoreMockSessionUsesDynamicTopology()
    {
        const int coreCount = 12;
        var topology = Topology(coreCount);
        var backend = new MockCurveOptimizerBackend(topology);
        var workload = new MockWorkloadController(topology);
        var ranking = Enumerable.Range(0, coreCount).Reverse().ToArray();
        var targets = ranking.Select((core, index) => new
        {
            Core = core,
            Offset = -Math.Min(index * 2, 20),
        }).ToDictionary(item => item.Core, item => item.Offset);
        var engine = new AlignmentEngine(
            backend,
            new MockVoltageProvider(backend, workload, targets),
            workload,
            new ManualCoreRankingProvider(topology, ranking),
            new CpuInfo("AuthenticAMD", "12-core mock", coreCount, coreCount * 2, true),
            new AlgorithmSettings
            {
                MinimumOffset = -20,
                MinimumValidSamples = 2,
                SampleWindow = TimeSpan.FromMilliseconds(1),
                SettleTime = TimeSpan.Zero,
            },
            new SamplingSettings { TargetInterval = TimeSpan.FromMilliseconds(1) },
            settleOverride: (_, _) => Task.CompletedTask);

        var result = await engine.RunAsync("mock/core-voltage", CancellationToken.None);

        Assert.Equal(coreCount, result.Results.Count);
        Assert.Equal(ranking, result.CoreRanking);
        Assert.True(result.RestoredToZero);
    }

    [Fact]
    public async Task DualCcdSessionRanksAndSelectsReferencesWithinEachCcd()
    {
        const int coreCount = 12;
        var topology = Topology(coreCount);
        var ccdTopology = CoreCcdTopology.Create(
            topology,
            2,
            Enumerable.Range(0, coreCount).ToDictionary(
                core => core,
                core => core / 6));
        var backend = new MockCurveOptimizerBackend(topology);
        var workload = new MockWorkloadController(topology);
        var targets = Enumerable.Range(0, coreCount).ToDictionary(
            core => core,
            core => core < 6 ? -core * 2 : -10 - (core - 6) * 2);
        var references = new List<(int Ccd, int Core)>();
        var engine = new AlignmentEngine(
            backend,
            new MockVoltageProvider(backend, workload, targets),
            workload,
            new ManualCoreRankingProvider(
                topology,
                Enumerable.Range(0, coreCount).ToArray(),
                ccdTopology),
            new CpuInfo("AuthenticAMD", "12-core dual CCD mock", 12, 24, true),
            new AlgorithmSettings
            {
                MinimumOffset = -20,
                MinimumValidSamples = 2,
                SampleWindow = TimeSpan.FromMilliseconds(1),
                SettleTime = TimeSpan.Zero,
            },
            new SamplingSettings { TargetInterval = TimeSpan.FromMilliseconds(1) },
            settleOverride: (_, _) => Task.CompletedTask,
            ccdTopology: ccdTopology);
        engine.EventEmitted += (_, message) =>
        {
            if (message.Name == "reference_selected")
                references.Add((
                    Convert.ToInt32(
                        message.Data["ccd_id"],
                        System.Globalization.CultureInfo.InvariantCulture),
                    Convert.ToInt32(
                        message.Data["core_id"],
                        System.Globalization.CultureInfo.InvariantCulture)));
        };

        var result = await engine.RunAsync("mock/core-voltage", CancellationToken.None);

        Assert.Equal(2, result.CcdCount);
        Assert.Collection(
            result.CcdResults,
            ccd =>
            {
                Assert.Equal(0, ccd.CcdId);
                Assert.Equal(0, ccd.ReferenceCoreId);
                Assert.Equal(6, ccd.CoreRanking.Count);
            },
            ccd =>
            {
                Assert.Equal(1, ccd.CcdId);
                Assert.Equal(6, ccd.ReferenceCoreId);
                Assert.Equal(6, ccd.CoreRanking.Count);
            });
        Assert.Equal([(0, 0), (1, 6)], references);
        Assert.Equal([0, 1], result.ZeroOffsetBaselines.Select(item => item.CcdId));
        Assert.All(
            result.ZeroOffsetBaselines,
            baseline =>
            {
                Assert.NotEmpty(baseline.Measurement.Samples);
                Assert.Equal(
                    baseline.Measurement.Statistics.SampleCount,
                    baseline.Measurement.Samples.Count);
            });
        Assert.Equal(12, result.RankingBaselines.Count);
        Assert.Equal(
            Enumerable.Range(0, 12),
            result.RankingBaselines
                .Select(item => item.PhysicalCoreId)
                .Order());
        Assert.True(result.Results.Single(item => item.PhysicalCoreId == 0).IsGoldCore);
        var ccd1First = result.Results.Single(item => item.PhysicalCoreId == 6);
        Assert.Equal(1, ccd1First.QualityRank);
        Assert.False(ccd1First.IsGoldCore);
        Assert.False(ccd1First.IsSilverCore);
        Assert.NotEqual(
            result.CcdResults[0].ReferenceVoltageV,
            result.CcdResults[1].ReferenceVoltageV);
    }

    [Fact]
    public async Task DualCcdVoltageProfilesKeepTheOtherCcdAtItsAlignedOffsets()
    {
        const int coreCount = 4;
        var topology = Topology(coreCount);
        var ccdTopology = CoreCcdTopology.Create(
            topology,
            2,
            new Dictionary<int, int>
            {
                [0] = 0,
                [1] = 0,
                [2] = 1,
                [3] = 1,
            });
        var backend = new MockCurveOptimizerBackend(topology);
        var workload = new MockWorkloadController(topology);
        var targetLayouts = new Dictionary<int, IReadOnlyDictionary<int, int>>();
        var engine = new AlignmentEngine(
            backend,
            new MockVoltageProvider(
                backend,
                workload,
                new Dictionary<int, int>
                {
                    [0] = 0,
                    [1] = -1,
                    [2] = 0,
                    [3] = -1,
                }),
            workload,
            new ManualCoreRankingProvider(topology, [0, 1, 2, 3], ccdTopology),
            new CpuInfo("AuthenticAMD", "4-core dual CCD mock", 4, 8, true),
            new AlgorithmSettings
            {
                MinimumOffset = -2,
                MinimumValidSamples = 2,
                SampleWindow = TimeSpan.FromMilliseconds(1),
                SettleTime = TimeSpan.Zero,
                EnableVoltageLimitTest = true,
            },
            new SamplingSettings { TargetInterval = TimeSpan.FromMilliseconds(1) },
            settleOverride: (_, _) => Task.CompletedTask,
            ccdTopology: ccdTopology);
        engine.EventEmitted += (_, message) =>
        {
            if (message.Name == "voltage_profile_started")
                targetLayouts[Convert.ToInt32(
                    message.Data["ccd_id"],
                    System.Globalization.CultureInfo.InvariantCulture)] =
                    Assert.IsAssignableFrom<IReadOnlyDictionary<int, int>>(
                        message.Data["offsets"]);
        };

        var result = await engine.RunAsync("mock/core-voltage", CancellationToken.None);

        Assert.Equal(4, result.VoltageProfiles.Count);
        Assert.Equal(-2, targetLayouts[0][0]);
        Assert.Equal(-2, targetLayouts[0][1]);
        Assert.Equal(0, targetLayouts[0][2]);
        Assert.Equal(-1, targetLayouts[0][3]);
        Assert.Equal(0, targetLayouts[1][0]);
        Assert.Equal(-1, targetLayouts[1][1]);
        Assert.Equal(-2, targetLayouts[1][2]);
        Assert.Equal(-2, targetLayouts[1][3]);
    }

    [Fact]
    public async Task DualCcdVoltageProfilesAdvanceInSharedRoundsWithOneDecision()
    {
        const int coreCount = 4;
        var topology = Topology(coreCount);
        var ccdTopology = CoreCcdTopology.Create(
            topology,
            2,
            new Dictionary<int, int>
            {
                [0] = 0,
                [1] = 0,
                [2] = 1,
                [3] = 1,
            });
        var backend = new MockCurveOptimizerBackend(topology);
        var workload = new MockWorkloadController(topology);
        var order = new List<string>();
        var alignedStarts = new Dictionary<int, IReadOnlyDictionary<int, int>>();
        var alignedVoltages = new Dictionary<int, double>();
        var displayedAlignedProfiles = new Dictionary<int, VoltageProfileResult>();
        var firstTargets = new Dictionary<int, double>();
        var decisionCount = 0;
        var engine = new AlignmentEngine(
            backend,
            new MockVoltageProvider(
                backend,
                workload,
                Enumerable.Range(0, coreCount).ToDictionary(
                    core => core,
                    core => core < 2 ? 0 : -10)),
            workload,
            new ManualCoreRankingProvider(topology, [0, 1, 2, 3], ccdTopology),
            new CpuInfo("AuthenticAMD", "4-core dual CCD mock", 4, 8, true),
            new AlgorithmSettings
            {
                MinimumOffset = -10,
                MinimumValidSamples = 2,
                SampleWindow = TimeSpan.FromMilliseconds(1),
                SettleTime = TimeSpan.Zero,
                EnableVoltageLimitTest = true,
            },
            new SamplingSettings { TargetInterval = TimeSpan.FromMilliseconds(1) },
            settleOverride: (_, _) => Task.CompletedTask,
            ccdTopology: ccdTopology);
        engine.EventEmitted += (_, message) =>
        {
            if (message.Name == "default_profile_started")
                order.Add($"default:{message.Data["ccd_id"]}");
            else if (message.Name == "voltage_profile_started")
            {
                var ccdId = Convert.ToInt32(
                    message.Data["ccd_id"],
                    System.Globalization.CultureInfo.InvariantCulture);
                order.Add($"target:{message.Data["ccd_id"]}");
                firstTargets.TryAdd(
                    ccdId,
                    Convert.ToDouble(
                        message.Data["target_voltage_v"],
                        System.Globalization.CultureInfo.InvariantCulture));
            }
            else if (message.Name == "voltage_limit_aligned_start_completed")
            {
                var ccdId = Convert.ToInt32(
                    message.Data["ccd_id"],
                    System.Globalization.CultureInfo.InvariantCulture);
                alignedStarts[ccdId] =
                    Assert.IsAssignableFrom<IReadOnlyDictionary<int, int>>(
                        message.Data["offsets"]);
                alignedVoltages[ccdId] = Convert.ToDouble(
                    message.Data["target_voltage_v"],
                    System.Globalization.CultureInfo.InvariantCulture);
                displayedAlignedProfiles[ccdId] =
                    Assert.IsType<VoltageProfileResult>(message.Data["profile"]);
            }
        };
        engine.TargetDecisionAsync = (_, _, _) =>
        {
            decisionCount++;
            order.Add("decision");
            return Task.FromResult(true);
        };

        var result = await engine.RunAsync("mock/core-voltage", CancellationToken.None);

        Assert.Equal(
            [
                "default:0",
                "default:1",
                "target:0",
                "target:1",
                "decision",
                "target:0",
                "target:1",
                "decision",
                "target:0",
                "target:1",
            ],
            order);
        Assert.Equal(2, decisionCount);
        Assert.Equal(
            [4, 4],
            result.VoltageProfiles
                .GroupBy(profile => profile.CcdId)
                .OrderBy(group => group.Key)
                .Select(group => group.Count()));
        Assert.All(
            result.VoltageProfiles.Where(profile => profile.IsDefaultProfile),
            profile => Assert.All(
                profile.Results,
                core => Assert.Equal(0, core.Offset)));
        var finalOffsets = result.Results.ToDictionary(
            item => item.PhysicalCoreId,
            item => item.CalculatedOffset);
        Assert.All(
            alignedStarts,
            item => Assert.Equal(
                finalOffsets.OrderBy(pair => pair.Key),
                item.Value.OrderBy(pair => pair.Key)));
        Assert.All(
            alignedVoltages,
            item => Assert.Equal(
                VoltageProfiles.NextLowerTarget(item.Value),
                firstTargets[item.Key],
                6));
        Assert.All(
            displayedAlignedProfiles,
            item =>
            {
                Assert.False(item.Value.IsDefaultProfile);
                Assert.Equal(item.Key, item.Value.CcdId);
                Assert.Equal(
                    result.Results
                        .Where(core => core.CcdId == item.Key)
                        .OrderBy(core => core.PhysicalCoreId)
                        .Select(core => core.CalculatedOffset),
                    item.Value.Results
                        .OrderBy(core => core.PhysicalCoreId)
                        .Select(core => core.Offset));
            });
        Assert.DoesNotContain(
            result.VoltageProfiles,
            profile => displayedAlignedProfiles.ContainsValue(profile));
        Assert.Equal(
            displayedAlignedProfiles.OrderBy(item => item.Key).Select(item => item.Value),
            result.AlignedStartingProfiles.OrderBy(profile => profile.CcdId));
        Assert.All(
            result.AlignedStartingProfiles,
            profile => Assert.NotEmpty(
                Assert.Single(
                    profile.Results,
                    core => core.Measurements.Count > 0)
                    .Measurements[0]
                    .Samples));
    }

    [Fact]
    public async Task SensorFailureStillRestoresAllCoreOffsets()
    {
        var topology = Topology(2);
        var backend = new MockCurveOptimizerBackend(topology);
        var originalOffsets = new Dictionary<int, int> { [0] = 10, [1] = -5 };
        await backend.SetOffsetsAsync(originalOffsets, CancellationToken.None);
        var workload = new MockWorkloadController(topology);
        var engine = CreateFailureEngine(
            topology,
            backend,
            new FailingVoltageProvider(),
            workload);

        await Assert.ThrowsAsync<SensorException>(
            () => engine.RunAsync("broken", CancellationToken.None));

        Assert.Equal(
            originalOffsets.OrderBy(pair => pair.Key),
            (await backend.GetOffsetsAsync(CancellationToken.None))
            .OrderBy(pair => pair.Key));
    }

    [Fact]
    public async Task ExhaustedCandidateWriteRetriesStillRestoreAllCores()
    {
        var topology = Topology(2);
        var inner = new MockCurveOptimizerBackend(topology);
        var originalOffsets = new Dictionary<int, int> { [0] = 10, [1] = -5 };
        await inner.SetOffsetsAsync(originalOffsets, CancellationToken.None);
        var backend = new FailFirstTwoWritesBackend(inner);
        var workload = new MockWorkloadController(topology);
        var engine = CreateFailureEngine(
            topology,
            backend,
            new FailingVoltageProvider(),
            workload);

        await Assert.ThrowsAsync<BackendException>(
            () => engine.RunAsync("broken", CancellationToken.None));

        Assert.Equal(
            originalOffsets.OrderBy(pair => pair.Key),
            (await inner.GetOffsetsAsync(CancellationToken.None))
            .OrderBy(pair => pair.Key));
        Assert.True(backend.WriteCount >= 3);
    }

    [Fact]
    public async Task FailedFmaxApplicationStillRestoresSavedFmaxAndCo()
    {
        var topology = Topology(2);
        var backend = new MockCurveOptimizerBackend(topology)
        {
            FailOnFmaxWriteNumber = 1,
        };
        var originalOffsets = new Dictionary<int, int> { [0] = 10, [1] = -5 };
        await backend.SetOffsetsAsync(originalOffsets, CancellationToken.None);
        var workload = new MockWorkloadController(topology);
        var engine = new AlignmentEngine(
            backend,
            new FailingVoltageProvider(),
            workload,
            new ManualCoreRankingProvider(topology, [0, 1]),
            new CpuInfo("AuthenticAMD", "Mock CPU", 2, 4, true),
            FailureAlgorithmSettings(),
            new SamplingSettings { TargetInterval = TimeSpan.FromMilliseconds(1) },
            backend,
            5250,
            (_, _) => Task.CompletedTask);

        await Assert.ThrowsAsync<BackendException>(
            () => engine.RunAsync("broken", CancellationToken.None));

        Assert.Equal(5225, await backend.GetFmaxAsync(CancellationToken.None));
        Assert.Equal(
            originalOffsets.OrderBy(pair => pair.Key),
            (await backend.GetOffsetsAsync(CancellationToken.None))
            .OrderBy(pair => pair.Key));
    }

    private static CoreTopology Topology(int cores) =>
        CoreTopology.Create(Enumerable.Range(0, cores).ToDictionary(
            id => id,
            id => (IEnumerable<int>)[id, id + cores]));

    private static AlignmentEngine CreateFailureEngine(
        CoreTopology topology,
        ICurveOptimizerBackend backend,
        IVoltageProvider voltage,
        IWorkloadController workload) =>
        new(
            backend,
            voltage,
            workload,
            new ManualCoreRankingProvider(topology, [0, 1]),
            new CpuInfo("AuthenticAMD", "Mock CPU", 2, 4, true),
            FailureAlgorithmSettings(),
            new SamplingSettings { TargetInterval = TimeSpan.FromMilliseconds(1) },
            settleOverride: (_, _) => Task.CompletedTask);

    private static AlgorithmSettings FailureAlgorithmSettings() => new()
    {
        MinimumOffset = -5,
        MinimumValidSamples = 2,
        SampleWindow = TimeSpan.FromMilliseconds(1),
        SettleTime = TimeSpan.Zero,
    };

    private static VoltageSensor[] Sensors() =>
    [
        new("+12v", "Nuvoton", "+12V", "Voltage", 11.976, "test")
        {
            HardwareId = "/lpc/0",
        },
        new("vcore", "Nuvoton", "Vcore", "Voltage", 1.212, "test")
        {
            HardwareId = "/lpc/0",
        },
        new("chipset", "Nuvoton", "Chipset", "Voltage", 0.402, "test")
        {
            HardwareId = "/lpc/0",
        },
    ];

    private static VoltageSample[] VoltageSamples(params double[] voltages) =>
        voltages.Select((voltage, index) => new VoltageSample(
            (index + 1) * 1_000_000L,
            DateTimeOffset.UnixEpoch.AddMilliseconds(index + 1),
            voltage,
            "sensor",
            "test")).ToArray();

    private static VoltageStatistics Statistics() =>
        new(2, 1.2, 1.2, 1.2, 1.2, 1.2, 0, 1, 1);

    private static CandidateMeasurement Measurement(
        int offset,
        double voltage,
        double reference,
        VoltageStatistics statistics) =>
        new(
            0,
            offset,
            voltage,
            reference,
            Math.Abs(voltage - reference),
            statistics,
            DateTimeOffset.UnixEpoch,
            []);

    private sealed class FailingVoltageProvider : IVoltageProvider
    {
        public Task InitializeAsync(CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<VoltageSensor>> EnumerateVoltageSensorsAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VoltageSensor>>([]);

        public Task SelectSensorAsync(
            string sensorId,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<VoltageSample> ReadVoltageAsync(CancellationToken cancellationToken) =>
            Task.FromException<VoltageSample>(
                new SensorException("Injected sensor failure."));

        public Task<long> PrepareMeasurementWindowAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult(0L);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FailFirstTwoWritesBackend(
        MockCurveOptimizerBackend inner) : ICurveOptimizerBackend
    {
        public int WriteCount { get; private set; }

        public Task<IReadOnlyDictionary<int, int>> GetOffsetsAsync(
            CancellationToken cancellationToken) =>
            inner.GetOffsetsAsync(cancellationToken);

        public Task SetOffsetsAsync(
            IReadOnlyDictionary<int, int> offsets,
            CancellationToken cancellationToken)
        {
            WriteCount++;
            return WriteCount <= 2
                ? Task.FromException(new BackendException("Injected write failure."))
                : inner.SetOffsetsAsync(offsets, cancellationToken);
        }

        public Task VerifyOffsetsAsync(
            IReadOnlyDictionary<int, int> expected,
            CancellationToken cancellationToken) =>
            inner.VerifyOffsetsAsync(expected, cancellationToken);

        public Task<CoreTopology> GetEnabledCoreMappingAsync(
            CancellationToken cancellationToken) =>
            inner.GetEnabledCoreMappingAsync(cancellationToken);
    }

    private sealed class ClampedFmaxBackend(
        MockCurveOptimizerBackend inner,
        int maximumFmaxMhz) : ICurveOptimizerBackend, IFrequencyLimitBackend
    {
        public Task<IReadOnlyDictionary<int, int>> GetOffsetsAsync(
            CancellationToken cancellationToken) =>
            inner.GetOffsetsAsync(cancellationToken);

        public Task SetOffsetsAsync(
            IReadOnlyDictionary<int, int> offsets,
            CancellationToken cancellationToken) =>
            inner.SetOffsetsAsync(offsets, cancellationToken);

        public Task VerifyOffsetsAsync(
            IReadOnlyDictionary<int, int> expected,
            CancellationToken cancellationToken) =>
            inner.VerifyOffsetsAsync(expected, cancellationToken);

        public Task<CoreTopology> GetEnabledCoreMappingAsync(
            CancellationToken cancellationToken) =>
            inner.GetEnabledCoreMappingAsync(cancellationToken);

        public Task<int> GetFmaxAsync(CancellationToken cancellationToken) =>
            inner.GetFmaxAsync(cancellationToken);

        public Task SetFmaxAsync(
            int megahertz,
            CancellationToken cancellationToken) =>
            inner.SetFmaxAsync(Math.Min(megahertz, maximumFmaxMhz), cancellationToken);
    }
}

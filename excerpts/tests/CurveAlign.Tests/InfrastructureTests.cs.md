# `tests/CurveAlign.Tests/InfrastructureTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void HardwareExecutionOnlySupportsWindowsClientX64(
        Architecture architecture,
        int majorVersion,
        bool isServer,
        bool expected)
    {
        Assert.Equal(
            expected,
            WindowsSystemProbe.IsSupportedWindows(
                true,
                architecture,
                new Version(majorVersion, 0),
                isServer));
    }

    public void ProcessorCoreRecordsAreCanonicalizedByLogicalProcessorOrder()
    {
        var laterCore = ProcessorCoreRecord(0b1100, 0);
        var earlierCore = ProcessorCoreRecord(0b0011, 0);
        var cores = WindowsSystemProbe.ParseProcessorCores(
            [.. laterCore, .. earlierCore],
            [4]);

        Assert.Equal([0, 1], cores.Select(core => core.PhysicalCoreId));
        Assert.Equal([0, 1], cores[0].LogicalProcessors.Select(item => item.GlobalId));
        Assert.Equal([2, 3], cores[1].LogicalProcessors.Select(item => item.GlobalId));
    }

    public void CoreTopologyRejectsGapsAndDuplicateLogicalProcessors()
    {
        Assert.Throws<ArgumentException>(() => CoreTopology.Create(
            new Dictionary<int, IEnumerable<int>>
            {
                [0] = [0, 1],
                [2] = [2, 3],
            }));
        Assert.Throws<ArgumentException>(() => CoreTopology.Create(
            new Dictionary<int, IEnumerable<int>>
            {
                [0] = [0, 1],
                [1] = [1, 2],
            }));
    }

    public void ParsesArcaOffsetCsv()
    {
        Assert.Equal(
            [10, 0, -30, -50],
            SmuOutputParser.ParseOffsets("10,0,-30,-50\r\n"));
    }

    public void ParsesCanonicalFmax()
    {
        Assert.Equal(5250, SmuOutputParser.ParseFmax("Current FMax: 5250 MHz.\r\n"));
    }

    public void ParsesExactCombinedHardwareStateContracts()
    {
        var read = SmuOutputParser.ParseHardwareState(
            "0,-8\r\nCurrent FMax: 5225 MHz.\r\n",
            expectedOffsetCount: 2);
        Assert.Equal(new Dictionary<int, int> { [0] = 0, [1] = -8 }, read.Offsets);
        Assert.Equal(5225, read.FmaxMhz);

        var appliedOffsets = new Dictionary<int, int> { [0] = -5, [1] = -8 };
        var applied = SmuOutputParser.ParseHardwareState(
            """
            Set enabled core 0, physical core 0 offset to -5 (verified).
            Set enabled core 1, physical core 2 offset to -8 (verified).
            -5,-8
            Set FMax to 5250 MHz.
            Current FMax: 5250 MHz.
            """,
            expectedOffsetCount: 2,
            appliedOffsets,
            appliedFmaxMhz: 5250);
        Assert.Equal(appliedOffsets, applied.Offsets);
        Assert.Equal(5250, applied.FmaxMhz);
    }

    public void CombinedHardwareStateParserRejectsWrongWriteAcknowledgement()
    {
        var expected = new Dictionary<int, int> { [0] = -5, [1] = -8 };
        Assert.Throws<BackendException>(() =>
            SmuOutputParser.ParseHardwareState(
                """
                Set enabled core 0, physical core 0 offset to -5 (verified).
                Set enabled core 1, physical core 2 offset to -7 (verified).
                -5,-8
                Set FMax to 5250 MHz.
                Current FMax: 5250 MHz.
                """,
                expectedOffsetCount: 2,
                expected,
                appliedFmaxMhz: 5250));
    }

    public async Task ArcaDirectWriteRejectsPartialCompactLayout()
    {
        var backend = await CreateThreeCoreWriteBackendAsync();

        var exception = await Assert.ThrowsAsync<BackendException>(() =>
            backend.SetOffsetsAsync(
                new Dictionary<int, int> { [0] = -5, [1] = -8 },
                CancellationToken.None));

        Assert.Contains("every compact operational CO index", exception.Message);
    }

    public async Task ArcaCombinedWriteRejectsPartialCompactLayout()
    {
        var backend = await CreateThreeCoreWriteBackendAsync();

        var exception = await Assert.ThrowsAsync<BackendException>(() =>
            backend.ApplyAndReadHardwareStateAsync(
                new Dictionary<int, int> { [0] = -5, [1] = -8 },
                fmaxMhz: null,
                CancellationToken.None));

        Assert.Contains("every compact operational CO index", exception.Message);
    }

    public async Task ArcaReadBackRejectsPartialExpectedCompactLayout()
    {
        var backend = await CreateThreeCoreWriteBackendAsync();

        var partial = await Assert.ThrowsAsync<BackendException>(() =>
            backend.VerifyOffsetsAsync(
                new Dictionary<int, int> { [0] = -5, [1] = -8 },
                CancellationToken.None));
        var wrongKeys = await Assert.ThrowsAsync<BackendException>(() =>
            backend.VerifyOffsetsAsync(
                new Dictionary<int, int> { [0] = -5, [1] = -8, [3] = -9 },
                CancellationToken.None));

        Assert.Contains("every compact operational CO index", partial.Message);
        Assert.Contains("every compact operational CO index", wrongKeys.Message);
    }

    public void ParsesArcaHardwareInformationContract()
    {
        var parsed = ArcaHardwareInfoParser.Parse("""
            CPU        AMD Ryzen 7 9800X3D 8-Core Processor
            CPUID      B40F40 (GraniteRidge)
            Model      44
            Package    FPX
            Config     1 CCD / 1 CCX / 8 physical cores
            Logical    16 logical processors
            SMT        Enabled (2 threads per core)
            MB Vendor  Micro-Star International Co., Ltd.
            MB Model   MPG X870I EDGE TI EVO WIFI (MS-7E50)
            BIOS       1.A32
            Firmware   0B404035
            SMU        98.83.0
            PM Version 0x00620105
            PM Size    0x00000724 bytes
            Vcore Map  Vcore Peak (entry 49, verified)
            """);

        Assert.Equal("AMD Ryzen 7 9800X3D 8-Core Processor", parsed.Hardware.Cpu);
        Assert.Equal("B40F40 (GraniteRidge)", parsed.Hardware.Cpuid);
        Assert.Equal("44", parsed.Hardware.Model);
        Assert.Equal("FPX", parsed.Hardware.Package);
        Assert.Equal("1 CCD / 1 CCX / 8 physical cores", parsed.Hardware.Configuration);
        Assert.Equal("Micro-Star International Co., Ltd.", parsed.Hardware.MotherboardVendor);
        Assert.Equal("MPG X870I EDGE TI EVO WIFI (MS-7E50)", parsed.Hardware.MotherboardModel);
        Assert.Equal("1.A32", parsed.Hardware.Bios);
        Assert.Equal("0B404035", parsed.Hardware.Firmware);
        Assert.Equal("98.83.0", parsed.Hardware.Smu);
        Assert.Equal(
            "0x00620105",
            parsed.Hardware.PowerManagementVersion);
        Assert.Equal(
            "0x00000724 bytes",
            parsed.Hardware.PowerManagementSize);
        Assert.Equal(
            "Vcore Peak (entry 49, verified)",
            parsed.Hardware.VcoreMap);
        Assert.Equal(1, parsed.Topology.CcdCount);
        Assert.Equal(1, parsed.Topology.CcxCount);
        Assert.Equal(8, parsed.Topology.PhysicalCoreCount);
        Assert.Equal(16, parsed.Topology.LogicalProcessorCount);
        Assert.Equal(2, parsed.Topology.ThreadsPerCore);
        Assert.True(parsed.Topology.SmtEnabled);
    }

    public void ArcaHardwareInformationAcceptsExplicitUnavailableValues()
    {
        var parsed = ArcaHardwareInfoParser.Parse("""
            CPU AMD Ryzen
            CPUID N/A
            Model N/A
            Package N/A
            Config N/A
            Logical 0 logical processors
            SMT Disabled (1 thread per core)
            MB Vendor N/A
            MB Model N/A
            BIOS N/A
            Firmware N/A
            SMU N/A
            PM Version 0x00620205
            PM Size 0x00000724 bytes
            Vcore Map Unmapped
            """);

        Assert.Equal("N/A", parsed.Hardware.Bios);
        Assert.Equal("N/A", parsed.Hardware.Firmware);
        Assert.Equal("N/A", parsed.Hardware.MotherboardModel);
        Assert.Equal(0, parsed.Topology.CcdCount);
    }

    public void ParsesDualCcdHardwareTopologyWithoutInferringFromCoreCount()
    {
        var parsed = ArcaHardwareInfoParser.Parse("""
            CPU AMD Ryzen 9 9950X 16-Core Processor
            CPUID B40F40 (GraniteRidge)
            Model 44
            Package FPX
            Config 2 CCD / 2 CCX / 16 physical cores
            Logical 32 logical processors
            SMT Enabled (2 threads per core)
            MB Vendor N/A
            MB Model N/A
            BIOS N/A
            Firmware N/A
            SMU N/A
            PM Version 0x00620205
            PM Size 0x00000724 bytes
            Vcore Map Vcore Peak (entry 49, verified)
            """);

        Assert.Equal(2, parsed.Topology.CcdCount);
        Assert.Equal(2, parsed.Topology.CcxCount);
        Assert.Equal(16, parsed.Topology.PhysicalCoreCount);
        Assert.Equal(32, parsed.Topology.LogicalProcessorCount);
    }

    public void InformationalHardwareTopologyDoesNotGateCompactCoAccess()
    {
        var snapshot = SampleHardwareInfo() with
        {
            Topology = new HardwareTopologyDetails
            {
                CcdCount = 2,
                CcxCount = 1,
                PhysicalCoreCount = 3,
                LogicalProcessorCount = 1,
                ThreadsPerCore = 2,
                SmtEnabled = false,
            },
        };

        snapshot.Validate();
    }

    public void BuildsDualCcdMapFromSignedProfileAndCompactOffsets()
    {
        var topology = CoreTopology.Create(
            Enumerable.Range(0, 12).ToDictionary(
                core => core,
                core => (IEnumerable<int>)[core, core + 12]));
        var ccdTopology = HardwareCcdTopologyBuilder.Create(
            topology,
            nominalCcdCount: 2,
            nominalCoreCount: 12);

        Assert.Equal([0, 1, 2, 3, 4, 5], ccdTopology.CoreIdsFor(0));
        Assert.Equal([6, 7, 8, 9, 10, 11], ccdTopology.CoreIdsFor(1));
    }

    public void SchedulerTopologyUsesSmuCoreIdsAndWindowsAffinities()
    {
        var windows = new WindowsTopologySnapshot(
            [4],
            [
                new PhysicalCoreInfo(
                    20,
                    [
                        new LogicalProcessorLocation(2, 0, 2),
                        new LogicalProcessorLocation(3, 0, 3),
                    ],
                    0,
                    true),
                new PhysicalCoreInfo(
                    10,
                    [
                        new LogicalProcessorLocation(0, 0, 0),
                        new LogicalProcessorLocation(1, 0, 1),
                    ],
                    0,
                    true),
            ]);

        var topology = SmuSchedulerTopologyBuilder.Create(
            operationalCoreCount: 2,
            windows);

        Assert.Equal([0, 1], topology.PhysicalCoreIds);
        Assert.Equal([0, 1], topology.LogicalIdsFor(0));
        Assert.Equal([2, 3], topology.LogicalIdsFor(1));
    }

    public void SchedulerPhysicalCoreMismatchBlocksAutomaticWorkloadMapping()
    {
        var windows = new WindowsTopologySnapshot(
            [2],
            [
                new PhysicalCoreInfo(
                    0,
                    [
                        new LogicalProcessorLocation(0, 0, 0),
                        new LogicalProcessorLocation(1, 0, 1),
                    ],
                    0,
                    true),
            ]);

        var exception = Assert.Throws<BackendException>(() =>
            SmuSchedulerTopologyBuilder.Create(
                operationalCoreCount: 2,
                windows));

        Assert.Contains("cannot safely infer SMT", exception.Message);
    }

    public void SchedulerTopologyRejectsInconsistentLogicalAffinityTotals()
    {
        var windows = new WindowsTopologySnapshot(
            [3],
            [
                new PhysicalCoreInfo(
                    0,
                    [
                        new LogicalProcessorLocation(0, 0, 0),
                        new LogicalProcessorLocation(1, 0, 1),
                    ],
                    0,
                    true),
                new PhysicalCoreInfo(
                    1,
                    [
                        new LogicalProcessorLocation(2, 0, 2),
                        new LogicalProcessorLocation(3, 0, 3),
                    ],
                    0,
                    true),
            ]);

        var exception = Assert.Throws<BackendException>(() =>
            SmuSchedulerTopologyBuilder.Create(
                operationalCoreCount: 2,
                windows));

        Assert.Contains("reports 3 active logical processors", exception.Message);
    }

    public void ReportedSingleCcdRemainsAuthoritativeForSixteenCores()
    {
        var topology = CoreTopology.Create(
            Enumerable.Range(0, 16).ToDictionary(
                core => core,
                core => (IEnumerable<int>)[core, core + 16]));

        var ccdTopology = HardwareCcdTopologyBuilder.Create(
            topology,
            nominalCcdCount: 1,
            nominalCoreCount: 16);

        Assert.Equal(1, ccdTopology.CcdCount);
        Assert.Equal(16, ccdTopology.CoreIdsFor(0).Count);
    }

    public void SingleCcdProfileAllowsDisabledCoresButRejectsExtraOffsets()
    {
        var sixOperational = CoreTopology.Create(
            Enumerable.Range(0, 6).ToDictionary(
                core => core,
                core => (IEnumerable<int>)[core]));
        var tenOperational = CoreTopology.Create(
            Enumerable.Range(0, 10).ToDictionary(
                core => core,
                core => (IEnumerable<int>)[core]));

        var reduced = HardwareCcdTopologyBuilder.Create(
            sixOperational,
            nominalCcdCount: 1,
            nominalCoreCount: 8);

        Assert.Equal(1, reduced.CcdCount);
        Assert.Equal(6, reduced.CoreIdsFor(0).Count);
        Assert.Throws<BackendException>(() => HardwareCcdTopologyBuilder.Create(
            tenOperational,
            nominalCcdCount: 1,
            nominalCoreCount: 8));
    }

    public void DisabledCompleteCcdIsRenumberedAsOperationalCcdZero()
    {
        var topology = CoreTopology.Create(
            Enumerable.Range(0, 8).ToDictionary(
                core => core,
                core => (IEnumerable<int>)[core]));

        var ccdTopology = HardwareCcdTopologyBuilder.Create(
            topology,
            nominalCcdCount: 2,
            nominalCoreCount: 16);

        Assert.Equal(1, ccdTopology.CcdCount);
        Assert.Equal(Enumerable.Range(0, 8), ccdTopology.CoreIdsFor(0));
    }

    public void DualCcdProfileRejectsAsymmetricOperationalLayout()
    {
        var topology = CoreTopology.Create(
            Enumerable.Range(0, 10).ToDictionary(
                core => core,
                core => (IEnumerable<int>)[core]));

        Assert.Throws<BackendException>(() => HardwareCcdTopologyBuilder.Create(
            topology,
            nominalCcdCount: 2,
            nominalCoreCount: 16));
    }

    public async Task HardwareInformationRefreshesWhenThePinnedSourceVersionChanges()
    {
        Directory.CreateDirectory(_temporaryDirectory);
        var path = Path.Combine(_temporaryDirectory, "hardware-info.json");
        var store = new HardwareInfoStore(path);
        var stale = SampleHardwareInfo() with
        {
            Source = new HardwareInfoSource
            {
                Backend = HardwareInfoSnapshot.CurrentBackend,
                Version = "0.3.0",
                Command = HardwareInfoSnapshot.CurrentCommand,
            },
        };
        await store.SaveAsync(stale, CancellationToken.None);
        var provider = new CountingHardwareInfoProvider(SampleHardwareInfo());
        var cache = new HardwareInfoCache(store, provider);

        var current = await cache.EnsureCurrentAsync(true, CancellationToken.None);

        Assert.NotNull(current);
        Assert.True(current.IsCurrent);
        Assert.Equal(1, provider.CaptureCount);
    }

    public void ParsesMappedPhysicalCoreStatuses()
    {
        const string output = """
            Physical core 0: Enabled (enabled core 0)
            Physical core 1: Disabled
            Physical core 2: Enabled (enabled core 1)
            """;
        var statuses = ParseArcaCoreStatuses(output);
        Assert.True(statuses[0]);
        Assert.False(statuses[1]);
        Assert.True(statuses[2]);
    }

    public void ParsesLegacyCoreStatuses()
    {
        var statuses = SmuOutputParser.ParseCoreStatuses(
            "Core 0: Enabled\nCore 1: Disabled\n",
            legacy: true);
        Assert.True(statuses[0]);
        Assert.False(statuses[1]);
    }

    public void SensorProtocolParsesDescriptionAndVoltage()
    {
        var sensor = SensorProtocol.ParseSensor(
            """{"kind":"sensor","hardware_id":"/cpu","sensor_id":"/cpu/0","hardware_name":"CPU","hardware_type":"Cpu","sensor_name":"Vcore","sensor_type":"Voltage","value":1.2,"update_sequence":1,"voltage_candidate":true}""");
        var sample = SensorProtocol.ParseVoltage(
            """{"kind":"voltage","timestamp_ns":123,"wall_time_utc":"2026-01-01T00:00:00Z","sensor_id":"/cpu/0","sequence":1,"update_sequence":1,"voltage_v":1.225,"value_changed":true}""",
            sensor.SensorId);
        Assert.Equal("/cpu/0", sensor.SensorId);
        Assert.Equal("/cpu", sensor.HardwareId);
        Assert.True(sensor.VoltageCandidate);
        Assert.Equal(1.225, sample.VoltageV, 6);
        Assert.Equal(1, sample.Sequence);
        Assert.Equal(TimeSpan.Zero, sample.WallTimeUtc.Offset);
    }

    public void SensorProtocolRejectsWrongSensorAndIncompleteSequenceMetadata()
    {
        const string wrongSensor =
            """{"kind":"voltage","timestamp_ns":123,"wall_time_utc":"2026-01-01T00:00:00Z","sensor_id":"/cpu/1","sequence":1,"update_sequence":1,"voltage_v":1.225,"value_changed":true}""";
        const string missingSequence =
            """{"kind":"voltage","timestamp_ns":123,"wall_time_utc":"2026-01-01T00:00:00Z","sensor_id":"/cpu/0","update_sequence":1,"voltage_v":1.225,"value_changed":true}""";

        Assert.Throws<SensorException>(() => SensorProtocol.ParseVoltage(wrongSensor, "/cpu/0"));
        Assert.Throws<SensorException>(() => SensorProtocol.ParseVoltage(missingSequence, "/cpu/0"));
    }

    public void SensorProtocolRequiresExplicitWallClockTimezone()
    {
        const string line =
            """{"kind":"voltage","timestamp_ns":123,"wall_time_utc":"2026-01-01T00:00:00","sensor_id":"/cpu/0","sequence":1,"update_sequence":1,"voltage_v":1.225,"value_changed":true}""";

        Assert.Throws<SensorException>(() => SensorProtocol.ParseVoltage(line, "/cpu/0"));
    }

    public void SmuVcoreProtocolParsesCanonicalProbeAndStream()
    {
        var voltage = SmuVcoreProtocol.ParseCurrentVoltage(
            "Current Vcore: 1.225000 V.\r\n");
        var reading = SmuVcoreProtocol.ParseStreamReading(
            "VCORE\t7\t1050\t2026-07-31T08:00:00.1234567+00:00\t1.218750");

        Assert.Equal(1.225, voltage, 6);
        Assert.Equal(7, reading.Sequence);
        Assert.Equal(1050, reading.ElapsedMilliseconds);
        Assert.Equal(1.21875, reading.VoltageV, 6);
        Assert.Equal(TimeSpan.Zero, reading.WallTimeUtc.Offset);
    }

    public void SmuVcoreStreamTrackerRejectsSequenceJump()
    {
        var tracker = new SmuVcoreStreamTracker(3);
        Assert.True(tracker.TryAdvance(SmuVcoreReading(0, 100)));

        var exception = Assert.Throws<SensorException>(
            () => tracker.TryAdvance(SmuVcoreReading(2, 200)));

        Assert.Contains("sequence jumped", exception.Message, StringComparison.Ordinal);
    }

    public void SmuVcoreStreamTrackerRejectsTimestampThatMovesBackwards()
    {
        var tracker = new SmuVcoreStreamTracker(3);
        Assert.True(tracker.TryAdvance(SmuVcoreReading(0, 100)));

        var exception = Assert.Throws<SensorException>(
            () => tracker.TryAdvance(SmuVcoreReading(1, 99)));

        Assert.Contains("went backwards", exception.Message, StringComparison.Ordinal);
    }

    public void SmuVcoreStreamTrackerRejectsLongTermTimestampStall()
    {
        var tracker = new SmuVcoreStreamTracker(3);
        Assert.True(tracker.TryAdvance(SmuVcoreReading(0, 100)));
        Assert.False(tracker.TryAdvance(SmuVcoreReading(1, 100)));
        Assert.False(tracker.TryAdvance(SmuVcoreReading(2, 100)));

        var exception = Assert.Throws<SensorException>(
            () => tracker.TryAdvance(SmuVcoreReading(3, 100)));

        Assert.Contains(
            "did not advance for 3 consecutive samples",
            exception.Message,
            StringComparison.Ordinal);
    }

    public void SensorDiagnosticsSeparatePollingFromValueRefresh()
    {
        var samples = Enumerable.Range(1, 8)
            .Select(index => new VoltageSample(
                index * 150_000_000L,
                DateTimeOffset.UnixEpoch.AddMilliseconds(index * 150),
                1.2 + index % 2 * 0.001,
                "/cpu/0",
                "sensor_helper")
            {
                Sequence = index,
                UpdateSequence = index,
                ValueChanged = true,
            })
            .ToArray();

        var summary = SensorDiagnostics.Analyze(samples, 150);

        Assert.Equal(DiagnosticStatus.Pass, summary.PollingStatus);
        Assert.Equal(DiagnosticStatus.Pass, summary.RefreshStatus);
        Assert.Equal(0, summary.LostSequenceCount);
        Assert.Equal(7, summary.ValueChangeCount);
    }

    public void SensorDiagnosticsRejectSequenceLoss()
    {
        var samples = new[]
        {
            DiagnosticSample(1, 150, 1.2),
            DiagnosticSample(3, 300, 1.201),
        };

        var summary = SensorDiagnostics.Analyze(samples, 150);

        Assert.Equal(DiagnosticStatus.Fail, summary.PollingStatus);
        Assert.Equal(1, summary.LostSequenceCount);
    }

    public void UnifiedDiagnosticConclusionRequiresEveryCriticalPass()
    {
        var checks = new Dictionary<string, DiagnosticStatus>
        {
            ["system"] = DiagnosticStatus.Pass,
            ["sensor"] = DiagnosticStatus.Unverified,
        };

        Assert.Equal(
            DiagnosticStatus.Unverified,
            DiagnosticReporting.Conclusion(checks, ["system", "sensor"]));
        checks["sensor"] = DiagnosticStatus.Pass;
        Assert.Equal(
            DiagnosticStatus.Pass,
            DiagnosticReporting.Conclusion(checks, ["system", "sensor"]));
        checks["sensor"] = DiagnosticStatus.Fail;
        Assert.Equal(
            DiagnosticStatus.Fail,
            DiagnosticReporting.Conclusion(checks, ["system", "sensor"]));
    }

    public async Task ReportWriterKeepsSchemaVersionTwoAndSnakeCaseContract()
    {
        Directory.CreateDirectory(_temporaryDirectory);
        var session = SampleSession();
        var paths = await ReportWriter.WriteBundleAsync(
            session,
            _temporaryDirectory,
            new Dictionary<string, object?> { ["minimum_offset"] = -30 },
            CancellationToken.None);

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(paths.Json));
        var root = document.RootElement;
        Assert.Equal(2, root.GetProperty("schema_version").GetInt32());
        Assert.Equal("0.7.3", root.GetProperty("application").GetProperty("version").GetString());
        Assert.Equal(1, root.GetProperty("cpu").GetProperty("ccd_count").GetInt32());
        Assert.Single(root.GetProperty("session").GetProperty("ccd_rankings").EnumerateArray());
        Assert.Single(root.GetProperty("ccd_references").EnumerateArray());
        var baseline = Assert.Single(
            root.GetProperty("zero_offset_baselines").EnumerateArray());
        Assert.Equal(0, baseline.GetProperty("ccd_id").GetInt32());
        var baselineSamples = baseline
            .GetProperty("measurement")
            .GetProperty("samples")
            .EnumerateArray()
            .ToArray();
        Assert.Equal(2, baselineSamples.Length);
        Assert.Equal(7, baselineSamples[0].GetProperty("sequence").GetInt64());
        Assert.Equal(11, baselineSamples[0].GetProperty("update_sequence").GetInt64());
        Assert.True(baselineSamples[0].GetProperty("value_changed").GetBoolean());
        Assert.Single(root.GetProperty("aligned_starting_profiles").EnumerateArray());
        Assert.False(
            root.GetProperty("session").GetProperty("restored_all_cores_to_zero").GetBoolean());
        Assert.True(
            root.GetProperty("session")
                .GetProperty("restored_original_hardware_state")
                .GetBoolean());
        Assert.Equal(
            10,
            root.GetProperty("session")
                .GetProperty("initial_co_offsets")
                .GetProperty("0")
                .GetInt32());
        Assert.Equal(
            10,
            root.GetProperty("session")
                .GetProperty("restored_co_offsets")
                .GetProperty("0")
                .GetInt32());
        Assert.True(File.Exists(paths.ResultsCsv));
        Assert.True(File.Exists(paths.CandidatesCsv));
        Assert.True(File.Exists(paths.SamplesCsv));
        Assert.True(File.Exists(paths.VoltageProfilesCsv));
        Assert.StartsWith(
            "ccd_id,physical_core_id,logical_cpu_ids,",
            await File.ReadAllTextAsync(paths.ResultsCsv),
            StringComparison.Ordinal);
        Assert.StartsWith(
            "ccd_id,core_id,rank,candidate_offset,",
            await File.ReadAllTextAsync(paths.SamplesCsv),
            StringComparison.Ordinal);
        Assert.StartsWith(
            "ccd_id,target_voltage_v,is_default_profile,completed_at,",
            await File.ReadAllTextAsync(paths.VoltageProfilesCsv),
            StringComparison.Ordinal);
    }

    public async Task RecoveryRetriesOneWriteFailure()
    {
        var topology = CoreTopology.Create(new Dictionary<int, IEnumerable<int>>
        {
            [0] = [0, 2],
            [1] = [1, 3],
        });
        var backend = new MockCurveOptimizerBackend(topology)
        {
            FailOnWriteNumber = 1,
        };
        var result = await HardwareRecovery.RestoreAllCoresToZeroAsync(backend);
        Assert.True(result.Success);
        Assert.Equal(2, result.Attempts);
    }

    public async Task RecoveryReportsPersistentWriteFailure()
    {
        var backend = new AlwaysFailBackend();
        var result = await HardwareRecovery.RestoreAllCoresToZeroAsync(backend);
        Assert.False(result.Success);
        Assert.Equal(2, result.Attempts);
    }

    public void WindowsMachineDpapiProtectsConfigurationCacheBytes()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var plaintext = Encoding.UTF8.GetBytes(
            "server-signed active configuration test payload");
        var protector = new WindowsDpapiMachineDataProtector();
        var lastAppliedProtector = new WindowsDpapiMachineDataProtector(
            "CurveAlign/local-last-applied-configuration-cache/v1"u8);

        var ciphertext = protector.Protect(plaintext);
        var roundTrip = protector.Unprotect(ciphertext);

        Assert.NotEqual(plaintext, ciphertext);
        Assert.Equal(plaintext, roundTrip);
        Assert.Throws<CryptographicException>(() =>
            lastAppliedProtector.Unprotect(ciphertext));
        ciphertext[^1] ^= 0x40;
        Assert.Throws<CryptographicException>(() =>
            protector.Unprotect(ciphertext));
    }

    public async Task FailedFmaxWriteRollsBackTheCompletePreviousConfiguration()
    {
        var backend = new TransactionalHardwareBackend
        {
            FailNextFmaxWrite = true,
        };

        var exception = await Assert.ThrowsAsync<HardwareConfigurationApplyException>(
            () => HardwareConfigurationApplier.ApplyAsync(
                backend,
                new Dictionary<int, int> { [0] = -10, [1] = -14 },
                backend,
                5250,
                CancellationToken.None));

        Assert.True(exception.RollbackSucceeded);
        Assert.Equal(new Dictionary<int, int> { [0] = 10, [1] = -2 }, backend.Offsets);
        Assert.Equal(5200, backend.FmaxMhz);
    }

    public async Task ApplicationTargetStillRejectsPositiveCoBeforeWritingHardware()
    {
        var backend = new TransactionalHardwareBackend();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            HardwareConfigurationApplier.ApplyAsync(
                backend,
                new Dictionary<int, int> { [0] = 1, [1] = 0 },
                null,
                null,
                CancellationToken.None));

        Assert.Equal(
            new Dictionary<int, int> { [0] = 10, [1] = -2 },
            backend.Offsets);
    }

    public async Task FmaxRollbackStillRunsWhenOffsetRollbackFails()
    {
        var backend = new TransactionalHardwareBackend
        {
            FailNextFmaxWrite = true,
            FailOffsetWriteNumber = 2,
        };

        var exception = await Assert.ThrowsAsync<HardwareConfigurationApplyException>(
            () => HardwareConfigurationApplier.ApplyAsync(
                backend,
                new Dictionary<int, int> { [0] = -10, [1] = -14 },
                backend,
                5250,
                CancellationToken.None));

        Assert.False(exception.RollbackSucceeded);
        Assert.Equal(5200, backend.FmaxMhz);
    }

    private static byte[] ProcessorCoreRecord(ulong mask, ushort group)
    {
        var affinitySize = IntPtr.Size + 8;
        var bytes = new byte[32 + affinitySize];
        BitConverter.GetBytes(0u).CopyTo(bytes, 0);
        BitConverter.GetBytes((uint)bytes.Length).CopyTo(bytes, 4);
        bytes[8] = 1;
        BitConverter.GetBytes((ushort)1).CopyTo(bytes, 30);
        if (IntPtr.Size == 8)
            BitConverter.GetBytes(mask).CopyTo(bytes, 32);
        else
            BitConverter.GetBytes(checked((uint)mask)).CopyTo(bytes, 32);
        BitConverter.GetBytes(group).CopyTo(bytes, 32 + IntPtr.Size);
        return bytes;
    }
```

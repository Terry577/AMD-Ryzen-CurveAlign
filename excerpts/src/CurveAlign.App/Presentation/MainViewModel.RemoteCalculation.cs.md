# `src/CurveAlign.App/Presentation/MainViewModel.RemoteCalculation.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    internal static void ValidateRemoteResultCode(
        string? resultCode,
        UiLanguage language)
    {
        if (string.IsNullOrEmpty(resultCode))
            return;
        if (string.Equals(
                resultCode,
                "fmax_unreachable_all_zero",
                StringComparison.Ordinal))
        {
            throw new InvalidCalculationResultException(
                resultCode,
                language == UiLanguage.ZhCn
                    ? "该数据无效，CPU体质无法达到该频率，请调低Fmax后重试"
                    : "This data is invalid because the CPU cannot reach the target frequency. Lower FMax and try again.");
        }

        throw new InvalidDataException(
            $"The signed calculation result used an unsupported result code: {resultCode}.");
    }

    private static RemoteCalculationCpu CreateRemoteCpu(
        CpuInfo cpu,
        TelemetryHardwareSnapshot hardware,
        CoreTopology topology,
        CoreCcdTopology ccdTopology,
        IReadOnlyList<int> ranking)
    {
        var cores = new List<RemoteCalculationCore>(cpu.PhysicalCoreCount);
        foreach (var ccdId in Enumerable.Range(0, ccdTopology.CcdCount))
        {
            var ccdRanking = ranking
                .Where(core => ccdTopology.CcdFor(core) == ccdId)
                .ToArray();
            if (!ccdRanking.Order().SequenceEqual(
                    ccdTopology.CoreIdsFor(ccdId)))
            {
                throw new InvalidOperationException(
                    "The per-CCD ranking is incomplete.");
            }
            cores.AddRange(ccdRanking.Select((core, index) =>
                new RemoteCalculationCore(
                    core,
                    ccdId,
                    topology.LogicalIdsFor(core),
                    index + 1,
                    ccdId == 0 && index == 0,
                    ccdId == 0 && index == 1,
                    "client_hardware")));
        }
        return new RemoteCalculationCpu(
            cpu.Model,
            hardware.CpuArchitecture,
            hardware.Cpuid ?? throw new InvalidOperationException(
                "The verified CPUID is unavailable."),
            ccdTopology.CcdCount,
            cpu.PhysicalCoreCount,
            cpu.LogicalProcessorCount,
            cores);
    }

    private void ApplyRemoteCalculationProgress(RemoteDecisionProgress update)
    {
        Progress = checked((int)Math.Round(
            Math.Clamp(update.ProgressPercent, 0, 100),
            MidpointRounding.AwayFromZero));
        SampleProgressText = $"{Progress}%";
        PhaseText = update.StageCode switch
        {
            "zero_offset_baseline" => L["zero_offset_baseline"],
            "ranking_baseline" => L.Language == UiLanguage.ZhCn
                ? "测量核心体质"
                : "Measuring core quality",
            "alignment" => L.Language == UiLanguage.ZhCn
                ? "云端电压对齐"
                : "Cloud voltage alignment",
            "voltage_limit_aligned_start" => L.Language == UiLanguage.ZhCn
                ? "记录对齐档"
                : "Recording aligned profile",
            "voltage_limit" => L.Language == UiLanguage.ZhCn
                ? "负压极限测试"
                : "Voltage-limit test",
            "voltage_limit_decision" => L["profile_confirm_title"],
            "complete" => L["completed"],
            "abort" => L["failed"],
            _ => update.StageCode.Replace('_', ' '),
        };
        if (update.CcdIndex is int ccd &&
            ccd >= 0 && ccd < (_ccdTopology?.CcdCount ?? 1))
        {
            SelectCcdCore(ccd);
        }
        if (update.PhysicalCoreId is int core)
        {
            CurrentCoreText = L.Language == UiLanguage.ZhCn
                ? $"核心 {core}"
                : $"Core {core}";
            var row = CoreRows.FirstOrDefault(item => item.CoreId == core);
            if (row is not null)
            {
                row.TestCo = update.CurrentOffset;
                row.Status = update.ResultStatus is null
                    ? L["testing"]
                    : TranslateStatus(update.ResultStatus);
            }
        }
        if (update.CurrentOffset is int offset)
            CurrentCoText = offset.ToString(CultureInfo.InvariantCulture);
        if (update.ReferenceMicrovolts is long reference && reference > 0)
            ReferenceVoltageText = $"{reference / 1_000_000d:F4} V";
        LightLoadText = update.StageCode is "complete" or "abort" or
            "voltage_limit_decision"
            ? L["stopped"]
            : L["running"];
    }

    private static CandidateMeasurement ConvertMeasurement(
        RemoteMeasurementResult measurement,
        RemoteSampleResolver samples)
    {
        var captured = samples.Take(
            measurement.PhysicalCoreId,
            measurement.Offset,
            measurement.Statistics.SampleCount);
        return new CandidateMeasurement(
            measurement.PhysicalCoreId,
            measurement.Offset,
            measurement.RepresentativeMicrovolts / 1_000_000d,
            measurement.ReferenceMicrovolts / 1_000_000d,
            measurement.AbsoluteErrorMicrovolts / 1_000_000d,
            new VoltageStatistics(
                measurement.Statistics.SampleCount,
                measurement.Statistics.MinimumMicrovolts / 1_000_000d,
                measurement.Statistics.MaximumMicrovolts / 1_000_000d,
                measurement.Statistics.MeanMicrovolts / 1_000_000d,
                measurement.Statistics.MedianMicrovolts / 1_000_000d,
                measurement.Statistics.TrimmedMeanMicrovolts / 1_000_000d,
                measurement.Statistics.StandardDeviationMicrovolts / 1_000_000d,
                measurement.Statistics.AverageIntervalMilliseconds,
                measurement.Statistics.MaximumIntervalMilliseconds),
            captured.CapturedAtUtc,
            captured.Samples);
    }

    private static MatchStatus ParseMatchStatus(string value) => value switch
    {
        "matched" => MatchStatus.Matched,
        "nearest_match" => MatchStatus.NearestMatch,
        "limit_reached" => MatchStatus.LimitReached,
        "measurement_unstable" => MatchStatus.MeasurementUnstable,
        "sensor_failure" => MatchStatus.SensorFailure,
        "cancelled" => MatchStatus.Cancelled,
        _ => MatchStatus.Failed,
    };

    private void LogRemoteSmuCommand(
        CurveAlign.Infrastructure.Processes.CommandResult result)
    {
        if (_logger is null)
            return;
        _ = _logger.WriteAsync("info", "smu_command", new Dictionary<string, object?>
        {
            ["arguments"] = result.Arguments.Skip(1).ToArray(),
            ["stdout"] = result.StandardOutput,
            ["stderr"] = result.StandardError,
        });
    }

    private sealed class RemoteSampleResolver(
        IReadOnlyList<RemoteCapturedMeasurementWindow> windows,
        SensorOption sensor)
    {
        private readonly List<(RemoteCapturedMeasurementWindow Window, bool Used)>
            _windows = windows.Select(window => (window, false)).ToList();

        public DateTimeOffset LastCaptureTimeUtc { get; private set; } =
            DateTimeOffset.UtcNow;

        public (DateTimeOffset CapturedAtUtc, IReadOnlyList<VoltageSample> Samples)
            Take(int physicalCoreId, int offset, int expectedSampleCount)
        {
            var selected = new List<RemoteCapturedMeasurementWindow>();
            var collected = 0;
            for (var index = 0;
                 index < _windows.Count && collected < expectedSampleCount;
                 index++)
            {
                var entry = _windows[index];
                if (entry.Used ||
                    entry.Window.Action.PhysicalCoreId != physicalCoreId ||
                    !entry.Window.Action.Offsets.TryGetValue(
                        physicalCoreId,
                        out var candidateOffset) ||
                    candidateOffset != offset)
                {
                    continue;
                }
                _windows[index] = (entry.Window, true);
                selected.Add(entry.Window);
                collected += entry.Window.Evidence.Samples.Count;
            }
            if (collected != expectedSampleCount)
            {
                return (LastCaptureTimeUtc, []);
            }
            LastCaptureTimeUtc = selected.Max(window => window.CapturedAtUtc);
            var sequence = 0L;
            var values = selected.SelectMany(window =>
                window.Evidence.Samples.Select(sample => new VoltageSample(
                    sample.TimestampNanoseconds,
                    window.CapturedAtUtc,
                    sample.Microvolts / 1_000_000d,
                    sensor.SensorId,
                    "remote_executor")
                {
                    Sequence = ++sequence,
                    UpdateSequence = sequence,
                    ValueChanged = true,
                })).ToArray();
            return (LastCaptureTimeUtc, values);
        }
    }

    public InvalidCalculationResultException(string resultCode, string message)
        : base(message)
    {
        ResultCode = resultCode;
    }
```

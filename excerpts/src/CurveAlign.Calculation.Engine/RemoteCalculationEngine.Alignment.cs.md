# `src/CurveAlign.Calculation.Engine/RemoteCalculationEngine.Alignment.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static CalculationTransition IssueZeroBaseline(EngineState state)
    {
        var ccd = state.CcdIndex;
        var core = state.Ranking
            .Where(item => item.CcdId == ccd)
            .OrderBy(item => item.Rank)
            .First();
        var offsets = state.Ranking.ToDictionary(item => item.PhysicalCoreId, _ => 0);
        return IssueMeasure(state, offsets, core.PhysicalCoreId);
    }

    private static void ConsumeZeroBaseline(EngineState state, VoltageWindowEvidence evidence)
    {
        if (!AccumulateStableWindow(state, evidence.Samples))
            return;
        var samples = TakeStableSamples(state);
        var measurement = BuildMeasurement(
            state,
            evidence.PhysicalCoreId,
            0,
            0,
            samples);
        state.ZeroBaselines[state.CcdIndex] = measurement;
        state.CcdIndex++;
        if (state.CcdIndex >= state.Request.Cpu.CcdCount)
        {
            state.CcdIndex = 0;
            state.CoreIndex = 0;
            state.Stage = EngineStage.RankingBaseline;
        }
    }

    private static void ConsumeRankingBaseline(EngineState state, VoltageWindowEvidence evidence)
    {
        if (!AccumulateStableWindow(state, evidence.Samples))
            return;
        var samples = TakeStableSamples(state);
        state.RankingBaselines[evidence.PhysicalCoreId] = BuildMeasurement(
            state,
            evidence.PhysicalCoreId,
            0,
            0,
            samples);
        state.CoreIndex++;
        if (state.CoreIndex < state.Ranking.Count)
            return;

        if (state.Request.Settings.UseMeasuredRanking)
            ApplyMeasuredRanking(state);
        SelectReferences(state);
        state.CcdIndex = 0;
        state.CoreIndex = 0;
        state.InheritedAlignmentStart = 0;
        state.Stage = EngineStage.AlignmentSearch;
    }

    private CalculationTransition IssueAlignment(EngineState state)
    {
        while (state.CcdIndex < state.Request.Cpu.CcdCount)
        {
            var ranking = CcdRanking(state, state.CcdIndex);
            if (state.CoreIndex >= ranking.Count)
            {
                state.CcdIndex++;
                state.CoreIndex = 0;
                state.InheritedAlignmentStart = 0;
                state.AlignmentSearch = null;
                continue;
            }

            var core = ranking[state.CoreIndex];
            var ccd = state.CcdResults[state.CcdIndex];
            if (core.PhysicalCoreId == ccd.ReferenceCoreId)
            {
                var measurement = WithReference(
                    state.RankingBaselines[core.PhysicalCoreId],
                    ccd.ReferenceMicrovolts);
                state.AlignmentResults[core.PhysicalCoreId] = CreateCoreResult(
                    core,
                    measurement,
                    "matched");
                state.CoreIndex++;
                continue;
            }

            state.AlignmentSearch ??= CreateAlignmentSearch(
                state,
                core.PhysicalCoreId,
                ccd.ReferenceMicrovolts,
                state.Request.Settings.UseMeasuredRanking
                    ? state.InheritedAlignmentStart
                    : 0);
            var search = state.AlignmentSearch;
            if (search.CandidateIndex >= search.CandidateOffsets.Count)
                throw new InvalidOperationException("Alignment search exhausted without a result.");
            var offset = search.CandidateOffsets[search.CandidateIndex];
            var offsets = state.Ranking.ToDictionary(
                item => item.PhysicalCoreId,
                _ => state.Request.Settings.MinimumOffset);
            offsets[core.PhysicalCoreId] = offset;
            return IssueMeasure(state, offsets, core.PhysicalCoreId);
        }

        FinishAlignment(state);
        return IssueNext(state);
    }

    private static void ConsumeAlignment(EngineState state, VoltageWindowEvidence evidence)
    {
        var search = state.AlignmentSearch ??
            throw new EngineEvidenceException("alignment_search_state_missing");
        var offset = search.CandidateOffsets[search.CandidateIndex++];
        var measurement = BuildMeasurement(
            state,
            evidence.PhysicalCoreId,
            offset,
            search.ReferenceMicrovolts,
            evidence.Samples);
        search.Measurements.Add(measurement);
        MeasurementState? selected = null;
        string? status = null;
        var tolerance = state.Request.Settings.VoltageToleranceMicrovolts;

        if (search.Measurements.Count == 1 && search.InheritedStartActive &&
            measurement.RepresentativeMicrovolts < search.ReferenceMicrovolts - tolerance)
        {
            search.CandidateOffsets = Enumerable.Range(
                    search.StartOffset + 1,
                    -search.StartOffset)
                .ToList();
            search.CandidateIndex = 0;
            search.InheritedStartActive = false;
            return;
        }
        if (offset == 0 &&
            measurement.RepresentativeMicrovolts < search.ReferenceMicrovolts - tolerance)
        {
            selected = measurement;
            status = "measurement_unstable";
        }
        else if (MeasurementMath.IsVoltageMatch(
                     measurement.RepresentativeMicrovolts,
                     search.ReferenceMicrovolts,
                     tolerance))
        {
            selected = measurement;
            status = "matched";
        }
        else if (search.Measurements.Count >= 2 &&
                 MeasurementMath.CrossedReference(
                     search.Measurements[^2].RepresentativeMicrovolts,
                     measurement.RepresentativeMicrovolts,
                     search.ReferenceMicrovolts))
        {
            selected = MeasurementMath.SelectNearest(search.Measurements[^2], measurement);
            status = "nearest_match";
        }
        else if (offset == state.Request.Settings.MinimumOffset)
        {
            if (measurement.RepresentativeMicrovolts > search.ReferenceMicrovolts + tolerance)
            {
                selected = measurement;
                status = "limit_reached";
            }
            else
            {
                selected = search.Measurements
                    .OrderBy(item => Math.Abs(
                        item.RepresentativeMicrovolts - item.ReferenceMicrovolts))
                    .ThenByDescending(item => item.Offset)
                    .First();
                status = "nearest_match";
            }
        }

        if (selected is null)
            return;
        var core = state.Ranking.Single(item => item.PhysicalCoreId == evidence.PhysicalCoreId);
        var result = CreateCoreResult(core, selected, status!);
        result.Measurements = search.Measurements.ToList();
        state.AlignmentResults[core.PhysicalCoreId] = result;
        if (state.Request.Settings.UseMeasuredRanking)
            state.InheritedAlignmentStart = result.Offset;
        state.AlignmentSearch = null;
        state.CoreIndex++;
    }

    private static AlignmentSearchState CreateAlignmentSearch(
        EngineState state,
        int physicalCoreId,
        double referenceMicrovolts,
        int startOffset)
    {
        var minimum = state.Request.Settings.MinimumOffset;
        return new AlignmentSearchState
        {
            PhysicalCoreId = physicalCoreId,
            ReferenceMicrovolts = referenceMicrovolts,
            StartOffset = startOffset,
            InheritedStartActive = startOffset < 0,
            CandidateOffsets = CandidateOffsets(minimum, startOffset),
            CandidateIndex = 0,
        };
    }

    private static void ApplyMeasuredRanking(EngineState state)
    {
        var reordered = new List<CalculationCore>(state.Ranking.Count);
        foreach (var ccdId in Enumerable.Range(0, state.Request.Cpu.CcdCount))
        {
            reordered.AddRange(state.Ranking
                .Where(core => core.CcdId == ccdId)
                .OrderBy(core => state.RankingBaselines[core.PhysicalCoreId]
                    .RepresentativeMicrovolts)
                .ThenBy(core => core.Rank)
                .Select((core, index) => core with
                {
                    Rank = index + 1,
                    IsGoldCore = ccdId == 0 && index == 0,
                    IsSilverCore = ccdId == 0 && index == 1,
                    RankingSource = "measured_voltage",
                }));
        }
        state.Ranking = reordered;
    }

    private static void SelectReferences(EngineState state)
    {
        foreach (var ccdId in Enumerable.Range(0, state.Request.Cpu.CcdCount))
        {
            var ranking = CcdRanking(state, ccdId);
            var reference = ranking[0];
            var voltage = state.RankingBaselines[reference.PhysicalCoreId]
                .RepresentativeMicrovolts;
            foreach (var core in ranking.Skip(1))
            {
                var candidate = state.RankingBaselines[core.PhysicalCoreId]
                    .RepresentativeMicrovolts;
                if (candidate < voltage - state.Request.Settings.VoltageToleranceMicrovolts)
                {
                    reference = core;
                    voltage = candidate;
                }
            }
            state.CcdResults[ccdId] = new CcdState
            {
                CcdId = ccdId,
                ReferenceCoreId = reference.PhysicalCoreId,
                ReferenceMicrovolts = voltage,
                Ranking = ranking.Select(core => core.PhysicalCoreId).ToList(),
            };
        }
    }
```

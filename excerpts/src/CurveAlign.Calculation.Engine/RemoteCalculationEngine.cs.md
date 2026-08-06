# `src/CurveAlign.Calculation.Engine/RemoteCalculationEngine.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public CalculationTransition Start(CalculationStartRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var normalized = ValidateAndNormalize(request);
        var restoreFmax = normalized.CatalogStandardFmaxMhz is int catalogFmax
            ? StandardFmaxPolicy.ValidateFmax(catalogFmax)
            : StandardFmaxPolicy.Resolve(
                normalized.Cpu.Model,
                normalized.InitialHardware.FmaxMhz);
        var effectiveFmax = normalized.RequestedFmaxMhz is int requested
            ? StandardFmaxPolicy.ValidateFmax(requested)
            : restoreFmax;
        var state = new EngineState
        {
            Request = normalized,
            Ranking = normalized.Cpu.Cores.ToList(),
            InitialOffsets = normalized.InitialHardware.Offsets.ToDictionary(),
            EffectiveFmaxMhz = effectiveFmax,
            RestoreFmaxMhz = restoreFmax,
            Stage = EngineStage.ZeroOffsetBaseline,
            Sequence = 0,
            Revision = 0,
        };
        return IssueNext(state);
    }

    public CalculationTransition Advance(
        CalculationState state,
        CalculationEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(evidence);
        if (!string.Equals(
                state.AlgorithmVersion,
                CalculationAlgorithm.Version,
                StringComparison.Ordinal))
        {
            throw new ArgumentException("Unsupported calculation algorithm state.", nameof(state));
        }

        var current = Deserialize(state);
        if (current.Revision != state.Revision)
            throw new ArgumentException("Calculation state revision is inconsistent.", nameof(state));
        if (current.Stage is EngineStage.Completed or EngineStage.Aborted)
            throw new InvalidOperationException("The calculation is already terminal.");

        try
        {
            switch (evidence)
            {
                case VoltageWindowEvidence voltage:
                    ConsumeVoltageEvidence(current, voltage);
                    break;
                case UserDecisionEvidence decision:
                    ConsumeUserDecision(current, decision);
                    break;
                default:
                    throw new EngineEvidenceException("unsupported_evidence_type");
            }
            return IssueNext(current);
        }
        catch (EngineEvidenceException exception)
        {
            return Abort(current, exception.ReasonCode);
        }
        catch (OverflowException)
        {
            return Abort(current, "numeric_overflow");
        }
    }

    private static void ValidateSettings(CalculationSettings settings)
    {
        if (settings.MinimumOffset is < MinimumHardwareOffset or >= 0 ||
            settings.VoltageToleranceMicrovolts is <= 0 or > 100_000 ||
            settings.SettleMilliseconds is < 0 or > 60_000 ||
            settings.SampleIntervalMilliseconds is < 10 or > 5_000 ||
            settings.SampleWindowMilliseconds is <= 0 or > 120_000 ||
            settings.MinimumValidSamples < 2 ||
            settings.MaximumStandardDeviationMicrovolts <= 0 ||
            SampleCount(settings) > MaximumSamplesPerVoltageWindow)
        {
            throw new ArgumentException("Invalid calculation settings.", nameof(settings));
        }
    }

    private static int ValidateHardwareOffset(int offset)
    {
        if (offset is < MinimumHardwareOffset or > MaximumHardwareOffset)
            throw new ArgumentOutOfRangeException(nameof(offset));
        return offset;
    }

    private static CalculationState Serialize(EngineState state)
    {
        state.Revision++;
        return new CalculationState(
            CalculationAlgorithm.Version,
            state.Revision,
            JsonSerializer.Serialize(state, StateJsonOptions));
    }

    private static string NextToken(EngineState state)
    {
        state.Sequence++;
        return $"ca1:{state.Sequence}";
    }
```

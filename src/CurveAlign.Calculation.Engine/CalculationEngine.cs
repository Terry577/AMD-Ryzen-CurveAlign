// SPDX-License-Identifier: GPL-3.0-only
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CurveAlign.Calculation.Engine;

/// <summary>
/// Pure, deterministic local calculation state machine. It performs no
/// hardware, clock, random, network, or storage operations.
/// </summary>
public sealed partial class CalculationEngine
{
    private const int MinimumHardwareOffset = -50;
    private const int MaximumHardwareOffset = 50;
    private const int MinimumContributionOffset = -43;
    private const int MaximumSamplesPerVoltageWindow = 512;

    private static readonly JsonSerializerOptions StateJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public CalculationTransition Start(CalculationStartRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var normalized = ValidateAndNormalize(request);
        if (!StandardFmaxPolicy.TryResolve(normalized.Cpu.Model, out var restoreFmax))
            throw new ArgumentException("No matching local CPU profile.", nameof(request));
        var effectiveFmax = restoreFmax;
        if (request.MeasureCurveSweep)
            ValidateContributionSweep(BuildSweep(effectiveFmax));
        var state = new EngineState
        {
            Request = normalized,
            Ranking = normalized.Cpu.Cores.ToList(),
            InitialOffsets = normalized.InitialHardware.Offsets.ToDictionary(),
            EffectiveFmaxMhz = effectiveFmax,
            RestoreFmaxMhz = normalized.RestoreInitialFmaxOnSuccess
                ? normalized.InitialHardware.FmaxMhz
                : restoreFmax,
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

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822",
        Justification = "The state-machine API intentionally exposes Start, Advance, and Cancel on one service instance.")]
    public CalculationTransition Cancel(
        CalculationState state,
        string reasonCode)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonCode);
        if (reasonCode.Length > 64 ||
            !CalculationCancellationReasons.Allowed.Contains(reasonCode))
        {
            throw new ArgumentOutOfRangeException(
                nameof(reasonCode),
                "The cancellation reason code is not allowlisted.");
        }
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
        return Abort(current, reasonCode);
    }

    private static CalculationStartRequest ValidateAndNormalize(
        CalculationStartRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.SessionId) || request.SessionId.Length > 128)
            throw new ArgumentException("A bounded session ID is required.", nameof(request));
        ArgumentNullException.ThrowIfNull(request.Cpu);
        ArgumentNullException.ThrowIfNull(request.InitialHardware);
        ArgumentNullException.ThrowIfNull(request.Settings);
        if (!Enum.IsDefined(request.Mode))
            throw new ArgumentException("Unsupported calculation mode.", nameof(request));
        ValidateCpu(request.Cpu);
        ValidateSettings(request.Settings);
        var expectedIds = request.Cpu.Cores
            .Select(core => core.PhysicalCoreId)
            .Order()
            .ToArray();
        if (!request.InitialHardware.Offsets.Keys.Order().SequenceEqual(expectedIds))
            throw new ArgumentException("Initial offsets do not cover the CPU topology.", nameof(request));
        foreach (var offset in request.InitialHardware.Offsets.Values)
            ValidateHardwareOffset(offset);
        StandardFmaxPolicy.ValidateFmax(request.InitialHardware.FmaxMhz);
        var cores = request.Cpu.Cores
            .OrderBy(core => core.CcdId)
            .ThenBy(core => core.Rank)
            .Select(core => core with
            {
                LogicalProcessorIds = core.LogicalProcessorIds.Order().ToArray(),
            })
            .ToArray();
        var cpu = request.Cpu with { Cores = cores };
        return request with
        {
            Cpu = cpu,
            InitialHardware = request.InitialHardware with
            {
                Offsets = request.InitialHardware.Offsets
                    .OrderBy(pair => pair.Key)
                    .ToDictionary(),
            },
        };
    }

    private static void ValidateCpu(CalculationCpu cpu)
    {
        if (string.IsNullOrWhiteSpace(cpu.Model) ||
            cpu.CcdCount is < 1 or > 2 ||
            cpu.PhysicalCoreCount < 1 ||
            cpu.LogicalProcessorCount < cpu.PhysicalCoreCount ||
            cpu.Cores.Count != cpu.PhysicalCoreCount)
        {
            throw new ArgumentException("Invalid CPU identity or topology.", nameof(cpu));
        }
        var ids = cpu.Cores.Select(core => core.PhysicalCoreId).Order().ToArray();
        if (!ids.SequenceEqual(Enumerable.Range(0, ids.Length)))
            throw new ArgumentException("Physical core IDs must be contiguous.", nameof(cpu));
        var logicalIds = cpu.Cores.SelectMany(core => core.LogicalProcessorIds).ToArray();
        if (logicalIds.Length != cpu.LogicalProcessorCount ||
            logicalIds.Any(id => id < 0) ||
            logicalIds.Distinct().Count() != logicalIds.Length)
        {
            throw new ArgumentException("Invalid logical processor mapping.", nameof(cpu));
        }
        foreach (var ccd in Enumerable.Range(0, cpu.CcdCount))
        {
            var cores = cpu.Cores.Where(core => core.CcdId == ccd).OrderBy(core => core.Rank).ToArray();
            if (cores.Length == 0 ||
                !cores.Select(core => core.Rank).SequenceEqual(Enumerable.Range(1, cores.Length)) ||
                (ccd == 0 && (!cores[0].IsGoldCore || cores.Count(core => core.IsGoldCore) != 1)) ||
                (ccd != 0 && cores.Any(core => core.IsGoldCore || core.IsSilverCore)))
            {
                throw new ArgumentException("Per-CCD ranking is incomplete or inconsistent.", nameof(cpu));
            }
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

    private static int[] BuildSweep(int frequency) =>
        Enumerable.Range(-8, 17).Select(index => checked(frequency + index * 25)).ToArray();

    private static void ValidateContributionSweep(int[] values)
    {
        if (values.Length != 17)
            throw new ArgumentException("A contribution sweep requires 17 FMax points.");
        foreach (var value in values)
            StandardFmaxPolicy.ValidateFmax(value);
        if (values.Zip(values.Skip(1)).Any(pair => pair.Second - pair.First != 25))
            throw new ArgumentException("Contribution FMax points must increase by 25 MHz.");
    }

    private static int ValidateHardwareOffset(int offset)
    {
        if (offset is < MinimumHardwareOffset or > MaximumHardwareOffset)
            throw new ArgumentOutOfRangeException(nameof(offset));
        return offset;
    }

    private static EngineState Deserialize(CalculationState state) =>
        JsonSerializer.Deserialize<EngineState>(state.Payload, StateJsonOptions) ??
        throw new ArgumentException("Calculation state payload is invalid.", nameof(state));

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

    private static Dictionary<int, int> CopyOffsets(
        IReadOnlyDictionary<int, int> offsets) =>
        offsets.OrderBy(pair => pair.Key).ToDictionary();

    private static int SampleCount(CalculationSettings settings) =>
        Math.Max(
            settings.MinimumValidSamples,
            (int)Math.Ceiling(
                settings.SampleWindowMilliseconds /
                (double)settings.SampleIntervalMilliseconds) + 1);
}

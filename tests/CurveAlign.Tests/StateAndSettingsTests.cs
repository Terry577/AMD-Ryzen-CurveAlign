using CurveAlign.Core.Application;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;

namespace CurveAlign.Tests;

public sealed class StateAndSettingsTests
{
    [Fact]
    public void StateMachineRejectsInvalidTransition()
    {
        var machine = new SessionStateMachine();
        Assert.Throws<InvalidOperationException>(() => machine.Transition(SessionState.Completed));
    }

    [Fact]
    public void SafetyCriticalAlgorithmOverridesAreRejected()
    {
        var settings = new AlgorithmSettings { MaximumOffset = -1 };
        Assert.Throws<ArgumentException>(settings.Validate);
    }

    [Fact]
    public void AlgorithmSettingsRejectNegativeSettleTimeAndNonFiniteThresholds()
    {
        Assert.Throws<ArgumentException>(
            new AlgorithmSettings { SettleTime = TimeSpan.FromMilliseconds(-1) }.Validate);
        Assert.Throws<ArgumentException>(
            new AlgorithmSettings { VoltageToleranceV = double.NaN }.Validate);
        Assert.Throws<ArgumentException>(
            new AlgorithmSettings
            {
                MaximumSampleStandardDeviationV = double.PositiveInfinity,
            }.Validate);
    }

    [Fact]
    public void SamplingSettingsRejectInvalidTimings()
    {
        Assert.Throws<ArgumentException>(
            new SamplingSettings { TargetInterval = TimeSpan.Zero }.Validate);
        Assert.Throws<ArgumentException>(
            new SamplingSettings { StaleAfter = TimeSpan.Zero }.Validate);
        Assert.Throws<ArgumentException>(
            new SamplingSettings { MaximumConsecutiveStaleSamples = 0 }.Validate);
    }

    [Fact]
    public void ProductSettingsRejectDuplicateRanking()
    {
        var settings = new ProductSettings { CoreRanking = [0, 0] };
        Assert.Throws<ArgumentException>(settings.Validate);
    }

    [Theory]
    [InlineData("not-a-digest")]
    [InlineData("gggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggg")]
    public void ProductSettingsRejectInvalidRankingEnvironmentId(string value)
    {
        Assert.Throws<ArgumentException>(
            new ProductSettings { RankingEnvironmentId = value }.Validate);
    }

    [Fact]
    public void SavedRankingRequiresTheSameEnvironmentAndCompleteCoreSet()
    {
        var ranking = new[] { 3, 1, 2, 0 };
        var cores = new[] { 0, 1, 2, 3 };

        Assert.True(CoreRankingCompatibility.IsCompatible(
            ranking,
            cores,
            "device-a",
            "device-a"));
        Assert.False(CoreRankingCompatibility.IsCompatible(
            ranking,
            cores,
            "",
            "device-a"));
        Assert.False(CoreRankingCompatibility.IsCompatible(
            ranking,
            cores,
            "device-a",
            "device-b"));
        Assert.False(CoreRankingCompatibility.IsCompatible(
            ranking,
            [0, 1, 2, 3, 4, 5],
            "device-a",
            "device-a"));
    }

    [Fact]
    public void EmptyRankingIsPortableBecauseItContainsNoHardwareAssumption()
    {
        Assert.True(CoreRankingCompatibility.IsCompatible(
            [],
            [0, 1, 2, 3],
            "",
            "different-device"));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ProductSettingsRejectNonFiniteSamplingValues(double value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            new ProductSettings { SettleTimeSeconds = value }.Validate);
        Assert.Throws<ArgumentOutOfRangeException>(
            new ProductSettings { SampleWindowSeconds = value }.Validate);
        Assert.Throws<ArgumentOutOfRangeException>(
            new ProductSettings { VoltageToleranceV = value }.Validate);
    }
}

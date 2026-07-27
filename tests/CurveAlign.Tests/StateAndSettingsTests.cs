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
    public void ProductSettingsRejectDuplicateRanking()
    {
        var settings = new ProductSettings { CoreRanking = [0, 0] };
        Assert.Throws<ArgumentException>(settings.Validate);
    }
}

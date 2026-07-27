namespace CurveAlign.Core.Algorithm;

public static class VoltageProfiles
{
    public static double NextLowerTarget(double defaultVoltage)
    {
        var millivolts = (int)Math.Floor(defaultVoltage * 1000 + 1e-9);
        var target = (millivolts / 50) * 50;
        if (target >= millivolts)
            target -= 50;
        return target / 1000d;
    }

    public static double FollowingTarget(double currentTarget) =>
        Math.Round(currentTarget - 0.020, 4, MidpointRounding.AwayFromZero);
}

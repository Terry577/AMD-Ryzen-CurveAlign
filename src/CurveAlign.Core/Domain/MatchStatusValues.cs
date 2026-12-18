// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Core.Domain;

public static class MatchStatusValues
{
    public static string ToWireValue(MatchStatus status) => status switch
    {
        MatchStatus.Matched => "matched",
        MatchStatus.NearestMatch => "nearest_match",
        MatchStatus.LimitReached => "limit_reached",
        MatchStatus.MeasurementUnstable => "measurement_unstable",
        MatchStatus.SensorFailure => "sensor_failure",
        MatchStatus.Cancelled => "cancelled",
        _ => "failed",
    };
}

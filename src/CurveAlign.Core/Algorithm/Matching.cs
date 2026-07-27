using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Algorithm;

public static class Matching
{
    public static double VoltageError(double measured, double reference)
    {
        if (!double.IsFinite(measured) || !double.IsFinite(reference))
            throw new ArgumentException("Voltages must be finite.");
        return Math.Abs(measured - reference);
    }

    public static bool IsVoltageMatch(double measured, double reference, double tolerance) =>
        Math.Abs(VoltageError(measured, reference)) <= tolerance;

    public static bool CrossedReference(double previous, double current, double reference) =>
        (previous - reference) * (current - reference) < 0;

    public static CandidateMeasurement SelectNearest(
        CandidateMeasurement first,
        CandidateMeasurement second)
    {
        var firstError = Math.Abs(first.RepresentativeVoltageV - first.ReferenceVoltageV);
        var secondError = Math.Abs(second.RepresentativeVoltageV - second.ReferenceVoltageV);
        if (firstError < secondError)
            return first;
        if (secondError < firstError)
            return second;
        return first.Offset >= second.Offset ? first : second;
    }
}

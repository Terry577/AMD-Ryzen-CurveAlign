namespace CurveAlign.Cloud.Api.Validation;

public static class ContributionPhasePolicy
{
    public const string ZeroOffset = "zero_offset";
    public const string Aligned = "aligned";
    public const string AlignedMinus4 = "aligned_minus_4";
    public const string AlignedMinus8 = "aligned_minus_8";

    private static readonly string[] LegacyPhases =
    [
        ZeroOffset,
        Aligned,
    ];

    private static readonly string[] FourPhaseProtocol =
    [
        ZeroOffset,
        Aligned,
        AlignedMinus4,
        AlignedMinus8,
    ];

    public static IReadOnlyList<string> RequiredPhases(string? clientVersion) =>
        IsFourPhaseVersion(clientVersion)
            ? FourPhaseProtocol
            : LegacyPhases;

    public static bool IsAllowed(string? phase) =>
        FourPhaseProtocol.Contains(phase, StringComparer.Ordinal);

    public static int RequiredDelta(string? phase) => phase switch
    {
        ZeroOffset => 0,
        Aligned => 0,
        AlignedMinus4 => -4,
        AlignedMinus8 => -8,
        _ => int.MinValue,
    };

    public static bool IsAlignedFamily(string? phase) =>
        phase is Aligned or AlignedMinus4 or AlignedMinus8;

    private static bool IsFourPhaseVersion(string? clientVersion)
        => ClientReleaseVersion.IsAtLeast(clientVersion, 0, 6, 2);
}

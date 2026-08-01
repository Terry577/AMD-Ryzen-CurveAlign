namespace CurveAlign.Cloud.Api.Validation;

public static class ClientReleaseVersion
{
    public static bool IsAtLeast(
        string? clientVersion,
        int major,
        int minor,
        int build)
    {
        var normalized = clientVersion?.Trim();
        if (string.IsNullOrEmpty(normalized))
            return false;
        var suffix = normalized.IndexOfAny(['-', '+']);
        var numeric = suffix < 0 ? normalized : normalized[..suffix];
        // Identity validation accepts future channel names as well as semantic
        // versions. Treat an unparseable, non-empty value as the current
        // protocol so every version-gated policy fails closed in the same way.
        return !Version.TryParse(numeric, out var parsed) ||
            parsed >= new Version(major, minor, build);
    }
}

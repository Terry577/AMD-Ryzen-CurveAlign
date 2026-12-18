// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using System.Text.RegularExpressions;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Application;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Smu;

public sealed record SmuCoreLayout(
    IReadOnlyDictionary<int, bool> CoreStatuses,
    IReadOnlyDictionary<int, int> EnabledCoreToPhysicalCore)
{
    public int EnabledCoreCount => EnabledCoreToPhysicalCore.Count != 0
        ? EnabledCoreToPhysicalCore.Count
        : CoreStatuses.Count(pair => pair.Value);
}

public static partial class SmuOutputParser
{
    public static IReadOnlyList<int> ParseOffsets(string standardOutput)
    {
        var lines = NonEmptyLines(standardOutput);
        if (lines.Length != 1)
            throw new BackendException("Terse offset response must contain exactly one CSV line.");
        return ParseOffsetCsv(lines[0], "Malformed terse offset list.");
    }

    public static IReadOnlyList<int> ParseLegacyOffsets(string standardOutput)
    {
        var lines = NonEmptyLines(standardOutput);
        var headings = lines
            .Select((line, index) => (line, index))
            .Where(item => item.line == "Current PBO offsets:")
            .ToArray();
        if (headings.Length != 1 || headings[0].index + 1 >= lines.Length)
            throw new BackendException(
                "Legacy offset response must contain one heading followed by CSV values.");
        return ParseOffsetCsv(lines[headings[0].index + 1], "Malformed legacy offset list.");
    }

    public static int ParseFmax(string standardOutput)
    {
        var lines = NonEmptyLines(standardOutput);
        if (lines.Length != 1)
            throw new BackendException("FMax response must contain exactly one line.");
        var match = FmaxRegex().Match(lines[0]);
        if (!match.Success ||
            !int.TryParse(match.Groups["mhz"].Value, CultureInfo.InvariantCulture, out var value))
            throw new BackendException("Malformed FMax response.");
        try
        {
            return HardwareSafety.ValidateFmax(value);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new BackendException($"Invalid FMax response: {exception.Message}", exception);
        }
    }

    public static HardwareControlState ParseHardwareState(
        string standardOutput,
        int expectedOffsetCount,
        IReadOnlyDictionary<int, int>? appliedOffsets = null,
        int? appliedFmaxMhz = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(
            expectedOffsetCount,
            1,
            nameof(expectedOffsetCount));
        if (appliedOffsets is not null &&
            (!appliedOffsets.Keys.Order().SequenceEqual(
                Enumerable.Range(0, expectedOffsetCount)) ||
             appliedOffsets.Values.Any(value =>
                 value is < ProductLimits.MinimumHardwareCoOffset or
                     > ProductLimits.MaximumHardwareCoOffset)))
        {
            throw new BackendException(
                "Combined SMU state parser received an invalid applied CO layout.");
        }
        if (appliedFmaxMhz is int targetFmax)
        {
            try
            {
                HardwareSafety.ValidateFmax(targetFmax);
            }
            catch (ArgumentOutOfRangeException exception)
            {
                throw new BackendException(
                    "Combined SMU state parser received an invalid applied FMax.",
                    exception);
            }
        }

        var lines = NonEmptyLines(standardOutput);
        var lineIndex = 0;
        if (appliedOffsets is not null)
        {
            var acknowledgedPhysicalCores = new HashSet<int>();
            foreach (var pair in appliedOffsets.OrderBy(pair => pair.Key))
            {
                if (lineIndex >= lines.Length)
                    throw MalformedHardwareStateResponse();
                var acknowledgement =
                    OffsetSetAcknowledgementRegex().Match(lines[lineIndex++]);
                if (!acknowledgement.Success ||
                    !int.TryParse(
                        acknowledgement.Groups["core"].Value,
                        CultureInfo.InvariantCulture,
                        out var core) ||
                    !int.TryParse(
                        acknowledgement.Groups["offset"].Value,
                        CultureInfo.InvariantCulture,
                        out var offset) ||
                    !int.TryParse(
                        acknowledgement.Groups["physical"].Value,
                        CultureInfo.InvariantCulture,
                        out var physicalCore) ||
                    !acknowledgedPhysicalCores.Add(physicalCore) ||
                    core != pair.Key ||
                    offset != pair.Value)
                {
                    throw MalformedHardwareStateResponse();
                }
            }
        }
        if (lineIndex >= lines.Length ||
            !OffsetCsvRegex().IsMatch(lines[lineIndex]))
        {
            throw MalformedHardwareStateResponse();
        }
        var offsets = ParseOffsetCsv(
            lines[lineIndex++],
            "Malformed combined SMU offset list.");
        if (offsets.Length != expectedOffsetCount)
        {
            throw new BackendException(
                $"Combined SMU state returned {offsets.Length} offsets; " +
                $"expected {expectedOffsetCount}.");
        }
        if (appliedFmaxMhz is int expectedFmax)
        {
            if (lineIndex >= lines.Length)
                throw MalformedHardwareStateResponse();
            var acknowledgement =
                FmaxSetAcknowledgementRegex().Match(lines[lineIndex++]);
            if (!acknowledgement.Success ||
                !int.TryParse(
                    acknowledgement.Groups["mhz"].Value,
                    CultureInfo.InvariantCulture,
                    out var acknowledgedFmax) ||
                acknowledgedFmax != expectedFmax)
            {
                throw MalformedHardwareStateResponse();
            }
        }
        if (lineIndex != lines.Length - 1 ||
            !FmaxRegex().IsMatch(lines[lineIndex]))
        {
            throw MalformedHardwareStateResponse();
        }
        return new HardwareControlState(
            offsets
                .Select((value, index) => (index, value))
                .ToDictionary(pair => pair.index, pair => pair.value),
            ParseFmax(lines[lineIndex]));
    }

    private static BackendException MalformedHardwareStateResponse() =>
        new(
            "Combined SMU state response does not match the exact requested " +
            "operation sequence.");

    public static IReadOnlyDictionary<int, bool> ParseCoreStatuses(
        string standardOutput
        ,
        bool legacy) =>
        ParseCoreLayout(standardOutput, legacy).CoreStatuses;

    public static SmuCoreLayout ParseCoreLayout(
        string standardOutput
        ,
        bool legacy)
    {
        var statuses = new Dictionary<int, bool>();
        var enabledMappings = new Dictionary<int, int>();
        var unmappedEnabled = new HashSet<int>();
        var regex = legacy ? LegacyCoreStatusRegex() : CoreStatusRegex();
        foreach (var line in standardOutput.SplitLines())
        {
            var match = regex.Match(line);
            if (!match.Success)
                continue;
            var core = int.Parse(match.Groups["core"].Value, CultureInfo.InvariantCulture);
            if (statuses.ContainsKey(core))
                throw new BackendException($"Duplicate status for core {core}.");
            var enabled = match.Groups["status"].Value == "Enabled";
            statuses[core] = enabled;
            if (legacy)
                continue;
            var mapped = match.Groups["enabled"];
            if (mapped.Success)
            {
                if (!enabled)
                    throw new BackendException(
                        $"Disabled physical core {core} has an enabled-core mapping.");
                var index = int.Parse(mapped.Value, CultureInfo.InvariantCulture);
                if (!enabledMappings.TryAdd(index, core))
                    throw new BackendException($"Duplicate enabled-core mapping {index}.");
            }
            else if (enabled)
            {
                unmappedEnabled.Add(core);
            }
        }
        if (statuses.Count == 0)
            throw new BackendException("No core status lines found.");
        if (!statuses.Keys.Order().SequenceEqual(Enumerable.Range(0, statuses.Count)))
            throw new BackendException("Core status identifiers are not contiguous from zero.");
        if (enabledMappings.Count != 0 &&
            (unmappedEnabled.Count != 0 ||
             !enabledMappings.Keys.Order().SequenceEqual(
                 Enumerable.Range(0, enabledMappings.Count))))
            throw new BackendException("Enabled-core mapping is incomplete or non-contiguous.");
        return new SmuCoreLayout(statuses, enabledMappings);
    }

    private static int[] ParseOffsetCsv(string csv, string malformedMessage)
    {
        var raw = csv.Split(',');
        if (raw.Length == 0 || raw.Any(value => string.IsNullOrWhiteSpace(value)))
            throw new BackendException(malformedMessage);
        try
        {
            return raw.Select(value => HardwareSafety.ValidateHardwareCoOffset(
                int.Parse(value.Trim(), CultureInfo.InvariantCulture))).ToArray();
        }
        catch (Exception exception) when (
            exception is FormatException or OverflowException or
                ArgumentOutOfRangeException)
        {
            throw new BackendException(malformedMessage, exception);
        }
    }

    private static string[] NonEmptyLines(string value) =>
        value.SplitLines().Select(line => line.Trim()).Where(line => line.Length != 0).ToArray();

    private static string[] SplitLines(this string value) =>
        value.ReplaceLineEndings("\n").Split('\n');

    [GeneratedRegex(
        @"^\s*Physical\s+core\s+(?<core>\d+)\s*:\s*(?<status>Enabled|Disabled)(?:\s+\(enabled\s+core\s+(?<enabled>\d+)\))?\s*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex CoreStatusRegex();

    [GeneratedRegex(
        @"^\s*Core\s+(?<core>\d+)\s*:\s*(?<status>Enabled|Disabled)\s*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex LegacyCoreStatusRegex();

    [GeneratedRegex(
        @"^\s*Current\s+FMax:\s*(?<mhz>\d+)\s+MHz\.\s*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex FmaxRegex();

    [GeneratedRegex(
        @"^[+-]?\d+(?:\s*,\s*[+-]?\d+)*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex OffsetCsvRegex();

    [GeneratedRegex(
        @"^Set enabled core (?<core>\d+), physical core (?<physical>\d+) offset to (?<offset>[+-]?\d+) \(verified\)\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex OffsetSetAcknowledgementRegex();

    [GeneratedRegex(
        @"^Set FMax to (?<mhz>\d+) MHz\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex FmaxSetAcknowledgementRegex();
}

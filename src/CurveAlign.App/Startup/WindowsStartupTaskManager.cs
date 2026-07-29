using System.Diagnostics;
using System.IO;
using System.Text;
using System.Xml.Linq;

namespace CurveAlign.App.Startup;

internal static class WindowsStartupTaskManager
{
    internal const string TaskName = "CurveAlign Apply Saved Configuration";
    internal const string ApplyArgument = "--apply-saved-configuration-at-boot";
    internal const string StartupDelay = "0000:30";
    private const string StartupDelayIso8601 = "PT30S";

    internal static async Task<WindowsStartupTaskStatus> GetStatusAsync(
        string executablePath,
        CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException(
                "Windows startup task inspection requires Windows.");
        executablePath = Path.GetFullPath(executablePath);
        var query = await RunSchtasksAsync(
            ["/Query", "/TN", TaskName, "/XML"],
            cancellationToken);
        return query.ExitCode == 0
            ? ParseTaskXml(query.StandardOutput, executablePath)
            : WindowsStartupTaskStatus.Missing;
    }

    internal static async Task SetEnabledAsync(
        bool enabled,
        string executablePath,
        CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException(
                "Windows startup task registration requires Windows.");
        executablePath = Path.GetFullPath(executablePath);
        if (!File.Exists(executablePath) ||
            !string.Equals(
                Path.GetExtension(executablePath),
                ".exe",
                StringComparison.OrdinalIgnoreCase))
            throw new FileNotFoundException(
                "CurveAlign.exe could not be registered for Windows startup.",
                executablePath);

        if (enabled)
        {
            var result = await RunSchtasksAsync(
                BuildCreateArguments(executablePath),
                cancellationToken);
            if (result.ExitCode != 0)
                throw CreateFailure("create or update", result);
            var status = await GetStatusAsync(executablePath, cancellationToken);
            if (!status.IsOperational)
                throw new InvalidOperationException(
                    "The Windows startup task was created but failed verification: " +
                    status.Detail);
            return;
        }

        var query = await RunSchtasksAsync(
            ["/Query", "/TN", TaskName],
            cancellationToken);
        if (query.ExitCode != 0)
            return;
        var deletion = await RunSchtasksAsync(
            ["/Delete", "/TN", TaskName, "/F"],
            cancellationToken);
        if (deletion.ExitCode != 0)
            throw CreateFailure("remove", deletion);
        var statusAfterDelete = await GetStatusAsync(
            executablePath,
            cancellationToken);
        if (statusAfterDelete.Exists)
            throw new InvalidOperationException(
                "The Windows startup task still exists after deletion.");
    }

    internal static IReadOnlyList<string> BuildCreateArguments(string executablePath)
    {
        executablePath = Path.GetFullPath(executablePath);
        return
        [
            "/Create",
            "/TN",
            TaskName,
            "/TR",
            $"\"{executablePath}\" {ApplyArgument}",
            "/SC",
            "ONSTART",
            "/DELAY",
            StartupDelay,
            "/RU",
            "SYSTEM",
            "/RL",
            "HIGHEST",
            "/F",
        ];
    }

    internal static WindowsStartupTaskStatus ParseTaskXml(
        string xml,
        string expectedExecutablePath)
    {
        try
        {
            var document = XDocument.Parse(xml);
            var root = document.Root ??
                       throw new InvalidDataException(
                           "The scheduled-task XML has no root element.");
            var ns = root.Name.Namespace;
            var enabledText = root
                .Element(ns + "Settings")?
                .Element(ns + "Enabled")?
                .Value;
            var enabled = !string.Equals(
                enabledText,
                "false",
                StringComparison.OrdinalIgnoreCase);
            var bootTrigger = root
                .Element(ns + "Triggers")?
                .Elements(ns + "BootTrigger")
                .FirstOrDefault();
            var bootTriggerEnabled = bootTrigger?
                .Element(ns + "Enabled")?
                .Value;
            var bootTriggerValid = bootTrigger is not null &&
                                   !string.Equals(
                                       bootTriggerEnabled,
                                       "false",
                                       StringComparison.OrdinalIgnoreCase) &&
                                   string.Equals(
                                       bootTrigger.Element(ns + "Delay")?.Value,
                                       StartupDelayIso8601,
                                       StringComparison.OrdinalIgnoreCase);
            var principal = root
                .Element(ns + "Principals")?
                .Elements(ns + "Principal")
                .FirstOrDefault();
            var userId = principal?.Element(ns + "UserId")?.Value.Trim() ?? "";
            var systemPrincipal =
                string.Equals(userId, "S-1-5-18", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(userId, "SYSTEM", StringComparison.OrdinalIgnoreCase);
            var highest = string.Equals(
                principal?.Element(ns + "RunLevel")?.Value,
                "HighestAvailable",
                StringComparison.OrdinalIgnoreCase);
            var exec = root
                .Element(ns + "Actions")?
                .Elements(ns + "Exec")
                .FirstOrDefault();
            var command = exec?.Element(ns + "Command")?.Value.Trim() ?? "";
            var arguments = exec?.Element(ns + "Arguments")?.Value.Trim() ?? "";
            var commandMatches = PathsEqual(command, expectedExecutablePath);
            var argumentsMatch = string.Equals(
                arguments,
                ApplyArgument,
                StringComparison.Ordinal);
            var operational =
                enabled &&
                bootTriggerValid &&
                systemPrincipal &&
                highest &&
                commandMatches &&
                argumentsMatch;
            var detail = operational
                ? "The task is enabled and matches the current CurveAlign executable."
                : string.Join(
                    "; ",
                    new[]
                    {
                        enabled ? null : "task disabled",
                        bootTriggerValid ? null : "boot trigger or delay mismatch",
                        systemPrincipal ? null : "principal is not SYSTEM",
                        highest ? null : "run level is not highest",
                        commandMatches ? null : "task points to another executable",
                        argumentsMatch ? null : "startup argument mismatch",
                    }.Where(item => item is not null));
            return new WindowsStartupTaskStatus(
                true,
                enabled,
                operational,
                command,
                arguments,
                detail);
        }
        catch (Exception exception) when (
            exception is System.Xml.XmlException or
                InvalidDataException or
                ArgumentException)
        {
            return new WindowsStartupTaskStatus(
                true,
                false,
                false,
                "",
                "",
                $"Could not parse scheduled-task XML: {exception.Message}");
        }
    }

    private static bool PathsEqual(string first, string second)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(first.Trim('"')),
                Path.GetFullPath(second.Trim('"')),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (
            exception is ArgumentException or
                NotSupportedException or
                PathTooLongException)
        {
            return false;
        }
    }

    private static async Task<ScheduledTaskCommandResult> RunSchtasksAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "schtasks.exe"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
            throw new InvalidOperationException("Windows Task Scheduler could not be started.");
        var outputTask = ReadOutputAsync(
            process.StandardOutput.BaseStream,
            cancellationToken);
        var errorTask = ReadOutputAsync(
            process.StandardError.BaseStream,
            cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return new ScheduledTaskCommandResult(
            process.ExitCode,
            await outputTask,
            await errorTask);
    }

    private static async Task<string> ReadOutputAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        if (bytes.Length >= 2 && bytes[0] == 0xff && bytes[1] == 0xfe)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xfe && bytes[1] == 0xff)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 &&
            bytes[0] == 0xef &&
            bytes[1] == 0xbb &&
            bytes[2] == 0xbf)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var sampleLength = Math.Min(bytes.Length, 64);
        var oddNulls = 0;
        for (var index = 1; index < sampleLength; index += 2)
        {
            if (bytes[index] == 0)
                oddNulls++;
        }
        if (sampleLength >= 4 && oddNulls >= sampleLength / 8)
            return Encoding.Unicode.GetString(bytes);
        return Encoding.UTF8.GetString(bytes);
    }

    private static InvalidOperationException CreateFailure(
        string action,
        ScheduledTaskCommandResult result)
    {
        var detail = string.IsNullOrWhiteSpace(result.StandardError)
            ? result.StandardOutput.Trim()
            : result.StandardError.Trim();
        return new InvalidOperationException(
            $"Could not {action} the Windows startup task (exit {result.ExitCode}). {detail}");
    }

    private sealed record ScheduledTaskCommandResult(
        int ExitCode,
        string StandardOutput,
        string StandardError);
}

internal sealed record WindowsStartupTaskStatus(
    bool Exists,
    bool Enabled,
    bool IsOperational,
    string ExecutablePath,
    string Arguments,
    string Detail)
{
    internal static WindowsStartupTaskStatus Missing { get; } = new(
        false,
        false,
        false,
        "",
        "",
        "The Windows startup task is not registered.");
}

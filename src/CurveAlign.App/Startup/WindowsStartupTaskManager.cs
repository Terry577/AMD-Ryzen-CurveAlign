// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Xml.Linq;
using CurveAlign.Core;

namespace CurveAlign.App.Startup;

internal static class WindowsStartupTaskManager
{
    internal static string ExecutablePath(string applicationRoot) =>
        Path.GetFullPath(Path.Combine(applicationRoot, ProductInfo.ExecutableName));

    internal static bool MatchesInstallation(string? savedExecutable, string applicationRoot) =>
        string.Equals(savedExecutable, ExecutablePath(applicationRoot), StringComparison.OrdinalIgnoreCase);

    internal const string TaskName = "CurveAlign Local Apply Saved Configuration";
    private const string LegacyTask = "CurveAlign Apply Saved Configuration";

    internal static async Task CheckLegacyTaskAsync(CancellationToken cancellationToken)
    {
        var legacy = await RunSchtasksAsync(["/Query", "/TN", LegacyTask, "/XML"], cancellationToken);
        if (legacy.ExitCode == 0)
            throw new InvalidOperationException(
                "旧版开机任务仍存在。请先在旧版关闭开机应用。The original startup task must be removed in the original app first.");
    }
    internal const string ApplyArgument = "--apply-saved-configuration-at-boot";
    private const string LocalSystemSid = "S-1-5-18";
    private const string LocalSystemAccount = "SYSTEM";
    private const string StartupDelayIso8601 = "PT30S";
    private const string RestartIntervalIso8601 = "PT1M";
    private const int RestartCount = 3;
    private const string ExecutionTimeLimitIso8601 = "PT10M";
    private static readonly Encoding TaskXmlEncoding = new UnicodeEncoding(
        bigEndian: false,
        byteOrderMark: true,
        throwOnInvalidBytes: true);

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
                $"{ProductInfo.ExecutableName} could not be registered for Windows startup.",
                executablePath);

        var existing = await GetStatusAsync(executablePath, cancellationToken);
        if (existing.Exists && !existing.IsOperational)
            throw new InvalidOperationException("Task ownership or settings mismatch. No task was modified.");
        if (enabled)
        {
            await CheckLegacyTaskAsync(cancellationToken);
            if (existing.IsOperational)
                return;
            var taskXmlPath = Path.Combine(
                Path.GetTempPath(),
                $"curvealign-startup-{Guid.NewGuid():N}.xml");
            ScheduledTaskCommandResult result;
            try
            {
                await File.WriteAllTextAsync(
                    taskXmlPath,
                    BuildTaskXml(executablePath),
                    TaskXmlEncoding,
                    cancellationToken);
                result = await RunSchtasksAsync(
                    BuildCreateArguments(taskXmlPath),
                    cancellationToken);
            }
            finally
            {
                try
                {
                    File.Delete(taskXmlPath);
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException)
                {
                    // The random task-definition file contains no credentials or secrets.
                }
            }
            if (result.ExitCode != 0)
                throw CreateFailure("create or update", result);
            var status = await GetStatusAsync(executablePath, cancellationToken);
            if (!status.IsOperational)
                throw new InvalidOperationException(
                    "The Windows startup task was created but failed verification: " +
                    status.Detail);
            return;
        }

        if (!existing.IsOperational)
            return;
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

    internal static string BuildTaskXml(string executablePath)
    {
        executablePath = Path.GetFullPath(executablePath);
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var document = new XDocument(
            new XDeclaration("1.0", "utf-16", null),
            new XElement(
                ns + "Task",
                new XAttribute("version", "1.4"),
                new XElement(
                    ns + "RegistrationInfo",
                    new XElement(
                        ns + "Description",
                        "Applies the local user-approved CurveAlign configuration after Windows starts.")),
                new XElement(
                    ns + "Triggers",
                    new XElement(
                        ns + "BootTrigger",
                        new XElement(ns + "Enabled", true),
                        new XElement(ns + "Delay", StartupDelayIso8601))),
                new XElement(
                    ns + "Principals",
                    new XElement(
                        ns + "Principal",
                        new XAttribute("id", "Author"),
                        new XElement(ns + "UserId", LocalSystemSid),
                        new XElement(ns + "RunLevel", "HighestAvailable"))),
                new XElement(
                    ns + "Settings",
                    new XElement(ns + "MultipleInstancesPolicy", "IgnoreNew"),
                    new XElement(ns + "DisallowStartIfOnBatteries", false),
                    new XElement(ns + "StopIfGoingOnBatteries", false),
                    new XElement(ns + "AllowHardTerminate", true),
                    new XElement(ns + "StartWhenAvailable", true),
                    new XElement(ns + "RunOnlyIfNetworkAvailable", false),
                    new XElement(ns + "AllowStartOnDemand", true),
                    new XElement(ns + "Enabled", true),
                    new XElement(ns + "Hidden", false),
                    new XElement(ns + "RunOnlyIfIdle", false),
                    new XElement(ns + "WakeToRun", false),
                    new XElement(ns + "ExecutionTimeLimit", ExecutionTimeLimitIso8601),
                    new XElement(ns + "Priority", 7),
                    new XElement(
                        ns + "RestartOnFailure",
                        new XElement(ns + "Interval", RestartIntervalIso8601),
                        new XElement(ns + "Count", RestartCount))),
                new XElement(
                    ns + "Actions",
                    new XAttribute("Context", "Author"),
                    new XElement(
                        ns + "Exec",
                        new XElement(ns + "Command", executablePath),
                        new XElement(ns + "Arguments", ApplyArgument),
                        new XElement(
                            ns + "WorkingDirectory",
                            Path.GetDirectoryName(executablePath)!)))));
        return $"{document.Declaration}" +
               document.ToString(SaveOptions.DisableFormatting);
    }

    internal static string[] BuildCreateArguments(string taskXmlPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskXmlPath);
        return
        [
            "/Create",
            "/TN",
            TaskName,
            "/XML",
            taskXmlPath,
            "/RU",
            LocalSystemAccount,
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
            var settings = root.Element(ns + "Settings");
            var enabled = BooleanElementHasEffectiveValue(
                settings,
                ns + "Enabled",
                expected: true,
                defaultValue: true);
            var restart = settings?.Element(ns + "RestartOnFailure");
            var executionPolicyValid =
                BooleanElementHasEffectiveValue(
                    settings,
                    ns + "DisallowStartIfOnBatteries",
                    expected: false,
                    defaultValue: true) &&
                BooleanElementHasEffectiveValue(
                    settings,
                    ns + "StopIfGoingOnBatteries",
                    expected: false,
                    defaultValue: true) &&
                BooleanElementHasEffectiveValue(
                    settings,
                    ns + "RunOnlyIfNetworkAvailable",
                    expected: false,
                    defaultValue: false) &&
                BooleanElementHasEffectiveValue(
                    settings,
                    ns + "RunOnlyIfIdle",
                    expected: false,
                    defaultValue: false) &&
                ElementIsOrMissing(
                    settings,
                    ns + "MultipleInstancesPolicy",
                    "IgnoreNew");
            var preferredReliabilityPolicyValid =
                ElementIs(settings, ns + "StartWhenAvailable", "true") &&
                ElementIs(settings, ns + "ExecutionTimeLimit", ExecutionTimeLimitIso8601) &&
                ElementIs(restart, ns + "Interval", RestartIntervalIso8601) &&
                ElementIs(
                    restart,
                    ns + "Count",
                    RestartCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var triggers = root
                .Element(ns + "Triggers")?
                .Elements()
                .ToArray() ?? [];
            var bootTrigger = triggers.Length == 1 &&
                              triggers[0].Name == ns + "BootTrigger"
                ? triggers[0]
                : null;
            var bootTriggerValid = bootTrigger is not null &&
                                   BooleanElementHasEffectiveValue(
                                       bootTrigger,
                                       ns + "Enabled",
                                       expected: true,
                                       defaultValue: true) &&
                                   string.Equals(
                                       bootTrigger.Element(ns + "Delay")?.Value,
                                       StartupDelayIso8601,
                                       StringComparison.OrdinalIgnoreCase);
            var actions = root.Element(ns + "Actions");
            var actionContext = actions?.Attribute("Context")?.Value.Trim() ?? "";
            var principals = root
                .Element(ns + "Principals")?
                .Elements(ns + "Principal")
                .ToArray() ?? [];
            var principal = principals.Length == 1 &&
                            string.Equals(
                                principals[0].Attribute("id")?.Value,
                                actionContext,
                                StringComparison.Ordinal)
                ? principals[0]
                : null;
            var userId = principal?.Element(ns + "UserId")?.Value.Trim() ?? "";
            var systemPrincipal =
                string.Equals(userId, LocalSystemSid, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(userId, LocalSystemAccount, StringComparison.OrdinalIgnoreCase);
            var actionElements = actions?.Elements().ToArray() ?? [];
            var exec = actionElements.Length == 1 &&
                       actionElements[0].Name == ns + "Exec"
                ? actionElements[0]
                : null;
            var command = exec?.Element(ns + "Command")?.Value.Trim() ?? "";
            var arguments = exec?.Element(ns + "Arguments")?.Value.Trim() ?? "";
            var commandMatches = PathsEqual(command, expectedExecutablePath);
            var argumentsMatch = string.Equals(
                arguments,
                ApplyArgument,
                StringComparison.Ordinal);
            var workingDirectory = exec?
                .Element(ns + "WorkingDirectory")?
                .Value.Trim() ?? "";
            var workingDirectoryMatches = PathsEqual(
                workingDirectory,
                Path.GetDirectoryName(expectedExecutablePath)!);
            var operational =
                enabled &&
                bootTriggerValid &&
                systemPrincipal &&
                commandMatches &&
                argumentsMatch &&
                workingDirectoryMatches &&
                executionPolicyValid;
            var detail = operational
                ? preferredReliabilityPolicyValid
                    ? "The task is enabled and matches the current CurveAlign executable."
                    : "The task is enabled and operational; Windows normalized optional reliability settings."
                : string.Join(
                    "; ",
                    new[]
                    {
                        enabled ? null : "task disabled",
                        bootTriggerValid ? null : "boot trigger or delay mismatch",
                        systemPrincipal ? null : "principal is not SYSTEM",
                        commandMatches ? null : "task points to another executable",
                        argumentsMatch ? null : "startup argument mismatch",
                        workingDirectoryMatches ? null : "working directory mismatch",
                        executionPolicyValid
                            ? null
                            : "battery, network, or idle execution policy mismatch",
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

    private static bool ElementIs(
        XElement? parent,
        XName name,
        string expected) =>
        string.Equals(
            parent?.Element(name)?.Value.Trim(),
            expected,
            StringComparison.OrdinalIgnoreCase);

    private static bool ElementIsOrMissing(
        XElement? parent,
        XName name,
        string expected)
    {
        var element = parent?.Element(name);
        return element is null ||
               string.Equals(
                   element.Value.Trim(),
                   expected,
                   StringComparison.OrdinalIgnoreCase);
    }

    private static bool BooleanElementHasEffectiveValue(
        XElement? parent,
        XName name,
        bool expected,
        bool defaultValue)
    {
        var value = parent?.Element(name)?.Value.Trim();
        if (value is null)
            return expected == defaultValue;
        var actual = value.ToUpperInvariant() switch
        {
            "TRUE" or "1" => true,
            "FALSE" or "0" => false,
            _ => (bool?)null,
        };
        return actual == expected;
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
        return DecodeSchtasksOutput(
            buffer.ToArray(),
            checked((int)GetOEMCP()));
    }

    internal static string DecodeSchtasksOutput(
        byte[] bytes,
        int fallbackCodePage)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fallbackCodePage);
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
        if (sampleLength >= 4 &&
            oddNulls >= Math.Max(2, sampleLength / 4))
            return Encoding.Unicode.GetString(bytes);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(fallbackCodePage).GetString(bytes);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();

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

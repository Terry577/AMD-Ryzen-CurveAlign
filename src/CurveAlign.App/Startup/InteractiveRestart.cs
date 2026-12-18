// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.Globalization;
using System.IO;
using CurveAlign.App.Presentation;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Startup;

internal static class InteractiveRestart
{
    internal const string ParentProcessArgument = "--restart-after-pid";
    private static readonly TimeSpan ParentExitTimeout = TimeSpan.FromSeconds(30);

    internal static bool IsLanguageRestartRequired(
        UiLanguage requestedLanguage,
        UiLanguage currentEffectiveLanguage,
        bool isScreenshotMode) =>
        !isScreenshotMode &&
        new Localizer(requestedLanguage).Language != currentEffectiveLanguage;

    internal static InteractiveRestartRequest Parse(
        IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var present = arguments.Any(argument => string.Equals(
            argument,
            ParentProcessArgument,
            StringComparison.Ordinal));
        if (!present)
            return InteractiveRestartRequest.None;
        if (arguments.Count != 2 ||
            !string.Equals(
                arguments[0],
                ParentProcessArgument,
                StringComparison.Ordinal) ||
            !int.TryParse(
                arguments[1],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var parentProcessId) ||
            parentProcessId <= 0)
        {
            return new InteractiveRestartRequest(true, false, null);
        }

        return new InteractiveRestartRequest(true, true, parentProcessId);
    }

    internal static ProcessStartInfo BuildStartInfo(
        string executablePath,
        int parentProcessId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(parentProcessId);
        executablePath = Path.GetFullPath(executablePath);
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = Path.GetDirectoryName(executablePath)!,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add(ParentProcessArgument);
        startInfo.ArgumentList.Add(
            parentProcessId.ToString(CultureInfo.InvariantCulture));
        return startInfo;
    }

    internal static async Task<bool> WaitForParentExitAsync(
        int parentProcessId,
        CancellationToken cancellationToken)
    {
        if (parentProcessId == Environment.ProcessId)
            return false;

        try
        {
            using var parent = Process.GetProcessById(parentProcessId);
            await parent.WaitForExitAsync(cancellationToken)
                .WaitAsync(ParentExitTimeout, cancellationToken);
            return true;
        }
        catch (ArgumentException)
        {
            // The old process can exit before this handoff process opens it.
            return true;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }
}

internal readonly record struct InteractiveRestartRequest(
    bool IsPresent,
    bool IsValid,
    int? ParentProcessId)
{
    internal static InteractiveRestartRequest None { get; } =
        new(false, true, null);
}

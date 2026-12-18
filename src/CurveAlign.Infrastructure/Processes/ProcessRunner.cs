// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.ComponentModel;
using System.Text;
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Processes;

public sealed record CommandResult(
    IReadOnlyList<string> Arguments,
    string StandardOutput,
    string StandardError);

public static class ProcessRunner
{
    public static ProcessStartInfo CreateStartInfo(
        string executable,
        IEnumerable<string> arguments,
        string? dotnetRoot = null)
    {
        var info = new ProcessStartInfo
        {
            FileName = Path.GetFullPath(executable),
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (!string.IsNullOrWhiteSpace(dotnetRoot))
        {
            dotnetRoot = Path.GetFullPath(dotnetRoot);
            if (!File.Exists(Path.Combine(dotnetRoot, "dotnet.exe")))
                throw new FileNotFoundException(
                    "The private .NET runtime is incomplete.",
                    Path.Combine(dotnetRoot, "dotnet.exe"));
            info.Environment["DOTNET_ROOT"] = dotnetRoot;
            info.Environment["DOTNET_ROOT_X64"] = dotnetRoot;
            info.Environment["DOTNET_MULTILEVEL_LOOKUP"] = "0";
        }
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        return info;
    }

    public static async Task<CommandResult> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        string? dotnetRoot = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        if (!File.Exists(executable))
            throw new BackendException($"Executable not found: {Path.GetFullPath(executable)}");
        using var process = new Process
        {
            StartInfo = CreateStartInfo(executable, arguments, dotnetRoot),
        };
        try
        {
            if (!process.Start())
                throw new BackendException($"Could not start {Path.GetFileName(executable)}.");
        }
        catch (Exception exception) when (exception is not BackendException)
        {
            throw new BackendException(
                $"Could not execute {Path.GetFileName(executable)}: {exception.Message}",
                exception);
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeoutSource = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutSource.Token);
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException) when (
            timeoutSource.IsCancellationRequested &&
            !cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            throw new BackendException(
                $"{Path.GetFileName(executable)} timed out after {timeout.TotalSeconds:F1} seconds.");
        }
        catch
        {
            TryKill(process);
            throw;
        }

        var standardOutput = await stdoutTask;
        var standardError = await stderrTask;
        if (process.ExitCode != 0)
            throw new BackendException(
                $"{Path.GetFileName(executable)} exited with code {process.ExitCode}: " +
                standardError.Trim());
        return new CommandResult(
            [executable, .. arguments],
            standardOutput,
            standardError);
    }

    public static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or
            Win32Exception or
            NotSupportedException)
        {
            // Cleanup callers also close a kill-on-close Job Object. This method
            // is deliberately best effort so an OS/process-handle race cannot
            // skip those stronger finally-path cleanup boundaries.
        }
    }
}

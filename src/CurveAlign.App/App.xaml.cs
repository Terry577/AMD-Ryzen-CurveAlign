// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using CurveAlign.App.Presentation;
using CurveAlign.App.Startup;
using CurveAlign.App.Views;
using CurveAlign.Core;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Deployment;
using CurveAlign.Infrastructure.Persistence;
using CurveAlign.Infrastructure.Smu;
using CurveAlign.Infrastructure.Topology;

namespace CurveAlign.App;

[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "WPF Application owns the process-lifetime mutex and disposes it in OnExit.")]
public partial class App : Application
{
    private static readonly HashSet<string> ScreenshotOptions =
        new(StringComparer.Ordinal)
        {
            "--screenshot",
            "--screenshot-compact",
            "--screenshot-detailed-min",
            "--screenshot-settings",
            "--screenshot-changelog",
            "--screenshot-confirmation",
            "--screenshot-about",
            "--screenshot-error",
            "--screenshot-information",
            "--screenshot-hardware-info",
            "--screenshot-result-application",
            "--screenshot-result-application-single-idle",
            "--screenshot-result-application-dual-idle",
            "--screenshot-result-application-single-light",
            "--screenshot-result-application-single-heavy-warming",
            "--screenshot-result-application-dual-heavy-steady",
            "--screenshot-result-application-single-heavy-stopped",
            "--screenshot-result-application-single-heavy-error",
            "--screenshot-result-application-single-heavy-verified-reset",
            "--screenshot-tuning-checkup",
            "--screenshot-tuning-checkup-narrow",
            "--screenshot-device-tuning-curves",
            "--screenshot-silicon-quality",
            "--screenshot-completion",
            "--screenshot-phrase",
            "--screenshot-sampling",
            "--screenshot-co-floor",
            "--screenshot-dual-ccd0",
            "--screenshot-dual-ccd1",
            "--screenshot-live",
            "--screenshot-suite",
        };

    private Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstanceMutex;
    private bool _interactiveMainWindowLifetimeEstablished;
    private bool _bootApplyMode;
    private bool _screenshotMode;
    private int _interactiveRestartStarted;

    protected override async void OnStartup(StartupEventArgs e)
    {
        var restartRequest = InteractiveRestart.Parse(e.Args);
        var bootApplyMode = e.Args.Contains(
            WindowsStartupTaskManager.ApplyArgument,
            StringComparer.Ordinal);
        var screenshotRequest = ParseScreenshotRequest(e.Args);
        _bootApplyMode = bootApplyMode;
        _screenshotMode = screenshotRequest.IsPresent;
        var screenshotIndex = screenshotRequest.OptionIndex;
        if (screenshotIndex < 0 && !bootApplyMode)
        {
            DispatcherUnhandledException += (_, args) =>
            {
                var shutdownAfterDialog =
                    !_interactiveMainWindowLifetimeEstablished;
                var language = System.Globalization.CultureInfo.CurrentUICulture.Name
                    .StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                    ? UiLanguage.ZhCn
                    : UiLanguage.English;
                var dialog = new NoticeWindow(
                    args.Exception.Message,
                    language == UiLanguage.ZhCn ? "错误" : "Error",
                    language,
                    NoticeKind.Error);
                if (MainWindow?.IsVisible == true)
                    dialog.Owner = MainWindow;
                _ = dialog.ShowDialog();
                args.Handled = true;
                if (shutdownAfterDialog)
                    Shutdown(1);
            };
        }
        base.OnStartup(e);
        if (!AreStartupModesCompatible(bootApplyMode, screenshotRequest))
        {
            Shutdown(2);
            return;
        }
        if (!restartRequest.IsValid)
        {
            Shutdown(2);
            return;
        }
        if (restartRequest.IsPresent &&
            !await InteractiveRestart.WaitForParentExitAsync(
                restartRequest.ParentProcessId!.Value,
                CancellationToken.None))
        {
            var language = System.Globalization.CultureInfo.CurrentUICulture.Name
                .StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                ? UiLanguage.ZhCn
                : UiLanguage.English;
            _ = new NoticeWindow(
                language == UiLanguage.ZhCn
                    ? "CurveAlign 自动重启超时。旧进程尚未完全退出，请关闭它后手动重新打开软件。"
                    : "CurveAlign could not finish restarting because the old process did not exit. Close it, then open CurveAlign manually.",
                language == UiLanguage.ZhCn ? "自动重启失败" : "Restart failed",
                language,
                NoticeKind.Error).ShowDialog();
            Shutdown(2);
            return;
        }
        if (screenshotRequest.IsPresent && !screenshotRequest.IsValid)
        {
            Shutdown(2);
            return;
        }
        if (!AcquireSingleInstance())
        {
            if (bootApplyMode)
            {
                await RecordBootFailureAsync(
                    new InvalidOperationException(
                        "Another CurveAlign instance prevented the Windows startup task."));
                Shutdown(3);
                return;
            }
            var language = System.Globalization.CultureInfo.CurrentUICulture.Name
                .StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                ? UiLanguage.ZhCn
                : UiLanguage.English;
            var localizer = new Presentation.Localizer(language);
            _ = new NoticeWindow(
                localizer["already_running"],
                ProductInfo.DisplayName,
                language,
                NoticeKind.Information).ShowDialog();
            Shutdown();
            return;
        }
        ComponentDeploymentResult components;
        try
        {
            if (!screenshotRequest.IsValid)
                CurveAlign.Infrastructure.Persistence.LocalPaths.Prepare();
            components = ComponentDeployment.Prepare(
                typeof(App).Assembly,
                AppContext.BaseDirectory,
                screenshotRequest.IsValid ? null : Path.Combine(CurveAlign.Infrastructure.Persistence.LocalPaths.Root, "components"));
            if (bootApplyMode && !components.IsEmbeddedBundle)
                throw new InvalidDataException("Boot application requires a verified component bundle.");
        }
        catch (Exception exception)
        {
            if (screenshotRequest.IsValid)
            {
                try
                {
                    await File.WriteAllTextAsync(
                        screenshotRequest.OutputPath + ".error.txt",
                        exception.ToString());
                }
                catch (Exception writeException) when (
                    writeException is IOException or
                    UnauthorizedAccessException)
                {
                    // Screenshot startup remains non-interactive even when its
                    // requested error path cannot be written.
                }
                Shutdown(2);
                return;
            }
            if (bootApplyMode)
            {
                await RecordBootFailureAsync(exception);
                Shutdown(2);
                return;
            }
            var language = System.Globalization.CultureInfo.CurrentUICulture.Name
                .StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                ? UiLanguage.ZhCn
                : UiLanguage.English;
            var message = language == UiLanguage.ZhCn
                ? $"内嵌组件初始化失败\n{exception.Message}"
                : $"Embedded component initialization failed\n{exception.Message}";
            _ = new NoticeWindow(
                message,
                ProductInfo.DisplayName,
                language,
                NoticeKind.Error).ShowDialog();
            Shutdown(2);
            return;
        }
        if (bootApplyMode)
        {
            var exitCode = await BootConfigurationRunner.RunAsync(
                AppContext.BaseDirectory,
                components.ComponentRoot,
                components.DotnetRoot,
                CancellationToken.None);
            Shutdown(exitCode);
            return;
        }
        if (screenshotRequest.IsValid && e.Args.Length > screenshotIndex + 2 &&
            e.Args[screenshotIndex + 2] is "en-US" or "zh-CN")
        {
            System.Globalization.CultureInfo.CurrentUICulture =
                System.Globalization.CultureInfo.GetCultureInfo(e.Args[screenshotIndex + 2]);
        }
        var window = new MainWindow(
            components.ComponentRoot,
            components.DotnetRoot,
            isScreenshotMode: screenshotRequest.IsValid);
        MainWindow = window;
        ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose;
        window.Show();
        _interactiveMainWindowLifetimeEstablished = true;
        if (screenshotRequest.IsValid)
        {
            var path = screenshotRequest.OutputPath!;
            try
            {
                await window.InitializationCompleted.WaitAsync(TimeSpan.FromSeconds(15));
                if (e.Args[screenshotIndex] == "--screenshot-suite")
                {
                    await SaveScreenshotSuiteAsync(window, path);
                    window.Close();
                    return;
                }
                if (e.Args[screenshotIndex] == "--screenshot-compact")
                {
                    window.SetDetailedView(false);
                }
                else if (e.Args[screenshotIndex] == "--screenshot-detailed-min")
                {
                    window.SetMinimumDetailedSizeForScreenshot();
                }
                await Task.Delay(500);
                Window screenshotWindow = window;
                if (e.Args[screenshotIndex] == "--screenshot-settings")
                    screenshotWindow = window.OpenSettingsForScreenshot(0);
                else if (e.Args[screenshotIndex] == "--screenshot-changelog")
                    screenshotWindow = window.OpenSettingsForScreenshot(2);
                else if (e.Args[screenshotIndex] == "--screenshot-about")
                    screenshotWindow = window.OpenSettingsForScreenshot(1);
                else if (e.Args[screenshotIndex] == "--screenshot-confirmation")
                    screenshotWindow = window.OpenConfirmationForScreenshot();
                else if (e.Args[screenshotIndex] == "--screenshot-hardware-info")
                    screenshotWindow = window.OpenHardwareInfoForScreenshot();
                else if (TryParseResultApplicationScreenshotFixture(
                             e.Args[screenshotIndex],
                             out var resultApplicationFixture))
                {
                    screenshotWindow = window.OpenResultApplicationForScreenshot(
                        resultApplicationFixture);
                }
                else if (e.Args[screenshotIndex] == "--screenshot-tuning-checkup")
                    screenshotWindow = window.OpenTuningCheckupForScreenshot();
                else if (e.Args[screenshotIndex] == "--screenshot-tuning-checkup-narrow")
                    screenshotWindow = window.OpenTuningCheckupForScreenshot(narrow: true);
                else if (e.Args[screenshotIndex] == "--screenshot-device-tuning-curves")
                    screenshotWindow = window.OpenDeviceTuningCurveForScreenshot();
                else if (e.Args[screenshotIndex] == "--screenshot-silicon-quality")
                    screenshotWindow = window.OpenSiliconQualityCurveForScreenshot();
                else if (e.Args[screenshotIndex] is
                         "--screenshot-error" or
                         "--screenshot-information" or
                         "--screenshot-completion" or
                         "--screenshot-phrase"
                         or
                         "--screenshot-sampling" or
                         "--screenshot-co-floor"
                         )
                    screenshotWindow = window.OpenDialogForScreenshot(e.Args[screenshotIndex]);
                else if (e.Args[screenshotIndex] == "--screenshot-dual-ccd0")
                    window.PrepareDualCcdForScreenshot(0);
                else if (e.Args[screenshotIndex] == "--screenshot-dual-ccd1")
                    window.PrepareDualCcdForScreenshot(1);
                else if (e.Args[screenshotIndex] == "--screenshot-live")
                    window.PrepareLiveStateForScreenshot();
                if (!ReferenceEquals(screenshotWindow, window))
                    await Task.Delay(300);
                if (ReferenceEquals(screenshotWindow, window))
                    SaveScreenshot(window, path);
                else
                    await CaptureAndCloseAsync(screenshotWindow, path);
                window.Close();
            }
            catch (Exception exception)
            {
                await File.WriteAllTextAsync(
                    path + ".error.txt",
                    exception.ToString());
                Shutdown(2);
            }
        }
    }

    internal static bool AreStartupModesCompatible(
        bool bootApplyMode,
        ScreenshotRequest screenshotRequest) =>
        !bootApplyMode || !screenshotRequest.IsPresent;

    internal void RestartInteractively()
    {
        if (!_interactiveMainWindowLifetimeEstablished ||
            _bootApplyMode ||
            _screenshotMode)
            throw new InvalidOperationException(
                "CurveAlign can restart only from its interactive main window.");
        if (Interlocked.CompareExchange(
                ref _interactiveRestartStarted,
                1,
                0) != 0)
        {
            throw new InvalidOperationException(
                "A CurveAlign restart is already in progress.");
        }

        try
        {
            var executablePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executablePath) ||
                !File.Exists(executablePath))
            {
                throw new FileNotFoundException(
                    "The running CurveAlign executable could not be started again.",
                    executablePath);
            }
            var startInfo = InteractiveRestart.BuildStartInfo(
                executablePath,
                Environment.ProcessId);
            using var process = Process.Start(startInfo);
            if (process is null)
                throw new InvalidOperationException(
                    "Windows did not start the replacement CurveAlign process.");
            Shutdown();
        }
        catch
        {
            Interlocked.Exchange(ref _interactiveRestartStarted, 0);
            throw;
        }
    }

    internal static ScreenshotRequest ParseScreenshotRequest(
        IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var optionIndex = -1;
        string? outputPath = null;
        for (var index = 0; index < arguments.Count; index++)
        {
            if (!ScreenshotOptions.Contains(arguments[index]))
                continue;
            if (optionIndex >= 0)
                return new ScreenshotRequest(optionIndex, null);

            optionIndex = index;
            if (index + 1 >= arguments.Count)
                return new ScreenshotRequest(index, null);

            var candidate = arguments[index + 1];
            if (string.IsNullOrWhiteSpace(candidate) ||
                candidate.StartsWith("--", StringComparison.Ordinal))
            {
                return new ScreenshotRequest(index, null);
            }

            try
            {
                outputPath = Path.GetFullPath(candidate);
            }
            catch (Exception exception) when (
                exception is ArgumentException or
                IOException or
                NotSupportedException)
            {
                return new ScreenshotRequest(index, null);
            }
        }

        return new ScreenshotRequest(optionIndex, outputPath);
    }

    internal static bool TryParseResultApplicationScreenshotFixture(
        string option,
        out ResultApplicationScreenshotFixture fixture)
    {
        fixture = option switch
        {
            "--screenshot-result-application" =>
                ResultApplicationScreenshotFixture.Default,
            "--screenshot-result-application-single-idle" => new(
                ResultApplicationScreenshotTopology.SingleCcd9800X3D,
                ResultApplicationScreenshotState.Idle),
            "--screenshot-result-application-dual-idle" => new(
                ResultApplicationScreenshotTopology.DualCcd9950X,
                ResultApplicationScreenshotState.Idle),
            "--screenshot-result-application-single-light" => new(
                ResultApplicationScreenshotTopology.SingleCcd9800X3D,
                ResultApplicationScreenshotState.LightRunning),
            "--screenshot-result-application-single-heavy-warming" => new(
                ResultApplicationScreenshotTopology.SingleCcd9800X3D,
                ResultApplicationScreenshotState.HeavyWarming),
            "--screenshot-result-application-dual-heavy-steady" => new(
                ResultApplicationScreenshotTopology.DualCcd9950X,
                ResultApplicationScreenshotState.HeavySteady),
            "--screenshot-result-application-single-heavy-stopped" => new(
                ResultApplicationScreenshotTopology.SingleCcd9800X3D,
                ResultApplicationScreenshotState.HeavyStopped),
            "--screenshot-result-application-single-heavy-error" => new(
                ResultApplicationScreenshotTopology.SingleCcd9800X3D,
                ResultApplicationScreenshotState.HeavyError),
            "--screenshot-result-application-single-heavy-verified-reset" => new(
                ResultApplicationScreenshotTopology.SingleCcd9800X3D,
                ResultApplicationScreenshotState.HeavyVerifiedReset),
            _ => default,
        };
        return option is
            "--screenshot-result-application" or
            "--screenshot-result-application-single-idle" or
            "--screenshot-result-application-dual-idle" or
            "--screenshot-result-application-single-light"
            or "--screenshot-result-application-single-heavy-warming"
            or "--screenshot-result-application-dual-heavy-steady"
            or "--screenshot-result-application-single-heavy-stopped"
            or "--screenshot-result-application-single-heavy-error"
            or "--screenshot-result-application-single-heavy-verified-reset"
            ;
    }

    internal readonly record struct ScreenshotRequest(
        int OptionIndex,
        string? OutputPath)
    {
        public bool IsPresent => OptionIndex >= 0;
        public bool IsValid => IsPresent && OutputPath is not null;
    }

    private static async Task RecordBootFailureAsync(Exception exception)
    {
        try
        {
            await BootConfigurationRunner.WriteBootstrapFailureAsync(
                AppContext.BaseDirectory,
                exception);
        }
        catch (Exception auditException) when (
            auditException is IOException or UnauthorizedAccessException)
        {
            // A Windows startup task has no interactive error surface.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_ownsSingleInstanceMutex)
        {
            try
            {
                _singleInstanceMutex?.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }
        }
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private bool AcquireSingleInstance()
    {
        try
        {
            _singleInstanceMutex = new Mutex(
                initiallyOwned: true,
                @"Global\CurveAlign-AMD-Ryzen-CurveAlign-ARCA",
                out var createdNew);
            _ownsSingleInstanceMutex = createdNew;
            return createdNew;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task SaveScreenshotSuiteAsync(
        MainWindow mainWindow,
        string directory)
    {
        Directory.CreateDirectory(directory);
        mainWindow.SetDetailedView(false);
        SaveScreenshot(mainWindow, Path.Combine(directory, "main.png"));
        SaveScreenshot(mainWindow, Path.Combine(directory, "main-compact.png"));
        mainWindow.SetMinimumDetailedSizeForScreenshot();
        SaveScreenshot(mainWindow, Path.Combine(directory, "main-detailed-min.png"));
        mainWindow.SetDetailedView(true);
        SaveScreenshot(mainWindow, Path.Combine(directory, "main-detailed.png"));
        mainWindow.PrepareLiveStateForScreenshot();
        SaveScreenshot(mainWindow, Path.Combine(directory, "main-live.png"));
        mainWindow.PrepareCompletedStateForScreenshot();
        SaveScreenshot(mainWindow, Path.Combine(directory, "main-completed.png"));
        var windows = new (string Name, Func<Window> Open)[]
        {
            ("settings-general.png", () => mainWindow.OpenSettingsForScreenshot(0)),
            ("settings-about.png", () => mainWindow.OpenSettingsForScreenshot(1)),
            ("settings-changelog.png", () => mainWindow.OpenSettingsForScreenshot(2)),
            ("settings-history.png", () => mainWindow.OpenSettingsForScreenshot(3)),
            ("settings-backup.png", () => mainWindow.OpenSettingsForScreenshot(4)),
            ("confirmation.png", mainWindow.OpenConfirmationForScreenshot),
            ("hardware-info.png", mainWindow.OpenHardwareInfoForScreenshot),
            ("result-application.png", mainWindow.OpenResultApplicationForScreenshot),
            ("tuning-checkup.png", () =>
                mainWindow.OpenTuningCheckupForScreenshot()),
            ("tuning-checkup-narrow.png", () =>
                mainWindow.OpenTuningCheckupForScreenshot(narrow: true)),
            ("device-tuning-curves.png", mainWindow.OpenDeviceTuningCurveForScreenshot),
            ("silicon-quality-curves.png", mainWindow.OpenSiliconQualityCurveForScreenshot),
            ("error.png", () => mainWindow.OpenDialogForScreenshot("--screenshot-error")),
            ("information.png", () => mainWindow.OpenDialogForScreenshot("--screenshot-information")),
            ("completion.png", () => mainWindow.OpenDialogForScreenshot("--screenshot-completion")),
            ("phrase.png", () => mainWindow.OpenDialogForScreenshot("--screenshot-phrase")),
            ("sampling.png", () => mainWindow.OpenDialogForScreenshot("--screenshot-sampling")),
            ("co-floor.png", () => mainWindow.OpenDialogForScreenshot("--screenshot-co-floor")),
        };
        foreach (var item in windows)
        {
            var window = item.Open();
            await Task.Delay(250);
            if (window is SettingsWindow settings && item.Name == "settings-about.png")
            {
                string[] names = ["license", "notices", "source"];
                for (var i = 0; i < names.Length; i++)
                {
                    var document = settings.CreateLicenseWindow(i);
                    document.Show();
                    await Task.Delay(250);
                    await CaptureAndCloseAsync(document, Path.Combine(directory, names[i] + ".png"));
                }
            }
            await CaptureAndCloseAsync(window, Path.Combine(directory, item.Name));
        }
    }

    private static async Task CaptureAndCloseAsync(Window window, string path)
    {
        // Checkup cancels the first Closing event while its session drains.
        // Wait for the actual close before opening another fixture.
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        try
        {
            SaveScreenshot(window, path);
        }
        finally
        {
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }
    }

    private static void SaveScreenshot(Window window, string path)
    {
        window.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(window);
        var width = Math.Max(1, (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX));
        var height = Math.Max(1, (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(
            width,
            height,
            dpi.PixelsPerInchX,
            dpi.PixelsPerInchY,
            PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var drawing = background.RenderOpen())
            drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
        bitmap.Render(background);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}

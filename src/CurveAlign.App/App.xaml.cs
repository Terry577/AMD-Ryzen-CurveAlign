using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using System.Diagnostics.CodeAnalysis;
using CurveAlign.App.Startup;
using CurveAlign.App.Views;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Deployment;

namespace CurveAlign.App;

[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "WPF Application owns the process-lifetime mutex and disposes it in OnExit.")]
public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstanceMutex;

    protected override async void OnStartup(StartupEventArgs e)
    {
        var bootApplyMode = e.Args.Contains(
            WindowsStartupTaskManager.ApplyArgument,
            StringComparer.Ordinal);
        var screenshotOptions = new[]
        {
            "--screenshot",
            "--screenshot-compact",
            "--screenshot-settings",
            "--screenshot-changelog",
            "--screenshot-confirmation",
            "--screenshot-about",
            "--screenshot-error",
            "--screenshot-information",
            "--screenshot-hardware-info",
            "--screenshot-result-application",
            "--screenshot-completion",
            "--screenshot-phrase",
            "--screenshot-sampling",
            "--screenshot-co-floor",
            "--screenshot-dual-ccd0",
            "--screenshot-dual-ccd1",
            "--screenshot-live",
            "--screenshot-suite",
        };
        var screenshotIndex = Array.FindIndex(
            e.Args,
            argument => screenshotOptions.Contains(argument, StringComparer.Ordinal));
        if (screenshotIndex < 0 && !bootApplyMode)
        {
            DispatcherUnhandledException += (_, args) =>
            {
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
            };
        }
        base.OnStartup(e);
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
                "CurveAlign",
                language,
                NoticeKind.Information).ShowDialog();
            Shutdown();
            return;
        }
        ComponentDeploymentResult components;
        try
        {
            components = ComponentDeployment.Prepare(
                typeof(App).Assembly,
                AppContext.BaseDirectory);
        }
        catch (Exception exception)
        {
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
                "CurveAlign",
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
        var window = new MainWindow(components.ComponentRoot, components.DotnetRoot);
        MainWindow = window;
        window.Show();
        if (screenshotIndex >= 0 && screenshotIndex + 1 < e.Args.Length)
        {
            var path = Path.GetFullPath(e.Args[screenshotIndex + 1]);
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
                    window.Width = 1256;
                    window.Height = 656;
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
                else if (e.Args[screenshotIndex] == "--screenshot-result-application")
                    screenshotWindow = window.OpenResultApplicationForScreenshot();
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
                SaveScreenshot(screenshotWindow, path);
                if (!ReferenceEquals(screenshotWindow, window))
                    screenshotWindow.Close();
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
        SaveScreenshot(mainWindow, Path.Combine(directory, "main.png"));
        mainWindow.PrepareLiveStateForScreenshot();
        SaveScreenshot(mainWindow, Path.Combine(directory, "main-live.png"));
        mainWindow.PrepareCompletedStateForScreenshot();
        SaveScreenshot(mainWindow, Path.Combine(directory, "main-completed.png"));
        var windows = new (string Name, Func<Window> Open)[]
        {
            ("settings-general.png", () => mainWindow.OpenSettingsForScreenshot(0)),
            ("settings-about.png", () => mainWindow.OpenSettingsForScreenshot(1)),
            ("settings-changelog.png", () => mainWindow.OpenSettingsForScreenshot(2)),
            ("confirmation.png", mainWindow.OpenConfirmationForScreenshot),
            ("hardware-info.png", mainWindow.OpenHardwareInfoForScreenshot),
            ("result-application.png", mainWindow.OpenResultApplicationForScreenshot),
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
            SaveScreenshot(window, Path.Combine(directory, item.Name));
            window.Close();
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

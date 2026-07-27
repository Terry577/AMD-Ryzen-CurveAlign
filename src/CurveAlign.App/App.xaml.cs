using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using CurveAlign.App.Views;

namespace CurveAlign.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        var screenshotOptions = new[]
        {
            "--screenshot",
            "--screenshot-settings",
            "--screenshot-changelog",
        };
        var screenshotIndex = Array.FindIndex(
            e.Args,
            argument => screenshotOptions.Contains(argument, StringComparer.Ordinal));
        if (screenshotIndex < 0)
        {
            DispatcherUnhandledException += (_, args) =>
            {
                MessageBox.Show(
                    args.Exception.Message,
                    "CurveAlign",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                args.Handled = true;
            };
        }
        base.OnStartup(e);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        if (screenshotIndex >= 0 && screenshotIndex + 1 < e.Args.Length)
        {
            var path = Path.GetFullPath(e.Args[screenshotIndex + 1]);
            try
            {
                await window.InitializationCompleted.WaitAsync(TimeSpan.FromSeconds(15));
                await Task.Delay(500);
                Window screenshotWindow = window;
                if (e.Args[screenshotIndex] == "--screenshot-settings")
                    screenshotWindow = window.OpenSettingsForScreenshot(0);
                else if (e.Args[screenshotIndex] == "--screenshot-changelog")
                    screenshotWindow = window.OpenSettingsForScreenshot(2);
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

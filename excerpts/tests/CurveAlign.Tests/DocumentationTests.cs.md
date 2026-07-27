# `tests/CurveAlign.Tests/DocumentationTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void DesktopUiUsesNativePerMonitorDpiLayout()
    {
        var root = RepositoryRoot();
        var appRoot = Path.Combine(root, "src", "CurveAlign.App");
        var mainWindow = File.ReadAllText(Path.Combine(appRoot, "Views", "MainWindow.xaml"));
        var application = File.ReadAllText(Path.Combine(appRoot, "App.xaml"));
        var manifest = File.ReadAllText(Path.Combine(appRoot, "app.manifest"));

        Assert.DoesNotContain("<Viewbox", mainWindow, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ResizeMode=\"CanMinimize\"", mainWindow, StringComparison.Ordinal);
        Assert.Contains("ResultCellText", mainWindow, StringComparison.Ordinal);
        Assert.Contains("UseLayoutRounding", application, StringComparison.Ordinal);
        Assert.Contains("TextHintingMode", application, StringComparison.Ordinal);
        Assert.Contains("PerMonitorV2", manifest, StringComparison.Ordinal);
    }

    public void DesktopUiUsesCompactContentSafeSizing()
    {
        var root = RepositoryRoot();
        var viewsRoot = Path.Combine(root, "src", "CurveAlign.App", "Views");
        var dialogNames = new[]
        {
            "NoticeWindow.xaml",
            "ConfirmationWindow.xaml",
            "PhraseConfirmationWindow.xaml",
            "CustomSamplingWindow.xaml",
            "CustomCoFloorWindow.xaml",
        };
        foreach (var name in dialogNames)
        {
            var xaml = File.ReadAllText(Path.Combine(viewsRoot, name));
            Assert.Contains("SizeToContent=\"Height\"", xaml, StringComparison.Ordinal);
            Assert.DoesNotContain("LineHeight=", xaml, StringComparison.Ordinal);
        }

        var mainWindow = File.ReadAllText(Path.Combine(viewsRoot, "MainWindow.xaml"));
        var settingsWindow = File.ReadAllText(Path.Combine(viewsRoot, "SettingsWindow.xaml"));
        Assert.Contains("Width=\"1340\"", mainWindow, StringComparison.Ordinal);
        Assert.Contains("Height=\"830\"", mainWindow, StringComparison.Ordinal);
        Assert.Contains("Width=\"700\"", settingsWindow, StringComparison.Ordinal);
        Assert.Contains("Height=\"620\"", settingsWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("LineHeight=", mainWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("LineHeight=", settingsWindow, StringComparison.Ordinal);
    }
```

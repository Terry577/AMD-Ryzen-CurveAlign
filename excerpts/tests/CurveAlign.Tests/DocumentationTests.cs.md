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
        Assert.Contains("CCD0", mainWindow, StringComparison.Ordinal);
        Assert.Contains("CCD1", mainWindow, StringComparison.Ordinal);
        Assert.Contains("<RadioButton Content=\"CCD0\"", mainWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("<ToggleButton Content=\"CCD0\"", mainWindow, StringComparison.Ordinal);
        Assert.Contains("VisibleCoreRows", mainWindow, StringComparison.Ordinal);
        Assert.Contains("UseLayoutRounding", application, StringComparison.Ordinal);
        Assert.Contains("TextHintingMode", application, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"PART_Track\"", application, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"PART_Indicator\"", application, StringComparison.Ordinal);
        Assert.Contains("PerMonitorV2", manifest, StringComparison.Ordinal);
    }
```

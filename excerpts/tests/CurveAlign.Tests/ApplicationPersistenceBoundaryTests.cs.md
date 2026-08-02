# `tests/CurveAlign.Tests/ApplicationPersistenceBoundaryTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void StartupFmaxChoiceIsIndependentFromTheCurrentCloudEditor()
    {
        var xaml = File.ReadAllText(Path.Combine(
            RepositoryRoot(),
            "src",
            "CurveAlign.App",
            "Views",
            "ResultApplicationWindow.xaml"));
        var section = Section(
            xaml,
            "Content=\"{Binding L[application_startup_fmax]}\"",
            "<TextBlock Grid.Row=\"2\"");

        Assert.Contains("ApplyAtStartup", section, StringComparison.Ordinal);
        Assert.Contains("FmaxAvailable", section, StringComparison.Ordinal);
        Assert.DoesNotContain("CanApplyFmax", section, StringComparison.Ordinal);
    }
```

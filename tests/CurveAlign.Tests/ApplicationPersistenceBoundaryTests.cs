namespace CurveAlign.Tests;

public sealed class ApplicationPersistenceBoundaryTests
{
    [Fact]
    public void InteractiveCoApplyPersistsOnlyTheVerifiedAppliedOffsets()
    {
        var source = MainViewModelSource();
        var method = Section(
            source,
            "internal async Task<bool> ApplyHardwareOffsetsAsync(",
            "internal async Task<bool> ApplyHardwareFmaxAsync(");

        Assert.DoesNotContain(
            "ActivateAndCacheConfigurationAsync",
            method,
            StringComparison.Ordinal);
        Assert.Equal(
            1,
            Occurrences(method, "SaveLastAppliedOffsetsAsync("));

        var confirmation = RequiredIndex(method, "ConfirmAsync(");
        var apply = RequiredIndex(
            method,
            "result = await HardwareConfigurationApplier.ApplyAsync(");
        var applyFailure = RequiredIndex(
            method,
            "catch (Exception exception)",
            apply);
        var save = RequiredIndex(
            method,
            "await SaveLastAppliedOffsetsAsync(");

        Assert.True(confirmation < apply);
        Assert.Contains(
            "return false;",
            method[confirmation..apply],
            StringComparison.Ordinal);
        Assert.True(apply < applyFailure);
        Assert.True(applyFailure < save);
        Assert.Contains(
            "throw;",
            method[applyFailure..save],
            StringComparison.Ordinal);
        Assert.Matches(
            @"SaveLastAppliedOffsetsAsync\(\s*configuration,\s*" +
            @"result\.AppliedOffsets,\s*cancellationToken\)",
            method);
    }

    [Fact]
    public void StartupToggleRequiresTheLastAppliedSnapshotInsteadOfEditorState()
    {
        var source = MainViewModelSource();
        var method = Section(
            source,
            "internal async Task<WindowsStartupTaskStatus> " +
            "SetApplicationStartupEnabledAsync(",
            "private async Task<WindowsStartupTaskStatus> " +
            "ConfigureApplicationStartupAsync(");
        var signature = method[..RequiredIndex(method, "{")];

        Assert.DoesNotContain(
            "AppliedConfiguration",
            signature,
            StringComparison.Ordinal);
        Assert.Contains(
            "RequireLastAppliedApplicationConfigAsync(cancellationToken)",
            method,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "ActivateAndCacheConfigurationAsync",
            method,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "LoadActiveApplicationConfigAsync",
            method,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "_applicationConfigStore",
            method,
            StringComparison.Ordinal);
    }

    [Fact]
    public void BootRunnerConsumesOnlyTheLocalLastAppliedCache()
    {
        var source = File.ReadAllText(Path.Combine(
            RepositoryRoot(),
            "src",
            "CurveAlign.App",
            "Startup",
            "BootConfigurationRunner.cs"));

        Assert.Contains(
            "LastAppliedConfigurationStore",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "last-applied.cache",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "ApplicationConfigStore",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "DeviceConfigurationClient",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "CurveAlign.Infrastructure.Cloud",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "DeviceConfigurationValidator",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "LoadCloudAsync",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "\"active.cache\"",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain("HttpClient", source, StringComparison.Ordinal);
    }

    [Fact]
    public void FetchingTheCloudActiveConfigurationDoesNotWriteLastAppliedState()
    {
        var source = MainViewModelSource();
        var method = Section(
            source,
            "internal async Task<AppliedConfiguration?> " +
            "LoadActiveApplicationConfigAsync(",
            "internal async Task RenameCloudApplicationConfigAsync(");

        Assert.Contains(
            "_deviceConfigurationClient.GetActiveAsync(",
            method,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "_lastAppliedConfigurationStore",
            method,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "LastAppliedConfigurationStore",
            method,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "SaveLastApplied",
            method,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "last-applied.cache",
            method,
            StringComparison.Ordinal);
    }

    [Fact]
    public void DeletingACloudConfigurationCannotDeleteOrApplyLocalHardwareState()
    {
        var source = MainViewModelSource();
        var method = Section(
            source,
            "internal async Task DeleteCloudApplicationConfigAsync(",
            "private async Task<AppliedConfiguration> " +
            "ActivateAndCacheConfigurationAsync(");

        Assert.Contains(
            "_deviceConfigurationClient.DeleteAsync(",
            method,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "_lastAppliedConfigurationStore",
            method,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "SaveLastApplied",
            method,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "HardwareConfigurationApplier",
            method,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "ApplyHardware",
            method,
            StringComparison.Ordinal);

        var xaml = File.ReadAllText(Path.Combine(
            RepositoryRoot(),
            "src",
            "CurveAlign.App",
            "Views",
            "ResultApplicationWindow.xaml"));
        Assert.Contains("DeleteCloudCommand", xaml, StringComparison.Ordinal);
        Assert.Matches(
            @"L\[application_delete_cloud_config\][\s\S]{0,180}DangerButton",
            xaml);
    }

    [Fact]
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

    [Fact]
    public void ScreenshotModeCannotQueryTheProductionFmaxService()
    {
        var source = MainViewModelSource();
        var method = Section(
            source,
            "private async Task ResolveStartupFmaxAsync(",
            "private void SetDetectedFmax(");

        Assert.Contains(
            "AllowsProductionNetworkSideEffects(IsScreenshotMode)",
            method,
            StringComparison.Ordinal);
        Assert.True(
            method.IndexOf(
                "AllowsProductionNetworkSideEffects(IsScreenshotMode)",
                StringComparison.Ordinal) <
            method.IndexOf(
                "_standardFmaxClient.ResolveAsync(",
                StringComparison.Ordinal));
    }

    private static string MainViewModelSource() => File.ReadAllText(Path.Combine(
        RepositoryRoot(),
        "src",
        "CurveAlign.App",
        "Presentation",
        "MainViewModel.cs"));

    private static string Section(
        string source,
        string startMarker,
        string endMarker)
    {
        var start = RequiredIndex(source, startMarker);
        var end = RequiredIndex(source, endMarker, start + startMarker.Length);
        return source[start..end];
    }

    private static int RequiredIndex(
        string source,
        string value,
        int startIndex = 0)
    {
        var index = source.IndexOf(value, startIndex, StringComparison.Ordinal);
        Assert.True(index >= 0, $"Expected source marker was not found: {value}");
        return index;
    }

    private static int Occurrences(string source, string value)
    {
        var count = 0;
        var start = 0;
        while ((start = source.IndexOf(value, start, StringComparison.Ordinal)) >= 0)
        {
            count++;
            start += value.Length;
        }
        return count;
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null &&
               !File.Exists(Path.Combine(directory.FullName, "Directory.Build.props")))
        {
            directory = directory.Parent;
        }
        return directory?.FullName ??
               throw new DirectoryNotFoundException(
                   "Could not locate the CurveAlign repository root.");
    }
}

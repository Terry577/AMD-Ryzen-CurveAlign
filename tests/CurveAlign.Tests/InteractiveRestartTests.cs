using CurveAlign.App.Presentation;
using CurveAlign.App.Startup;
using CurveAlign.Core.Domain;

namespace CurveAlign.Tests;

public sealed class InteractiveRestartTests
{
    [Fact]
    public void LanguageRestartUsesTheEffectiveLanguageAndSkipsScreenshots()
    {
        Assert.True(InteractiveRestart.IsLanguageRestartRequired(
            UiLanguage.ZhCn,
            UiLanguage.English,
            isScreenshotMode: false));
        Assert.False(InteractiveRestart.IsLanguageRestartRequired(
            UiLanguage.English,
            UiLanguage.English,
            isScreenshotMode: false));
        Assert.False(InteractiveRestart.IsLanguageRestartRequired(
            UiLanguage.ZhCn,
            UiLanguage.English,
            isScreenshotMode: true));

        var systemLanguage = new Localizer(UiLanguage.System).Language;
        Assert.False(InteractiveRestart.IsLanguageRestartRequired(
            UiLanguage.System,
            systemLanguage,
            isScreenshotMode: false));
    }

    [Fact]
    public void RestartHandoffAcceptsOnlyTheDedicatedPidPair()
    {
        var valid = InteractiveRestart.Parse(
            [InteractiveRestart.ParentProcessArgument, "1234"]);
        var missingPid = InteractiveRestart.Parse(
            [InteractiveRestart.ParentProcessArgument]);
        var invalidPid = InteractiveRestart.Parse(
            [InteractiveRestart.ParentProcessArgument, "0"]);
        var bootConflict = InteractiveRestart.Parse(
            [
                InteractiveRestart.ParentProcessArgument,
                "1234",
                WindowsStartupTaskManager.ApplyArgument,
            ]);
        var screenshotConflict = InteractiveRestart.Parse(
            [InteractiveRestart.ParentProcessArgument, "1234", "--screenshot"]);

        Assert.True(valid.IsPresent);
        Assert.True(valid.IsValid);
        Assert.Equal(1234, valid.ParentProcessId);
        Assert.True(missingPid.IsPresent);
        Assert.False(missingPid.IsValid);
        Assert.False(invalidPid.IsValid);
        Assert.False(bootConflict.IsValid);
        Assert.False(screenshotConflict.IsValid);
        Assert.True(InteractiveRestart.Parse([]).IsValid);
        Assert.False(InteractiveRestart.Parse([]).IsPresent);
    }

    [Fact]
    public void RestartLaunchesOnlyTheCurrentExecutableWithParentHandoff()
    {
        var executable = Path.Combine(
            Path.GetPathRoot(Environment.SystemDirectory)!,
            "Curve Align 中文",
            "CurveAlign.exe");

        var startInfo = InteractiveRestart.BuildStartInfo(executable, 4321);

        Assert.Equal(Path.GetFullPath(executable), startInfo.FileName);
        Assert.Equal(
            Path.GetDirectoryName(Path.GetFullPath(executable)),
            startInfo.WorkingDirectory);
        Assert.False(startInfo.UseShellExecute);
        Assert.Equal(
            [InteractiveRestart.ParentProcessArgument, "4321"],
            startInfo.ArgumentList);
        Assert.DoesNotContain(
            WindowsStartupTaskManager.ApplyArgument,
            startInfo.ArgumentList);
        Assert.DoesNotContain("--screenshot", startInfo.ArgumentList);
    }

    [Fact]
    public async Task RestartHandoffRejectsWaitingForTheCurrentProcess()
    {
        Assert.False(await InteractiveRestart.WaitForParentExitAsync(
            Environment.ProcessId,
            CancellationToken.None));
    }
}

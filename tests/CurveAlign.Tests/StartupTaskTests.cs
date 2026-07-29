using CurveAlign.App.Startup;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Persistence;
using CurveAlign.Infrastructure.Topology;

namespace CurveAlign.Tests;

public sealed class StartupTaskTests
{
    [Fact]
    public void StartupTaskRunsAtWindowsBootAsSystemWithoutOpeningTheUi()
    {
        var executable = Path.Combine(
            Path.GetPathRoot(Environment.SystemDirectory)!,
            "Curve Align",
            "CurveAlign.exe");

        var arguments = WindowsStartupTaskManager.BuildCreateArguments(executable);

        Assert.Contains("/SC", arguments);
        Assert.Contains("ONSTART", arguments);
        Assert.DoesNotContain("ONLOGON", arguments);
        Assert.Contains("/RU", arguments);
        Assert.Contains("SYSTEM", arguments);
        Assert.Contains("/RL", arguments);
        Assert.Contains("HIGHEST", arguments);
        Assert.Contains("/DELAY", arguments);
        Assert.Contains(WindowsStartupTaskManager.StartupDelay, arguments);
        Assert.Contains(
            $"\"{Path.GetFullPath(executable)}\" " +
            WindowsStartupTaskManager.ApplyArgument,
            arguments);
    }

    [Fact]
    public void StartupTaskStatusValidatesTheActualExecutableAndBootPolicy()
    {
        var executable = Path.Combine(
            Path.GetPathRoot(Environment.SystemDirectory)!,
            "Curve Align",
            "CurveAlign.exe");
        var xml = TaskXml(executable);

        var status = WindowsStartupTaskManager.ParseTaskXml(xml, executable);
        var defaultEnabledStatus = WindowsStartupTaskManager.ParseTaskXml(
            xml.Replace(
                "<Enabled>true</Enabled>",
                "",
                StringComparison.Ordinal),
            executable);
        var movedStatus = WindowsStartupTaskManager.ParseTaskXml(
            xml,
            Path.Combine(
                Path.GetPathRoot(Environment.SystemDirectory)!,
                "Curve Align New",
                "CurveAlign.exe"));

        Assert.True(status.Exists);
        Assert.True(status.Enabled);
        Assert.True(status.IsOperational);
        Assert.True(defaultEnabledStatus.IsOperational);
        Assert.False(movedStatus.IsOperational);
        Assert.Contains(
            "another executable",
            movedStatus.Detail,
            StringComparison.Ordinal);
    }

    [Fact]
    public void SavedConfigurationCompatibilityIncludesWindowsAndCcdBinding()
    {
        var system = new SystemSnapshot(
            true,
            true,
            true,
            "X64",
            "AuthenticAMD",
            "AMD Ryzen test",
            true,
            true);
        var topology = new WindowsTopologySnapshot(
            [4],
            [
                new PhysicalCoreInfo(
                    0,
                    [
                        new LogicalProcessorLocation(0, 0, 0),
                        new LogicalProcessorLocation(2, 0, 2),
                    ],
                    0,
                    true),
                new PhysicalCoreInfo(
                    1,
                    [
                        new LogicalProcessorLocation(1, 0, 1),
                        new LogicalProcessorLocation(3, 0, 3),
                    ],
                    0,
                    true),
            ]);
        var ccdTopology = CoreCcdTopology.ForSingleCcd(topology.ToCoreTopology());
        var configuration = new AppliedConfiguration
        {
            EnvironmentId = WindowsSystemProbe.ComputeEnvironmentIdentity(system, topology),
            CpuManufacturer = system.CpuVendor,
            CpuModel = system.CpuModel,
            PhysicalCoreCount = 2,
            LogicalProcessorCount = 4,
            CcdCount = 1,
            CoreToCcd = new Dictionary<int, int> { [0] = 0, [1] = 0 },
            Offsets = new Dictionary<int, int> { [0] = -5, [1] = -7 },
        };

        ApplicationConfigurationCompatibility.Validate(
            configuration,
            system,
            topology,
            ccdTopology);
        var incompatible = configuration with
        {
            CcdCount = 2,
            CoreToCcd = new Dictionary<int, int> { [0] = 0, [1] = 1 },
        };
        Assert.Throws<InvalidDataException>(() =>
            ApplicationConfigurationCompatibility.Validate(
                incompatible,
                system,
                topology,
                ccdTopology));
    }

    private static string TaskXml(string executablePath)
    {
        var escapedPath =
            System.Security.SecurityElement.Escape(Path.GetFullPath(executablePath));
        return $$"""
                 <?xml version="1.0" encoding="UTF-16"?>
                 <Task version="1.4"
                       xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                   <Triggers>
                     <BootTrigger>
                       <Enabled>true</Enabled>
                       <Delay>PT30S</Delay>
                     </BootTrigger>
                   </Triggers>
                   <Principals>
                     <Principal id="Author">
                       <UserId>S-1-5-18</UserId>
                       <RunLevel>HighestAvailable</RunLevel>
                     </Principal>
                   </Principals>
                   <Settings>
                     <Enabled>true</Enabled>
                   </Settings>
                   <Actions Context="Author">
                     <Exec>
                       <Command>{{escapedPath}}</Command>
                       <Arguments>{{WindowsStartupTaskManager.ApplyArgument}}</Arguments>
                     </Exec>
                   </Actions>
                 </Task>
                 """;
    }
}

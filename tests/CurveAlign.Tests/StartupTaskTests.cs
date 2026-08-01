using CurveAlign.App.Startup;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Persistence;
using CurveAlign.Infrastructure.Smu;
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

        var document = System.Xml.Linq.XDocument.Parse(
            WindowsStartupTaskManager.BuildTaskXml(executable));
        System.Xml.Linq.XNamespace ns =
            "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var root = Assert.IsType<System.Xml.Linq.XElement>(document.Root);
        var trigger = Assert.Single(
            root.Element(ns + "Triggers")!.Elements(ns + "BootTrigger"));
        var principal = Assert.Single(
            root.Element(ns + "Principals")!.Elements(ns + "Principal"));
        var settings = root.Element(ns + "Settings")!;
        var action = Assert.Single(
            root.Element(ns + "Actions")!.Elements(ns + "Exec"));

        Assert.Equal("PT30S", trigger.Element(ns + "Delay")?.Value);
        Assert.Equal("true", trigger.Element(ns + "Enabled")?.Value);
        Assert.Equal("S-1-5-18", principal.Element(ns + "UserId")?.Value);
        Assert.Equal("ServiceAccount", principal.Element(ns + "LogonType")?.Value);
        Assert.Equal("HighestAvailable", principal.Element(ns + "RunLevel")?.Value);
        Assert.Equal("true", settings.Element(ns + "StartWhenAvailable")?.Value);
        Assert.Equal("false", settings.Element(ns + "RunOnlyIfNetworkAvailable")?.Value);
        Assert.Equal("false", settings.Element(ns + "DisallowStartIfOnBatteries")?.Value);
        Assert.Equal("false", settings.Element(ns + "StopIfGoingOnBatteries")?.Value);
        Assert.Equal("IgnoreNew", settings.Element(ns + "MultipleInstancesPolicy")?.Value);
        Assert.Equal("PT1M", settings.Element(ns + "RestartOnFailure")?.Element(ns + "Interval")?.Value);
        Assert.Equal("3", settings.Element(ns + "RestartOnFailure")?.Element(ns + "Count")?.Value);
        Assert.Equal(Path.GetFullPath(executable), action.Element(ns + "Command")?.Value);
        Assert.Equal(
            WindowsStartupTaskManager.ApplyArgument,
            action.Element(ns + "Arguments")?.Value);
        Assert.Equal(
            Path.GetDirectoryName(Path.GetFullPath(executable)),
            action.Element(ns + "WorkingDirectory")?.Value);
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
        var normalizedStatus = WindowsStartupTaskManager.ParseTaskXml(
            xml.Replace(
                "<LogonType>ServiceAccount</LogonType>",
                "",
                StringComparison.Ordinal),
            executable);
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
        var wrongTriggerStatus = WindowsStartupTaskManager.ParseTaskXml(
            xml.Replace("BootTrigger", "LogonTrigger", StringComparison.Ordinal),
            executable);
        var wrongPrincipalStatus = WindowsStartupTaskManager.ParseTaskXml(
            xml.Replace(
                "<Actions Context=\"Author\">",
                "<Actions Context=\"AnotherPrincipal\">",
                StringComparison.Ordinal),
            executable);
        var networkGatedStatus = WindowsStartupTaskManager.ParseTaskXml(
            xml.Replace(
                "<RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>",
                "<RunOnlyIfNetworkAvailable>true</RunOnlyIfNetworkAvailable>",
                StringComparison.Ordinal),
            executable);

        Assert.True(status.Exists);
        Assert.True(status.Enabled);
        Assert.True(status.IsOperational);
        Assert.True(normalizedStatus.IsOperational);
        Assert.True(defaultEnabledStatus.IsOperational);
        Assert.False(movedStatus.IsOperational);
        Assert.False(wrongTriggerStatus.IsOperational);
        Assert.False(wrongPrincipalStatus.IsOperational);
        Assert.False(networkGatedStatus.IsOperational);
        Assert.Contains(
            "another executable",
            movedStatus.Detail,
            StringComparison.Ordinal);
    }

    [Fact]
    public void StartupTaskStatusRejectsLegacyTaskWithoutReliableBootPolicy()
    {
        var executable = Path.Combine(
            Path.GetPathRoot(Environment.SystemDirectory)!,
            "Curve Align",
            "CurveAlign.exe");
        var xml = TaskXml(executable).Replace(
            "<StartWhenAvailable>true</StartWhenAvailable>",
            "<StartWhenAvailable>false</StartWhenAvailable>",
            StringComparison.Ordinal);

        var status = WindowsStartupTaskManager.ParseTaskXml(xml, executable);

        Assert.True(status.Exists);
        Assert.True(status.Enabled);
        Assert.False(status.IsOperational);
        Assert.Contains("reliability policy", status.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PreAccessMigrationRepairsOnlyConfiguredEnabledLegacyTask()
    {
        var cases = new[]
        {
            (Configured: true, Exists: true, Enabled: true, Operational: false, Repair: true),
            (Configured: false, Exists: true, Enabled: true, Operational: false, Repair: false),
            (Configured: true, Exists: false, Enabled: false, Operational: false, Repair: false),
            (Configured: true, Exists: true, Enabled: false, Operational: false, Repair: false),
            (Configured: true, Exists: true, Enabled: true, Operational: true, Repair: false),
        };

        foreach (var testCase in cases)
        {
            var repairCount = 0;
            await global::CurveAlign.App.App
                .TryRepairConfiguredStartupTaskBeforeRemoteGateAsync(
                    bootApplyMode: false,
                    global::CurveAlign.App.App.ParseScreenshotRequest([]),
                    _ => Task.FromResult(new ProductSettings
                    {
                        ApplySavedConfigurationAtStartup = testCase.Configured,
                    }),
                    (_, _) => Task.FromResult(new WindowsStartupTaskStatus(
                        testCase.Exists,
                        testCase.Enabled,
                        testCase.Operational,
                        @"C:\CurveAlign\CurveAlign.exe",
                        WindowsStartupTaskManager.ApplyArgument,
                        "test status")),
                    (_, _) =>
                    {
                        repairCount++;
                        return Task.CompletedTask;
                    },
                    CancellationToken.None);

            Assert.Equal(testCase.Repair ? 1 : 0, repairCount);
        }
    }

    [Fact]
    public async Task PreAccessMigrationSkipsBootAndScreenshotProcesses()
    {
        var loadCount = 0;
        Task<ProductSettings> Load(CancellationToken _)
        {
            loadCount++;
            return Task.FromResult(new ProductSettings
            {
                ApplySavedConfigurationAtStartup = true,
            });
        }
        Task<WindowsStartupTaskStatus> Status(string _, CancellationToken __) =>
            throw new InvalidOperationException("Status must not be queried.");
        Task Repair(string _, CancellationToken __) =>
            throw new InvalidOperationException("Repair must not be attempted.");

        await global::CurveAlign.App.App
            .TryRepairConfiguredStartupTaskBeforeRemoteGateAsync(
                true,
                global::CurveAlign.App.App.ParseScreenshotRequest([]),
                Load,
                Status,
                Repair,
                CancellationToken.None);
        await global::CurveAlign.App.App
            .TryRepairConfiguredStartupTaskBeforeRemoteGateAsync(
                false,
                global::CurveAlign.App.App.ParseScreenshotRequest(
                    ["--screenshot", Path.Combine(Path.GetTempPath(), "capture.png")]),
                Load,
                Status,
                Repair,
                CancellationToken.None);

        Assert.Equal(0, loadCount);
    }

    [Fact]
    public async Task PreAccessMigrationFailureDoesNotBlockInteractiveStartup()
    {
        await global::CurveAlign.App.App
            .TryRepairConfiguredStartupTaskBeforeRemoteGateAsync(
                false,
                global::CurveAlign.App.App.ParseScreenshotRequest([]),
                _ => Task.FromResult(new ProductSettings
                {
                    ApplySavedConfigurationAtStartup = true,
                }),
                (_, _) => Task.FromResult(new WindowsStartupTaskStatus(
                    true,
                    true,
                    false,
                    @"C:\CurveAlign\CurveAlign.exe",
                    WindowsStartupTaskManager.ApplyArgument,
                    "legacy network gate")),
                (_, _) => Task.FromException(
                    new InvalidOperationException("simulated repair failure")),
                CancellationToken.None);
    }

    [Fact]
    public void SavedConfigurationCompatibilityUsesSmuCpuAndCcdBinding()
    {
        var system = new SystemSnapshot(
            true,
            true,
            true,
            "X64",
            "AuthenticAMD",
            "Windows CPU name must not be authoritative",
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
        var cpu = new CpuInfo(
            "AuthenticAMD",
            "AMD Ryzen from SMU",
            2,
            4,
            true);
        var configuration = new AppliedConfiguration
        {
            EnvironmentId = WindowsSystemProbe.ComputeEnvironmentIdentity(
                system,
                cpu,
                ccdTopology),
            CpuManufacturer = cpu.Manufacturer,
            CpuModel = cpu.Model,
            PhysicalCoreCount = 2,
            LogicalProcessorCount = 4,
            CcdCount = 1,
            CoreToCcd = new Dictionary<int, int> { [0] = 0, [1] = 0 },
            Offsets = new Dictionary<int, int> { [0] = -5, [1] = -7 },
        };

        ApplicationConfigurationCompatibility.Validate(
            configuration,
            system,
            cpu,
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
                cpu,
                ccdTopology));
    }

    [Fact]
    public void StartupCoreTopologyUsesSmuCoreSequenceAndWindowsAffinities()
    {
        var hardware = new HardwareTopologyDetails
        {
            CcdCount = 1,
            CcxCount = 1,
            PhysicalCoreCount = 2,
            LogicalProcessorCount = 4,
            ThreadsPerCore = 2,
            SmtEnabled = true,
        };
        var schedulerTopology = new WindowsTopologySnapshot(
            [4],
            [
                new PhysicalCoreInfo(
                    19,
                    [
                        new LogicalProcessorLocation(1, 0, 1),
                        new LogicalProcessorLocation(3, 0, 3),
                    ],
                    0,
                    true),
                new PhysicalCoreInfo(
                    7,
                    [
                        new LogicalProcessorLocation(0, 0, 0),
                        new LogicalProcessorLocation(2, 0, 2),
                    ],
                    0,
                    true),
            ]);

        var topology = SmuSchedulerTopologyBuilder.Create(
            hardware,
            schedulerTopology);

        Assert.Equal([0, 2], topology.LogicalIdsFor(0));
        Assert.Equal([1, 3], topology.LogicalIdsFor(1));
    }

    [Fact]
    public void StartupCoreTopologyFailsClosedOnPhysicalCoreMismatch()
    {
        var hardware = new HardwareTopologyDetails
        {
            CcdCount = 1,
            CcxCount = 1,
            PhysicalCoreCount = 2,
            LogicalProcessorCount = 4,
            ThreadsPerCore = 2,
            SmtEnabled = true,
        };
        var schedulerTopology = new WindowsTopologySnapshot(
            [2],
            [
                new PhysicalCoreInfo(
                    0,
                    [
                        new LogicalProcessorLocation(0, 0, 0),
                        new LogicalProcessorLocation(1, 0, 1),
                    ],
                    0,
                    true),
            ]);

        var exception = Assert.Throws<BackendException>(() =>
            SmuSchedulerTopologyBuilder.Create(hardware, schedulerTopology));

        Assert.Contains(
            "OS scheduler mismatch",
            exception.Message,
            StringComparison.Ordinal);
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
                       <LogonType>ServiceAccount</LogonType>
                       <RunLevel>HighestAvailable</RunLevel>
                     </Principal>
                   </Principals>
                   <Settings>
                     <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                     <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                     <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                     <StartWhenAvailable>true</StartWhenAvailable>
                     <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                     <Enabled>true</Enabled>
                     <ExecutionTimeLimit>PT10M</ExecutionTimeLimit>
                     <RestartOnFailure>
                       <Interval>PT1M</Interval>
                       <Count>3</Count>
                     </RestartOnFailure>
                   </Settings>
                   <Actions Context="Author">
                     <Exec>
                       <Command>{{escapedPath}}</Command>
                       <Arguments>{{WindowsStartupTaskManager.ApplyArgument}}</Arguments>
                       <WorkingDirectory>{{System.Security.SecurityElement.Escape(Path.GetDirectoryName(Path.GetFullPath(executablePath)))}}</WorkingDirectory>
                     </Exec>
                   </Actions>
                 </Task>
                 """;
    }
}

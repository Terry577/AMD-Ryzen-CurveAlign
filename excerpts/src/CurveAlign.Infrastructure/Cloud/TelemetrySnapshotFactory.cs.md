# `src/CurveAlign.Infrastructure/Cloud/TelemetrySnapshotFactory.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static TelemetryHardwareSnapshot CreateHardware(
        SystemSnapshot system,
        WindowsTopologySnapshot topology,
        CoreCcdTopology ccdTopology,
        HardwareInfoSnapshot hardwareInfo,
        bool fmaxSupported)
    {
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(ccdTopology);
        ArgumentNullException.ThrowIfNull(hardwareInfo);

        var numaByLogicalProcessor = topology.NumaNodeMappings
            .SelectMany(node => node.LogicalProcessors.Select(
                logical => (logical.GlobalId, node.NodeId)))
            .ToDictionary(pair => pair.GlobalId, pair => (int?)pair.NodeId);
        var physicalCores = topology.PhysicalCores
            .OrderBy(core => core.PhysicalCoreId)
            .Select(core => new TelemetryPhysicalCore
            {
                CoreIndex = core.PhysicalCoreId,
                CcdIndex = ccdTopology.CcdFor(core.PhysicalCoreId),
                LogicalProcessors = core.LogicalProcessors
                    .OrderBy(logical => logical.GlobalId)
                    .Select(logical => new TelemetryLogicalProcessor
                    {
                        GlobalIndex = logical.GlobalId,
                        Group = logical.Group,
                        ProcessorNumber = logical.ProcessorNumber,
                        NumaNode = numaByLogicalProcessor.GetValueOrDefault(
                            logical.GlobalId),
                    })
                    .ToArray(),
            })
            .ToArray();

        return new TelemetryHardwareSnapshot
        {
            CpuName = Require(system.CpuModel, "CPU model"),
            CpuArchitecture = Require(system.Architecture, "CPU architecture"),
            Cpuid = Optional(hardwareInfo.Hardware.Cpuid),
            Model = Optional(hardwareInfo.Hardware.Model),
            Package = Optional(hardwareInfo.Hardware.Package),
            CcdCount = ccdTopology.CcdCount,
            PhysicalCoreCount = topology.PhysicalCores.Count,
            LogicalProcessorCount = topology.LogicalProcessorCount,
            SmtEnabled = topology.SmtEnabled,
            PhysicalCores = physicalCores,
            ProcessorGroups = topology.ActiveProcessorsPerGroup
                .Select((count, group) => new TelemetryProcessorGroup
                {
                    Group = group,
                    ActiveProcessorCount = count,
                })
                .ToArray(),
            NumaNodes = topology.NumaNodeMappings
                .OrderBy(node => node.NodeId)
                .Select(node => new TelemetryNumaNode
                {
                    Node = node.NodeId,
                    LogicalProcessorGlobalIndexes = node.LogicalProcessors
                        .Select(logical => logical.GlobalId)
                        .Order()
                        .ToArray(),
                })
                .ToArray(),
            MotherboardManufacturer = Optional(
                hardwareInfo.Hardware.MotherboardVendor),
            MotherboardModel = Optional(hardwareInfo.Hardware.MotherboardModel),
            BiosVersion = Optional(hardwareInfo.Hardware.Bios),
            FirmwareVersion = Optional(hardwareInfo.Hardware.Firmware),
            SmuVersion = Optional(hardwareInfo.Hardware.Smu),
            FmaxSupported = fmaxSupported,
        };
    }
```

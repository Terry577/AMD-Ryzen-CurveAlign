# `src/CurveAlign.Infrastructure/Cloud/TelemetrySnapshotFactory.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static TelemetryHardwareSnapshot CreateHardware(
        WindowsTopologySnapshot topology,
        CoreTopology smuTopology,
        CoreCcdTopology ccdTopology,
        HardwareInfoSnapshot hardwareInfo,
        bool fmaxSupported)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(smuTopology);
        ArgumentNullException.ThrowIfNull(ccdTopology);
        ArgumentNullException.ThrowIfNull(hardwareInfo);
        hardwareInfo.Validate();

        if (!ccdTopology.PhysicalCoreToCcd.Keys.Order().SequenceEqual(
                smuTopology.PhysicalCoreIds))
        {
            throw new BackendException(
                "The CCD mapping does not contain every SMU enabled physical core.");
        }

        var numaByLogicalProcessor = topology.NumaNodeMappings
            .SelectMany(node => node.LogicalProcessors.Select(
                logical => (logical.GlobalId, node.NodeId)))
            .ToDictionary(pair => pair.GlobalId, pair => (int?)pair.NodeId);
        var logicalLocations = topology.LogicalProcessors.ToDictionary(
            logical => logical.GlobalId);
        var physicalCores = smuTopology.PhysicalCoreIds
            .Select(coreId => new TelemetryPhysicalCore
            {
                CoreIndex = coreId,
                CcdIndex = ccdTopology.CcdFor(coreId),
                LogicalProcessors = smuTopology.LogicalIdsFor(coreId)
                    .Select(logicalId => logicalLocations[logicalId])
                    .Select(location => new TelemetryLogicalProcessor
                    {
                        GlobalIndex = location.GlobalId,
                        Group = location.Group,
                        ProcessorNumber = location.ProcessorNumber,
                        NumaNode = numaByLogicalProcessor.GetValueOrDefault(
                            location.GlobalId),
                    })
                    .ToArray(),
            })
            .ToArray();

        return new TelemetryHardwareSnapshot
        {
            CpuName = Require(hardwareInfo.Hardware.Cpu, "CPU model"),
            CpuArchitecture = ArchitectureFromCpuid(
                hardwareInfo.Hardware.Cpuid),
            Cpuid = Optional(hardwareInfo.Hardware.Cpuid),
            Model = Optional(hardwareInfo.Hardware.Model),
            Package = Optional(hardwareInfo.Hardware.Package),
            CcdCount = ccdTopology.CcdCount,
            PhysicalCoreCount = smuTopology.PhysicalCoreIds.Count,
            LogicalProcessorCount = topology.LogicalProcessorCount,
            SmtEnabled = topology.LogicalProcessorCount >
                         smuTopology.PhysicalCoreIds.Count,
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

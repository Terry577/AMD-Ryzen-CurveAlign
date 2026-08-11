# `tests/CurveAlign.Tests/InfrastructureTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void ArcaCombinedHardwareWireRequiresExactVerifiedOffsetsAndFmax()
    {
        var read = SmuOutputParser.ParseHardwareState(
            "0,-8\r\nCurrent FMax: 5225 MHz.\r\n",
            expectedOffsetCount: 2);
        Assert.Equal(new Dictionary<int, int> { [0] = 0, [1] = -8 }, read.Offsets);
        Assert.Equal(5225, read.FmaxMhz);

        var expected = new Dictionary<int, int> { [0] = -5, [1] = -8 };
        var applied = SmuOutputParser.ParseHardwareState(
            """
            Set enabled core 0, physical core 0 offset to -5 (verified).
            Set enabled core 1, physical core 2 offset to -8 (verified).
            -5,-8
            Set FMax to 5250 MHz.
            Current FMax: 5250 MHz.
            """,
            expectedOffsetCount: 2,
            expected,
            appliedFmaxMhz: 5250);
        Assert.Equal(expected, applied.Offsets);
        Assert.Equal(5250, applied.FmaxMhz);

        Assert.Throws<BackendException>(() =>
            SmuOutputParser.ParseHardwareState(
                """
                Set enabled core 0, physical core 0 offset to -5 (verified).
                Set enabled core 1, physical core 2 offset to -7 (verified).
                -5,-8
                Set FMax to 5250 MHz.
                Current FMax: 5250 MHz.
                """,
                expectedOffsetCount: 2,
                expected,
                appliedFmaxMhz: 5250));
    }

    public void SchedulerMismatchBlocksUnsafeAutomaticWorkloadMapping()
    {
        var windows = new WindowsTopologySnapshot(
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
            SmuSchedulerTopologyBuilder.Create(
                operationalCoreCount: 2,
                windows));

        Assert.Contains("cannot safely infer SMT", exception.Message);
    }
```

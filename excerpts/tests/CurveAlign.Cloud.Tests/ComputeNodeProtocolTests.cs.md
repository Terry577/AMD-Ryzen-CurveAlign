# `tests/CurveAlign.Cloud.Tests/ComputeNodeProtocolTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void ControlAssignmentStateRequiresExplicitMissingShape()
    {
        var sessionId = Guid.NewGuid();
        Assert.True(ComputeNodeTransport.IsValidAssignmentStateResponse(
            sessionId,
            new NodeControlAssignmentStateResponse(
                false, null, null, null, null)));
        Assert.False(ComputeNodeTransport.IsValidAssignmentStateResponse(
            sessionId,
            new NodeControlAssignmentStateResponse(
                false, sessionId, null, null, null)));
        Assert.True(ComputeNodeTransport.IsValidAssignmentStateResponse(
            sessionId,
            new NodeControlAssignmentStateResponse(
                true, sessionId, "reserved", null, null)));
        Assert.True(ComputeNodeTransport.IsValidAssignmentStateResponse(
            sessionId,
            new NodeControlAssignmentStateResponse(
                true, sessionId, "running", 2, new string('a', 64))));
        Assert.False(ComputeNodeTransport.IsValidAssignmentStateResponse(
            sessionId,
            new NodeControlAssignmentStateResponse(
                true, sessionId, "assigned", null, null)));
        Assert.False(ComputeNodeTransport.IsValidAssignmentStateResponse(
            sessionId,
            new NodeControlAssignmentStateResponse(
                true, sessionId, "running", 2, null)));
    }

    public void ControlAssignmentStateRejectsIncompleteOrExpandedJson(
        string json)
    {
        Assert.Throws<InvalidDataException>(() =>
            ComputeNodeTransport.DeserializeAssignmentState(json));
    }

    public void ControlAssignmentStateAcceptsExactMissingJson()
    {
        var response = ComputeNodeTransport.DeserializeAssignmentState(
            "{\"exists\":false,\"sessionId\":null,\"status\":null," +
            "\"sequence\":null,\"transcriptHash\":null}");
        Assert.False(response.Exists);
        Assert.Null(response.SessionId);
    }

    public void NodeEvidenceActionMustCarryExactSharedDeadline()
    {
        var issuedAt = new DateTimeOffset(
            2026, 8, 9, 19, 46, 11, TimeSpan.Zero);
        var decision = new MeasureVoltageWindowDecision(
            "ca1:2",
            2,
            new DecisionProgress("alignment", 50),
            new Dictionary<int, int> { [0] = -10 },
            5_225,
            0,
            0,
            500,
            100,
            16,
            true);
        var payload = CalculationProtocolCanonicalizer.SerializeDecision(
            decision,
            WebJsonOptions);
        var deadline = CalculationActionDeadlinePolicy.GetEvidenceDeadline(
            decision,
            issuedAt);

        Assert.True(CalculationWireContract.HasTrustedEvidenceDeadline(
            "measure_voltage_window",
            payload,
            issuedAt,
            deadline));
        Assert.False(CalculationWireContract.HasTrustedEvidenceDeadline(
            "measure_voltage_window",
            payload,
            issuedAt,
            deadline.AddTicks(1)));
    }

    public void NodeActionLifetimeCannotExceedSharedMaximum()
    {
        var issuedAt = new DateTimeOffset(
            2026, 8, 9, 19, 46, 11, TimeSpan.Zero);
        var oversized = new MeasureVoltageWindowDecision(
            "ca1:2",
            2,
            new DecisionProgress("alignment", 50),
            new Dictionary<int, int> { [0] = -10 },
            5_225,
            0,
            0,
            541_000,
            0,
            1,
            true);
        var payload = CalculationProtocolCanonicalizer.SerializeDecision(
            oversized,
            WebJsonOptions);

        Assert.False(CalculationWireContract.HasTrustedEvidenceDeadline(
            "measure_voltage_window",
            payload,
            issuedAt,
            CalculationActionDeadlinePolicy.GetEvidenceDeadline(
                oversized,
                issuedAt)));
        Assert.False(CalculationWireContract.HasTrustedEvidenceDeadline(
            "abort",
            "{}",
            issuedAt,
            issuedAt.AddMilliseconds(
                CalculationActionDeadlinePolicy
                    .MaximumActionLifetimeMilliseconds + 1)));
    }

    public void CallbackSnapshotHashUsesExactRawNestedJsonFixture()
    {
        var raw = File.ReadAllBytes(Path.Combine(
            AppContext.BaseDirectory,
            "Fixtures",
            "callback-snapshot-hash-v1.json"));
        using var document = JsonDocument.Parse(raw);
        var expected = document.RootElement
            .GetProperty("snapshotSha256")
            .GetString();
        var context = new DefaultHttpContext();
        context.Items[RequestBodyHashMiddleware.RawBodyItemKey] = raw;

        Assert.Equal(expected,
            ComputeNodeEndpoints.RawSnapshotSha256(context));

        // A deserialize/re-serialize implementation changes 1.2300/null/order
        // and must not accidentally replace the raw nested byte contract.
        var roundTripped = JsonSerializer.Serialize(
            document.RootElement.GetProperty("snapshot"));
        Assert.NotEqual(expected,
            CalculationProtocolCanonicalizer.Sha256(roundTripped));
    }

    public void CallbackRequiresOneCamelCaseSnapshotObject(string raw)
    {
        var context = new DefaultHttpContext();
        context.Items[RequestBodyHashMiddleware.RawBodyItemKey] =
            Encoding.UTF8.GetBytes(raw);
        Assert.Throws<NodeCallbackValidationException>(() =>
            ComputeNodeEndpoints.RawSnapshotSha256(context));
    }

    public void TrustedProxyConfigurationFailsClosed(string value)
    {
        Assert.False(TrustedProxyPolicy.TryParse(value, out _));
    }

    public void PublicSsrfPolicyRejectsIpv4MappedUnsafeAddresses(
        string address)
    {
        Assert.False(ComputeNodeTransport.IsAddressPermittedForTest(
            IPAddress.Parse(address),
            publicEndpoint: true));
    }

    public void PublicSsrfPolicyRejectsNonGlobalSpecialAddresses(
        string address)
    {
        Assert.False(ComputeNodeTransport.IsAddressPermittedForTest(
            IPAddress.Parse(address), publicEndpoint: true));
    }

    public void PublicSsrfPolicyAllowsOrdinaryGlobalUnicast(string address)
    {
        Assert.True(ComputeNodeTransport.IsAddressPermittedForTest(
            IPAddress.Parse(address), publicEndpoint: true));
    }
```

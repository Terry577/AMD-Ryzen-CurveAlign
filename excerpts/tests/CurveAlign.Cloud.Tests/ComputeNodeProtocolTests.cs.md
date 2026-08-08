# `tests/CurveAlign.Cloud.Tests/ComputeNodeProtocolTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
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

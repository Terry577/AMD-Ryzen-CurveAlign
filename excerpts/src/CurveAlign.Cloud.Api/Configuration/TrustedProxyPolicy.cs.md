# `src/CurveAlign.Cloud.Api/Configuration/TrustedProxyPolicy.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static ForwardedHeadersOptions CreateOptions(string value)
    {
        if (!TryParse(value, out var addresses))
            throw new InvalidOperationException(
                "CurveAlign:TrustedProxyAddresses must contain 1-16 exact IP literals.");
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders =
                ForwardedHeaders.XForwardedFor |
                ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1,
        };
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var address in addresses)
            options.KnownProxies.Add(address);
        return options;
    }
```

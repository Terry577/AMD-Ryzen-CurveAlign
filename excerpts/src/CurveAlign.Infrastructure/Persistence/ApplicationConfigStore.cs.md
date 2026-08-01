# `src/CurveAlign.Infrastructure/Persistence/ApplicationConfigStore.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public ApplicationConfigStore(string path)
        : this(
            path,
            new WindowsDpapiMachineDataProtector(),
            new ServerResponseVerifier(),
            MachineOnlyFileAcl.Apply)
    {
    }

    internal ApplicationConfigStore(
        string path,
        IMachineDataProtector protector,
        ServerResponseVerifier verifier,
        Action<string> applyAcl)
    {
        _path = Path.GetFullPath(path);
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
        _applyAcl = applyAcl ?? throw new ArgumentNullException(nameof(applyAcl));
    }
```

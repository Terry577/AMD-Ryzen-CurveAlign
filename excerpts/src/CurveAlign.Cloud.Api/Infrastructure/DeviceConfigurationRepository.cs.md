# `src/CurveAlign.Cloud.Api/Infrastructure/DeviceConfigurationRepository.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private async Task<IReadOnlyList<DeviceConfiguration>> ReadAllAsync(
        NpgsqlCommand command,
        CancellationToken cancellationToken)
    {
        var result = new List<DeviceConfiguration>();
        await using var reader = await command.ExecuteReaderAsync(
            cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(Read(reader));
        return result;
    }
```

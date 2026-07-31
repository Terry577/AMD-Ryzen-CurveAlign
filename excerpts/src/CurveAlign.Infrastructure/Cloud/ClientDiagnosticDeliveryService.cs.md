# `src/CurveAlign.Infrastructure/Cloud/ClientDiagnosticDeliveryService.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public async Task<ClientDiagnosticDeliverySummary> EnqueueAndDrainAsync(
        BlockingDiagnosticEventRequest payload,
        CancellationToken cancellationToken)
    {
        await _outbox.EnqueueAsync(payload, cancellationToken);
        return await DrainAsync(cancellationToken);
    }
```

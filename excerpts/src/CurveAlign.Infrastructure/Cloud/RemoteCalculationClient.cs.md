# `src/CurveAlign.Infrastructure/Cloud/RemoteCalculationClient.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static bool IsRetryable(Exception exception) => exception switch
    {
        HttpRequestException http =>
            http.StatusCode is null || IsRetryable(http.StatusCode.Value),
        TaskCanceledException => true,
        IOException => true,
        _ => false,
    };

    private static async Task DelayBeforeRetryAsync(
        int attempt,
        RetryConditionHeaderValue? retryAfter,
        CancellationToken cancellationToken)
    {
        var delay = retryAfter?.Delta;
        if (delay is null && retryAfter?.Date is { } retryDate)
            delay = retryDate - DateTimeOffset.UtcNow;
        delay ??= TimeSpan.FromMilliseconds(250 * Math.Pow(2, attempt));
        delay = TimeSpan.FromMilliseconds(Math.Clamp(
            delay.Value.TotalMilliseconds,
            0,
            10_000));
        if (delay > TimeSpan.Zero)
            await Task.Delay(delay.Value, cancellationToken);
    }

    private static void EnsureCanAdvance(RemoteCalculationAction action)
    {
        if (action is RemoteCompleteAction or RemoteAbortAction)
            throw new InvalidOperationException(
                "A terminal calculation action cannot be advanced.");
    }
```

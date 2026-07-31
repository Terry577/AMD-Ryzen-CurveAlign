# `tests/CurveAlign.Cloud.Tests/BlockingDiagnosticEventTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void ValidBlockingEventHasNoErrors()
    {
        var errors = _validator.Validate(CreateValidRequest());

        Assert.Empty(errors);
    }
```

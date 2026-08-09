# `tests/CurveAlign.Tests/ResultApplicationLayoutBoundaryTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static string Section(string source, string start, string end)
    {
        var startIndex = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(startIndex >= 0, $"Missing section start: {start}");
        var endIndex = source.IndexOf(end, startIndex, StringComparison.Ordinal);
        Assert.True(endIndex > startIndex, $"Missing section end after: {start}");
        return source[startIndex..(endIndex + end.Length)];
    }
```

# `src/CurveAlign.Infrastructure/Cloud/ClientDiagnosticEventFactory.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static string NormalizeToken(string value, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "unknown";
        var builder = new StringBuilder(Math.Min(value.Length, maximumLength));
        foreach (var character in value.Trim().ToLowerInvariant())
        {
            if (builder.Length == maximumLength)
                break;
            builder.Append(
                char.IsAsciiLetterOrDigit(character) ||
                character is '_' or '-' or '.'
                    ? character
                    : '_');
        }
        return builder.Length == 0 ? "unknown" : builder.ToString();
    }
```

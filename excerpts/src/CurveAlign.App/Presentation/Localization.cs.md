# `src/CurveAlign.App/Presentation/Localization.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public Localizer(UiLanguage language)
    {
        Language = language == UiLanguage.System
            ? CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                ? UiLanguage.ZhCn
                : UiLanguage.English
            : language;
    }
```

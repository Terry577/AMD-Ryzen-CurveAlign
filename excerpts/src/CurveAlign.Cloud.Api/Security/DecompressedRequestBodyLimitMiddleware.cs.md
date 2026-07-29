# `src/CurveAlign.Cloud.Api/Security/DecompressedRequestBodyLimitMiddleware.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public async Task InvokeAsync(HttpContext context)
    {
        if (!HttpMethods.IsPost(context.Request.Method) ||
            context.Request.Path != UploadPath)
        {
            await next(context);
            return;
        }

        var originalBody = context.Request.Body;
        context.Request.Body = new DecompressedRequestBodyLimitStream(
            originalBody,
            options.Value.MaxDecompressedRequestBodyBytes);

        try
        {
            await next(context);
        }
        catch (BadHttpRequestException exception)
            when (exception.StatusCode ==
                  StatusCodes.Status413PayloadTooLarge &&
                  !context.Response.HasStarted)
        {
            context.Response.Clear();
            await Results.Problem(
                    statusCode: StatusCodes.Status413PayloadTooLarge,
                    title: "Decompressed request body is too large.")
                .ExecuteAsync(context);
        }
        finally
        {
            context.Request.Body = originalBody;
        }
    }
```

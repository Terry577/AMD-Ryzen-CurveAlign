// SPDX-License-Identifier: GPL-3.0-only
using System.Text.Json;

namespace CurveAlign.Infrastructure.Persistence;

public sealed class ApplicationAuditWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };
    private readonly string _path;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public ApplicationAuditWriter(string path) => _path = Path.GetFullPath(path);

    public async Task WriteAsync(
        string action,
        bool success,
        IReadOnlyDictionary<string, object?> data,
        CancellationToken cancellationToken)
    {
        var payload = new
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            Action = action,
            Success = success,
            Data = data,
        };
        var line = JsonSerializer.Serialize(payload, JsonOptions) + Environment.NewLine;
        await Gate.WaitAsync(cancellationToken);
        try
        {
            MachineOnlyFileAcl.RejectReparsePoints(_path);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            MachineOnlyFileAcl.RejectReparsePoints(_path);
            await File.AppendAllTextAsync(path: _path, contents: line, cancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }
}

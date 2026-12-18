// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace CurveAlign.Infrastructure.Logging;

public sealed class SessionLogger : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };
    private readonly StreamWriter _text;
    private readonly StreamWriter _jsonLines;
    private readonly Channel<LogEntry> _entries = Channel.CreateUnbounded<LogEntry>(
        new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
        });
    private readonly Task _writerTask;

    public SessionLogger(string logDirectory)
    {
        Directory.CreateDirectory(logDirectory);
        var stamp =
            DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) +
            "-" +
            Guid.NewGuid().ToString("N")[..8];
        TextPath = Path.Combine(logDirectory, $"session-{stamp}.log");
        JsonLinesPath = Path.Combine(logDirectory, $"session-{stamp}.jsonl");
        _text = CreateWriter(TextPath);
        _jsonLines = CreateWriter(JsonLinesPath);
        _writerTask = ConsumeAsync();
    }

    public string TextPath { get; }
    public string JsonLinesPath { get; }

    public Task WriteAsync(
        string level,
        string message,
        IReadOnlyDictionary<string, object?>? data = null)
    {
        ObjectDisposedException.ThrowIf(
            !_entries.Writer.TryWrite(new LogEntry(DateTimeOffset.UtcNow, level, message, data)),
            this);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _entries.Writer.TryComplete();
        Exception? writerError = null;
        try
        {
            await _writerTask;
        }
        catch (Exception exception)
        {
            writerError = exception;
        }
        await _text.DisposeAsync();
        await _jsonLines.DisposeAsync();
        if (writerError is not null)
            throw new IOException("The session log writer failed.", writerError);
    }

    private async Task ConsumeAsync()
    {
        await foreach (var entry in _entries.Reader.ReadAllAsync())
        {
            await _text.WriteLineAsync(
                $"{entry.Timestamp:O} [{entry.Level.ToUpperInvariant()}] {entry.Message}" +
                (entry.Data is null ? "" : $" {JsonSerializer.Serialize(entry.Data, JsonOptions)}"));
            await _jsonLines.WriteLineAsync(JsonSerializer.Serialize(new
            {
                entry.Timestamp,
                entry.Level,
                Event = entry.Message,
                entry.Data,
            }, JsonOptions));
        }
        await _text.FlushAsync();
        await _jsonLines.FlushAsync();
    }

    private static StreamWriter CreateWriter(string path) =>
        new(path, append: false, new UTF8Encoding(false));

    private sealed record LogEntry(
        DateTimeOffset Timestamp,
        string Level,
        string Message,
        IReadOnlyDictionary<string, object?>? Data);
}

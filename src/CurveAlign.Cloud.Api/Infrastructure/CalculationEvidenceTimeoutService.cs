using System.Text.Json;
using CurveAlign.Calculation.Engine;

namespace CurveAlign.Cloud.Api.Infrastructure;

public sealed class CalculationEvidenceTimeoutService(
    CalculationSessionRepository sessions,
    RemoteCalculationEngine engine,
    ILogger<CalculationEvidenceTimeoutService> logger) : BackgroundService
{
    public static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(15);
    private static readonly Action<ILogger, Exception?> LogSweepFailure =
        LoggerMessage.Define(
            LogLevel.Error,
            new EventId(2201, "CalculationEvidenceTimeoutSweepFailed"),
            "The local calculation evidence-timeout sweep failed.");
    private static readonly Action<ILogger, Guid, DateTimeOffset, Exception?>
        LogSessionExpired = LoggerMessage.Define<Guid, DateTimeOffset>(
            LogLevel.Information,
            new EventId(2202, "CalculationEvidenceTimeoutCancelled"),
            "Cancelled local calculation session {SessionId} after its evidence deadline {Deadline}.");
    private static readonly Action<ILogger, Guid, Exception?> LogSessionSkipped =
        LoggerMessage.Define<Guid>(
            LogLevel.Warning,
            new EventId(2203, "CalculationEvidenceTimeoutSkipped"),
            "Skipped evidence-timeout cancellation for calculation session {SessionId}.");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepOnceAsync(DateTimeOffset.UtcNow, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                LogSweepFailure(logger, exception);
            }

            await Task.Delay(SweepInterval, stoppingToken);
        }
    }

    internal async Task<int> SweepOnceAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var cancelled = 0;
        await foreach (var candidate in sessions.StreamExpiredLocalActionsAsync(
            now,
            cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (await sessions.TryExpireLocalActionAsync(
                        candidate,
                        now,
                        engine,
                        cancellationToken))
                {
                    cancelled++;
                    LogSessionExpired(
                        logger,
                        candidate.SessionId,
                        candidate.EvidenceDeadlineAt,
                        null);
                }
            }
            catch (Exception exception) when (
                exception is CalculationSessionConflictException or
                    InvalidDataException or InvalidOperationException or
                    ArgumentException or OverflowException or JsonException or
                    NotSupportedException)
            {
                LogSessionSkipped(logger, candidate.SessionId, exception);
            }
        }
        return cancelled;
    }
}

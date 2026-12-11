using Application.Interfaces;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Outbox;

public class OutboxProcessor : BackgroundService
{
    private readonly IServiceProvider _services;
    private readonly ILogger<OutboxProcessor> _logger;
    private const int BatchSize = 50;
    private const int MaxRetries = 50;
    private const string Topic = "equipment-events";
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    public OutboxProcessor(IServiceProvider services, ILogger<OutboxProcessor> logger)
    {
        _services = services;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("OutboxProcessor started (interval: {Interval})", Interval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Штатная остановка хоста — не логируем как ошибку
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Outbox batch failed, will retry in {Interval}", Interval);
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogInformation("OutboxProcessor stopped");
    }

    private async Task ProcessBatchAsync(CancellationToken ct)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var producer = scope.ServiceProvider.GetRequiredService<IMessageProducer>();

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // FOR UPDATE SKIP LOCKED — безопасно при нескольких инстансах сервиса
        var messages = await db.OutboxMessages
            .FromSqlRaw(@"
                SELECT * FROM ""OutboxMessages""
                WHERE ""ProcessedAt"" IS NULL AND ""RetryCount"" < {0}
                ORDER BY ""CreatedAt""
                LIMIT {1}
                FOR UPDATE SKIP LOCKED", MaxRetries, BatchSize)
            .ToListAsync(ct);

        if (messages.Count == 0)
        {
            await tx.CommitAsync(ct);
            return;
        }

        _logger.LogInformation("Processing {Count} outbox messages", messages.Count);

        foreach (var message in messages)
        {
            try
            {
                await producer.ProduceAsync(
                    topic: Topic,
                    key: message.Key ?? message.Id.ToString(),
                    message: message.Payload,
                    cancellationToken: ct);

                message.ProcessedAt = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                message.RetryCount++;
                message.LastError = ex.Message.Length > 1000
                    ? ex.Message[..1000]
                    : ex.Message;

                _logger.LogWarning(ex,
                    "Outbox message {Id} ({EventType}) failed, attempt {Attempt}/{Max}",
                    message.Id, message.EventType, message.RetryCount, MaxRetries);
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
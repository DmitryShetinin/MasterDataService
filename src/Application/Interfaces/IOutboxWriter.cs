namespace Infrastructure.Outbox;

public interface IOutboxWriter
{
    Task AddAsync(string eventType, string payload, string? key = null, CancellationToken ct = default);
}
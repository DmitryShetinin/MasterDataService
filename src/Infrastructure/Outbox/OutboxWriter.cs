using Application.Interfaces;
using Infrastructure.Persistence;

namespace Infrastructure.Outbox;

public class OutboxWriter : IOutboxWriter
{
    private readonly AppDbContext _context;

    public OutboxWriter(AppDbContext context) => _context = context;

    public async Task AddAsync(string eventType, string payload, string? key = null, CancellationToken ct = default)
    {
        await _context.OutboxMessages.AddAsync(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            EventType = eventType,
            Payload = payload,
            Key = key,
            CreatedAt = DateTime.UtcNow,
            RetryCount = 0
        }, ct);
    }
}
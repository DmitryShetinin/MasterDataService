using Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterDataService.Infrastructure.Configurations
{
    public class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
    {
        public void Configure(EntityTypeBuilder<OutboxMessage> builder)
        {
            builder.ToTable("OutboxMessages");
            builder.HasKey(m => m.Id);

            builder.Property(m => m.EventType).IsRequired().HasMaxLength(200);
            builder.Property(m => m.Payload).IsRequired();
            builder.Property(m => m.Key).HasMaxLength(200);
            builder.Property(m => m.CreatedAt).IsRequired();
            builder.Property(m => m.RetryCount).IsRequired().HasDefaultValue(0);
            builder.Property(m => m.LastError).HasMaxLength(1000);

            // Индекс для воркера: WHERE ProcessedAt IS NULL ORDER BY CreatedAt
            builder.HasIndex(m => new { m.ProcessedAt, m.CreatedAt })
                .HasDatabaseName("IX_OutboxMessages_Unprocessed");
        }
    }
}
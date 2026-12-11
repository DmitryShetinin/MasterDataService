using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterDataService.Infrastructure.Configurations
{
    public class FormulaConfiguration : IEntityTypeConfiguration<Formula>
    {
        public void Configure(EntityTypeBuilder<Formula> builder)
        {
            builder.ToTable("Formulas");
            builder.HasKey(f => f.Id);

            builder.Property(f => f.Id).HasColumnName("Id").ValueGeneratedOnAdd();
            builder.Property(f => f.Expression).HasColumnName("Expression").IsRequired().HasMaxLength(2000);
            builder.Property(f => f.Version).HasColumnName("Version").IsRequired();
            builder.Property(f => f.IsCurrent).HasColumnName("IsCurrent").IsRequired();

            builder.HasIndex(f => new { f.IsCurrent }).HasDatabaseName("IX_Formulas_IsCurrent");
        }
    }
}
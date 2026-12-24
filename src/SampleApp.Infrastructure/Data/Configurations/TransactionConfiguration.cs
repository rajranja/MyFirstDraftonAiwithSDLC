using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SampleApp.Core.Domain;

namespace SampleApp.Infrastructure.Data.Configurations;

internal sealed class TransactionConfiguration : IEntityTypeConfiguration<Transaction>
{
    public void Configure(EntityTypeBuilder<Transaction> builder)
    {
        builder.ToTable("Transactions");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.ExternalRef).HasMaxLength(100);
        builder.Property(t => t.AccountId).IsRequired().HasMaxLength(50);
        builder.Property(t => t.CounterpartyName).HasMaxLength(200);
        builder.Property(t => t.Currency).IsRequired().HasMaxLength(3);
        builder.Property(t => t.Location).IsRequired().HasMaxLength(100);
        builder.Property(t => t.Channel).IsRequired().HasMaxLength(50);

        builder.HasIndex(t => new { t.AccountId, t.TransactionUtc });
        builder.HasIndex(t => t.TransactionUtc);
        builder.HasIndex(t => new { t.Source, t.ExternalRef }).IsUnique(); // NULL refs never collide in SQLite

        builder.HasOne(t => t.Category).WithMany().HasForeignKey(t => t.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(t => t.UploadBatch).WithMany().HasForeignKey(t => t.UploadBatchId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(t => t.CreatedBy).WithMany().HasForeignKey(t => t.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(t => t.Flags).WithOne(f => f.Transaction).HasForeignKey(f => f.TransactionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(t => t.Investigation).WithOne(i => i.Transaction).HasForeignKey<Investigation>(i => i.TransactionId).OnDelete(DeleteBehavior.Cascade);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SampleApp.Core.Domain;

namespace SampleApp.Infrastructure.Data.Configurations;

internal sealed class TransactionFlagConfiguration : IEntityTypeConfiguration<TransactionFlag>
{
    public void Configure(EntityTypeBuilder<TransactionFlag> builder)
    {
        builder.ToTable("TransactionFlags");
        builder.HasKey(f => f.Id);
        builder.Property(f => f.Reason).IsRequired().HasMaxLength(500);
        builder.HasOne(f => f.Rule).WithMany().HasForeignKey(f => f.FraudRuleId).OnDelete(DeleteBehavior.Restrict);
    }
}

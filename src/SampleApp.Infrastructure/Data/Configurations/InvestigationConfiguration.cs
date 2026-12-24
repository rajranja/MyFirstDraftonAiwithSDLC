using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SampleApp.Core.Domain;

namespace SampleApp.Infrastructure.Data.Configurations;

internal sealed class InvestigationConfiguration : IEntityTypeConfiguration<Investigation>
{
    public void Configure(EntityTypeBuilder<Investigation> builder)
    {
        builder.ToTable("Investigations");
        builder.HasKey(i => i.Id);
        builder.HasIndex(i => i.TransactionId).IsUnique();
        builder.HasIndex(i => new { i.Status, i.RiskLevel });
        builder.HasOne(i => i.AssignedTo).WithMany().HasForeignKey(i => i.AssignedToUserId).OnDelete(DeleteBehavior.SetNull);
        builder.HasMany(i => i.Notes).WithOne(n => n.Investigation).HasForeignKey(n => n.InvestigationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(i => i.StatusChanges).WithOne(c => c.Investigation).HasForeignKey(c => c.InvestigationId).OnDelete(DeleteBehavior.Cascade);
    }
}

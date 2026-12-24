using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SampleApp.Core.Domain;

namespace SampleApp.Infrastructure.Data.Configurations;

internal sealed class InvestigationNoteConfiguration : IEntityTypeConfiguration<InvestigationNote>
{
    public void Configure(EntityTypeBuilder<InvestigationNote> builder)
    {
        builder.ToTable("InvestigationNotes");
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Text).IsRequired().HasMaxLength(2000);
        builder.HasOne(n => n.Author).WithMany().HasForeignKey(n => n.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

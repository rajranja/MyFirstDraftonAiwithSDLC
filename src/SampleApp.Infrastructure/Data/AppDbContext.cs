using Microsoft.EntityFrameworkCore;
using SampleApp.Core.Domain;

namespace SampleApp.Infrastructure.Data;

public sealed class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();

    public DbSet<TransactionCategory> Categories => Set<TransactionCategory>();

    public DbSet<Transaction> Transactions => Set<Transaction>();

    public DbSet<UploadBatch> UploadBatches => Set<UploadBatch>();

    public DbSet<FraudRule> FraudRules => Set<FraudRule>();

    public DbSet<TransactionFlag> Flags => Set<TransactionFlag>();

    public DbSet<Investigation> Investigations => Set<Investigation>();

    public DbSet<InvestigationNote> Notes => Set<InvestigationNote>();

    public DbSet<StatusChange> StatusChanges => Set<StatusChange>();

    public DbSet<SystemSetting> Settings => Set<SystemSetting>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite has no time zone support: store UTC, read back as UTC.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcNullableDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}

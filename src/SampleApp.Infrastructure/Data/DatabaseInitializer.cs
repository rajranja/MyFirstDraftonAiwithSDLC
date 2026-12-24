using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace SampleApp.Infrastructure.Data;

/// <summary>
/// Applies migrations and seeds dummy data, but only when <c>DataSettings:Environment</c> is <c>Dev</c>.
/// Everywhere else the schema changes through <c>dotnet ef database update</c>.
/// </summary>
public sealed class DatabaseInitializer
{
    private readonly AppDbContext _db;
    private readonly DatabaseSeeder _seeder;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DatabaseInitializer> _logger;

    public DatabaseInitializer(AppDbContext db, DatabaseSeeder seeder, IConfiguration configuration, ILogger<DatabaseInitializer> logger)
    {
        _db = db;
        _seeder = seeder;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (!string.Equals(_configuration["DataSettings:Environment"], "Dev", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation("Database initialisation skipped: not a Dev environment");
            return;
        }

        await _db.Database.MigrateAsync(cancellationToken);
        await _seeder.SeedAsync(cancellationToken);
    }
}

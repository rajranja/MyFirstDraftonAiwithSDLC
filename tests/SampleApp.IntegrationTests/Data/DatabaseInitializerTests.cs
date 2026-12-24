using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;

namespace SampleApp.IntegrationTests.Data;

public sealed class DatabaseInitializerTests
{
    private static DatabaseInitializer NewInitializer(AppDbContext context, string environment)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DataSettings:Environment"] = environment,
            ["Seed:DefaultPassword"] = "Test-Only-Passw0rd!",
        }).Build();
        var seeder = new DatabaseSeeder(context, new PasswordHasher<User>(), configuration, NullLogger<DatabaseSeeder>.Instance, TimeProvider.System);
        return new DatabaseInitializer(context, seeder, configuration, NullLogger<DatabaseInitializer>.Instance);
    }

    private static long TableCount(SqliteTestDb db)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'";
        return (long)command.ExecuteScalar()!;
    }

    [Theory]
    [InlineData("Dev")]
    [InlineData("dev")]
    public async Task InitializeAsync_DevFlag_AppliesMigrationsAndSeeds(string flag)
    {
        using var db = new SqliteTestDb(migrate: false);
        await using var context = db.CreateContext();

        await NewInitializer(context, flag).InitializeAsync();

        context.Database.GetPendingMigrations().Should().BeEmpty();
        (await context.Users.CountAsync()).Should().Be(3);
    }

    [Theory]
    [InlineData("Prod")]
    [InlineData("")]
    [InlineData("Development")]
    public async Task InitializeAsync_AnyOtherFlag_DoesNothing(string flag)
    {
        using var db = new SqliteTestDb(migrate: false);
        await using var context = db.CreateContext();

        await NewInitializer(context, flag).InitializeAsync();

        TableCount(db).Should().Be(0, "outside Dev, schema changes go through 'dotnet ef database update'");
    }

    [Fact]
    public async Task InitializeAsync_RunTwice_IsSafe()
    {
        using var db = new SqliteTestDb(migrate: false);
        await using var context = db.CreateContext();
        var initializer = NewInitializer(context, "Dev");

        await initializer.InitializeAsync();
        var act = () => initializer.InitializeAsync();

        await act.Should().NotThrowAsync();
        (await context.Users.CountAsync()).Should().Be(3);
    }
}

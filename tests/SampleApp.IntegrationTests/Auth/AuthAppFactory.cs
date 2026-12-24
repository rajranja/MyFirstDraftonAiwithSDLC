using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;

namespace SampleApp.IntegrationTests.Auth;

/// <summary>
/// A production-flag app (CSP and origin checks on) with the dummy users seeded and the probe endpoints added.
/// The seeded users are only used to sign in successfully; tests that fail logins or change state create their own users,
/// so lockouts never leak between tests.
/// </summary>
public sealed class AuthAppFactory : AppFactory, IAsyncLifetime
{
    // A throwaway test value, not a real credential.
    public const string Password = "Test-Only-Passw0rd!";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Seed:DefaultPassword", Password);
        builder.ConfigureTestServices(services =>
            services.AddControllers().AddApplicationPart(typeof(PolicyProbeController).Assembly));
    }

    public async Task InitializeAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync();
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    /// <summary>Creates a user with the shared test password and returns the user name.</summary>
    public async Task<string> CreateUserAsync(UserRole role = UserRole.FraudAnalyst, bool active = true)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = new User
        {
            UserName = $"u{Guid.NewGuid():N}"[..16],
            DisplayName = "Temp User",
            Role = role,
            IsActive = active,
            CreatedUtc = DateTime.UtcNow,
        };
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, Password);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.UserName;
    }

    public async Task UpdateUserAsync(string userName, Action<User> change)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.UserName == userName);
        change(user);
        await db.SaveChangesAsync();
    }
}

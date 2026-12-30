using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Admin;
using SampleApp.Core.Reports;
using SampleApp.Infrastructure.Reports;
using SampleApp.Core.Domain;
using SampleApp.Core.Investigations;
using SampleApp.Core.FraudRules;
using SampleApp.Core.Transactions;
using SampleApp.Core.Uploads;
using SampleApp.Core.Security;
using SampleApp.Infrastructure.Admin;
using SampleApp.Infrastructure.Data;
using SampleApp.Infrastructure.Investigations;
using SampleApp.Infrastructure.Security;
using SampleApp.Infrastructure.Transactions;

namespace SampleApp.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Default";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, string contentRootPath)
    {
        var connectionString = ResolveConnectionString(
            configuration.GetConnectionString(ConnectionStringName)
                ?? throw new InvalidOperationException($"Connection string 'ConnectionStrings:{ConnectionStringName}' is missing."),
            contentRootPath);

        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        services.Configure<LoginPolicyOptions>(configuration.GetSection(LoginPolicyOptions.SectionName));
        services.AddScoped<IUserAuthenticator, UserAuthenticator>();
        services.AddSingleton<FraudAnalyzer>();
        services.AddScoped<RuleRunner>();
        services.AddScoped<ITransactionService, TransactionService>();
        services.AddScoped<ITransactionImportService, TransactionImportService>();
        services.AddScoped<IInvestigationService, InvestigationService>();
        services.AddScoped<ICategoryAdminService, CategoryAdminService>();
        services.AddScoped<ISettingsAdminService, SettingsAdminService>();
        services.AddScoped<IRuleAdminService, RuleAdminService>();
        services.AddScoped<IUserAdminService, UserAdminService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<DatabaseSeeder>();
        services.AddScoped<DatabaseInitializer>();
        return services;
    }

    /// <summary>Runs <see cref="DatabaseInitializer"/> in its own scope (a no-op outside Dev).</summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DatabaseInitializer>().InitializeAsync(cancellationToken);
    }

    /// <summary>
    /// Relative file databases resolve against the content root, so the file lands in the same place whether the app
    /// runs, or <c>dotnet ef</c> runs from another folder. The parent folder is created when missing.
    /// The path comes from configuration, never from a request.
    /// </summary>
    private static string ResolveConnectionString(string connectionString, string contentRootPath)
    {
        var builder = new SqliteConnectionStringBuilder(connectionString);
        var isInMemory = builder.Mode == SqliteOpenMode.Memory
            || string.IsNullOrWhiteSpace(builder.DataSource)
            || builder.DataSource == ":memory:"
            || builder.DataSource.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
        if (isInMemory)
        {
            return builder.ToString();
        }

        if (!Path.IsPathRooted(builder.DataSource))
        {
            builder.DataSource = Path.GetFullPath(Path.Combine(contentRootPath, builder.DataSource));
        }

        var directory = Path.GetDirectoryName(builder.DataSource);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        return builder.ToString();
    }
}

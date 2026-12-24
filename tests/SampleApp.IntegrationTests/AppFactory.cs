using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace SampleApp.IntegrationTests;

public class AppFactory : WebApplicationFactory<Program>
{
    // A uniquely named shared in-memory database. The keeper connection stays open for the factory's lifetime,
    // otherwise SQLite drops the database. No test ever touches a database file.
    private readonly string _connectionString = $"Data Source=test-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
    private readonly SqliteConnection _keeper;

    public AppFactory()
    {
        _keeper = new SqliteConnection(_connectionString);
        _keeper.Open();
    }

    protected virtual string EnvironmentFlag => "Prod";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("DataSettings:Environment", EnvironmentFlag);
        builder.UseSetting("AllowedOrigins:Origins", "https://localhost, https://app.example.test:8443");
        builder.UseSetting("ConnectionStrings:Default", _connectionString);
    }

    public HttpClient CreateHttpsClient() =>
        CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _keeper.Dispose();
        }
    }
}

public sealed class DevAppFactory : AppFactory
{
    protected override string EnvironmentFlag => "Dev";
}

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace SampleApp.IntegrationTests;

public class AppFactory : WebApplicationFactory<Program>
{
    protected virtual string EnvironmentFlag => "Prod";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("DataSettings:Environment", EnvironmentFlag);
        builder.UseSetting("AllowedOrigins:Origins", "https://localhost, https://app.example.test:8443");
    }

    public HttpClient CreateHttpsClient() =>
        CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });
}

public sealed class DevAppFactory : AppFactory
{
    protected override string EnvironmentFlag => "Dev";
}

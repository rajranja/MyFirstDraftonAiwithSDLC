using SampleApp.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Infrastructure.Security;
using SampleApp.Web.Security;

var builder = WebApplication.CreateBuilder(args);

// Kestrel writes its own "Server" header after middleware has run, so it must be switched off here.
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

// Add services to the container.
builder.Services.AddControllersWithViews(options =>
        options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute())) // antiforgery on every state-changing request
    .AddSessionStateTempDataProvider();
builder.Services.AddAppAuthentication();
builder.Services.AddAppAuthorization();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment.ContentRootPath);
builder.Services.AddHttpContextAccessor();
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = ".SampleApp.Antiforgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
});
builder.Services.AddSingleton<OriginPolicy>();
builder.Services.AddSession(options =>
{
    options.Cookie.Name = ".SampleApp.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.IdleTimeout = TimeSpan.FromMinutes(30);
});

var app = builder.Build();

CurrentContext.Configure(app.Services.GetRequiredService<IHttpContextAccessor>());

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
// Must stay ahead of UseSession: its OnStarting callback has to run after the session's so the headers win.
app.UseMiddleware<ContentSecurityPolicyMiddleware>(); // before static files, routing and MVC
app.UseSession();
app.UseStaticFiles();
app.UseStatusCodePagesWithReExecute("/Home/Status", "?code={0}");

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

await app.Services.InitializeDatabaseAsync(); // migrates and seeds only when DataSettings:Environment is Dev

app.Run();

public partial class Program;

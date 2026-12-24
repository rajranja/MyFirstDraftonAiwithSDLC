using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using SampleApp.Core.Security;

namespace SampleApp.Web.Security;

public static class SecurityServiceCollectionExtensions
{
    public const string LoginPath = "/Account/Login";
    public const string AccessDeniedPath = "/Account/AccessDenied";

    /// <summary>Cookie authentication: Secure, HttpOnly, SameSite, session cookie, re-validated against the database each request.</summary>
    public static IServiceCollection AddAppAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = ".SampleApp.Auth";
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.IsEssential = true;
                options.LoginPath = LoginPath;
                options.AccessDeniedPath = AccessDeniedPath;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
                options.SlidingExpiration = true;
                options.Events = new CookieAuthenticationEvents
                {
                    OnValidatePrincipal = CookieSessionValidator.ValidateAsync,
                    OnRedirectToLogin = context => RedirectOrStatus(context.Request, context.Response, StatusCodes.Status401Unauthorized, context.RedirectUri),
                    OnRedirectToAccessDenied = context => RedirectOrStatus(context.Request, context.Response, StatusCodes.Status403Forbidden, context.RedirectUri),
                };
            });
        return services;
    }

    /// <summary>Authorize by default (fallback policy) plus one policy per <see cref="Permission"/>.</summary>
    public static IServiceCollection AddAppAuthorization(this IServiceCollection services)
    {
        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            foreach (var permission in Enum.GetValues<Permission>())
            {
                options.AddPolicy(PolicyNames.For(permission), policy =>
                    policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(permission)));
            }
        });
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        return services;
    }

    /// <summary>Browsers get a redirect; scripts and API clients (JSON or XHR) get the plain status code.</summary>
    private static Task RedirectOrStatus(HttpRequest request, HttpResponse response, int statusCode, string redirectUri)
    {
        if (IsApiRequest(request))
        {
            response.StatusCode = statusCode;
        }
        else
        {
            response.Redirect(redirectUri);
        }

        return Task.CompletedTask;
    }

    private static bool IsApiRequest(HttpRequest request) =>
        string.Equals(request.Headers.XRequestedWith, "XMLHttpRequest", StringComparison.OrdinalIgnoreCase)
        || request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);
}

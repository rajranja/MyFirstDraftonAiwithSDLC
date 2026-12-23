using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace SampleApp.Infrastructure.Security;

/// <summary>
/// Applies the mandatory security headers, the CSP and origin/CORS checks.
/// CSP and origin enforcement are skipped only when <c>DataSettings:Environment</c> is <c>Dev</c> (read from configuration).
/// Headers are written in <c>OnStarting</c> with the indexer so they win over session/antiforgery and never throw on duplicates.
/// </summary>
public sealed class ContentSecurityPolicyMiddleware
{
    private const string HstsValue = "max-age=31536000; includeSubDomains; preload";

    private readonly RequestDelegate _next;
    private readonly IConfiguration _configuration;
    private readonly OriginPolicy _origins;
    private readonly bool _isDev;
    private readonly string _cspTemplate;

    public ContentSecurityPolicyMiddleware(RequestDelegate next, IConfiguration configuration, OriginPolicy origins)
    {
        _next = next;
        _configuration = configuration;
        _origins = origins;
        _isDev = string.Equals(configuration["DataSettings:Environment"], "Dev", StringComparison.OrdinalIgnoreCase);
        _cspTemplate = string.Join(
            " ",
            configuration.GetSection("ContentSecurityPolicy").GetChildren().Select(c => c.Value).Where(v => !string.IsNullOrWhiteSpace(v)));
    }

    public async Task Invoke(HttpContext context)
    {
        // Registered before the session middleware so this callback runs last (OnStarting is LIFO) and the
        // headers below win over the Cache-Control/Pragma values that session and antiforgery write.
        context.Response.OnStarting(
            static state =>
            {
                var (ctx, self) = ((HttpContext, ContentSecurityPolicyMiddleware))state;
                self.ApplyHeaders(ctx.Response, CurrentContext.GetNonceOrTransient(ctx));
                return Task.CompletedTask;
            },
            (context, this));

        if (!_isDev)
        {
            if (HttpMethods.IsPost(context.Request.Method) && !IsPostOriginAllowed(context.Request))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            var origin = context.Request.Headers.Origin.ToString();
            if (_origins.IsAllowed(origin))
            {
                var headers = context.Response.Headers;
                headers["Access-Control-Allow-Origin"] = origin;
                headers["Access-Control-Allow-Headers"] = "Token, Content-Type, Authorization, X-Requested-With";
                headers["Access-Control-Allow-Methods"] = "GET, POST, PUT, DELETE";
                headers["Access-Control-Allow-Credentials"] = "true";
                headers["Vary"] = "Origin";
            }

            if (HttpMethods.IsOptions(context.Request.Method))
            {
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }
        }

        await _next(context);
    }

    /// <summary>
    /// A POST is rejected when an Origin or Referer header is present and not on the allowed list.
    /// Requests that carry neither are left to antiforgery validation.
    /// </summary>
    private bool IsPostOriginAllowed(HttpRequest request)
    {
        var origin = request.Headers.Origin.ToString();
        if (!string.IsNullOrEmpty(origin) && !_origins.IsAllowed(origin))
        {
            return false;
        }

        var referer = request.Headers.Referer.ToString();
        return string.IsNullOrEmpty(referer) || _origins.IsAllowedReferer(referer);
    }

    private void ApplyHeaders(HttpResponse response, string nonce)
    {
        var headers = response.Headers;
        if (!_isDev && _cspTemplate.Length > 0)
        {
            headers["Content-Security-Policy"] = string.Format(System.Globalization.CultureInfo.InvariantCulture, _cspTemplate, nonce);
        }

        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-XSS-Protection"] = "0";
        headers["Cache-Control"] = "no-cache, must-revalidate";
        headers["Pragma"] = "no-cache";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Strict-Transport-Security"] = HstsValue;
        headers.Remove("Server");
        headers.Remove("X-Powered-By");
    }
}

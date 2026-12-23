using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace SampleApp.Infrastructure.Security;

/// <summary>
/// Gives views and helpers access to the per-session CSP nonce. The accessor is assigned exactly once at startup.
/// The nonce is generated with <see cref="RandomNumberGenerator"/>, kept server-side in the session, and never logged.
/// </summary>
public static class CurrentContext
{
    public const string NonceSessionKey = "csp-nonce";
    private const int NonceBytes = 16;

    private static IHttpContextAccessor? _accessor;

    public static void Configure(IHttpContextAccessor accessor)
    {
        ArgumentNullException.ThrowIfNull(accessor);
        _accessor ??= accessor;
    }

    public static string GetNonce()
    {
        var context = _accessor?.HttpContext
            ?? throw new InvalidOperationException("CurrentContext is not configured or there is no active request.");
        return GetNonce(context);
    }

    /// <summary>
    /// Returns the session nonce if one already exists, otherwise a one-off random value that is not stored.
    /// Used when writing headers: it must never write to the session once the response is starting.
    /// </summary>
    public static string GetNonceOrTransient(HttpContext context)
    {
        var session = context.Features.Get<ISessionFeature>()?.Session;
        if (session is { IsAvailable: true } && session.GetString(NonceSessionKey) is { Length: > 0 } existing)
        {
            return existing;
        }

        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(NonceBytes));
    }

    public static string GetNonce(HttpContext context)
    {
        var session = context.Session;
        var nonce = session.GetString(NonceSessionKey);
        if (string.IsNullOrEmpty(nonce))
        {
            nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(NonceBytes));
            session.SetString(NonceSessionKey, nonce);
        }

        return nonce;
    }
}

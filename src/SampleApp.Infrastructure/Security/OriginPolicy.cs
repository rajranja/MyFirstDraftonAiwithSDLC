using Microsoft.Extensions.Configuration;

namespace SampleApp.Infrastructure.Security;

/// <summary>Exact scheme + host + port origin matching against <c>AllowedOrigins:Origins</c>.</summary>
public sealed class OriginPolicy
{
    private readonly HashSet<string> _allowed;

    public OriginPolicy(IConfiguration configuration)
    {
        var raw = configuration["AllowedOrigins:Origins"] ?? string.Empty;
        _allowed = raw
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Normalize)
            .Where(o => o is not null)
            .Select(o => o!)
            .ToHashSet(StringComparer.Ordinal);
    }

    public bool IsAllowed(string? origin) => Normalize(origin) is { } n && _allowed.Contains(n);

    /// <summary>Allowed when the value is a well-formed absolute URL whose origin is on the list.</summary>
    public bool IsAllowedReferer(string? referer) => IsAllowed(referer);

    private static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        return $"{uri.Scheme}://{uri.Host.ToLowerInvariant()}:{uri.Port}";
    }
}

using System.Security;
using System.Text.RegularExpressions;

namespace SampleApp.Infrastructure.Security;

/// <summary>
/// Central helper for the "path traversal" policy: every value that comes from a request (or from data stored from a request)
/// must pass one of these checks before it reaches <c>File.*</c>, <c>Directory.*</c>, <c>Path.Combine</c> and similar.
/// Behaviour follows the organisation reference (<c>~/.claude/reference/security/PathSecurity.cs</c>); only nullable annotations
/// and specific exception types were added so it compiles cleanly under nullable and warnings-as-errors.
/// </summary>
public static class PathSecurity
{
    // Identifiers must never contain path separators or traversal sequences: only letters, digits, dot, dash, underscore.
    private static readonly Regex SafeTokenPattern = new(@"^[a-zA-Z0-9_\-\.]+$", RegexOptions.Compiled);
    private static readonly Regex SafeTokenPatternSpace = new(@"^[a-zA-Z0-9_\-\. ]+$", RegexOptions.Compiled);

    /// <summary>For plain identifiers (session key, temp file name, GUID, encrypted id) that are later combined into a path.</summary>
    public static bool IsSafeToken(string? value, bool allowSpace = false)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (value.Contains("..", StringComparison.Ordinal) || value.Contains('/') || value.Contains('\\'))
        {
            return false;
        }

        return (allowSpace ? SafeTokenPatternSpace : SafeTokenPattern).IsMatch(value);
    }

    /// <summary>For values that are themselves full paths. Canonicalises first and optionally confines the result to <paramref name="allowedRoot"/>.</summary>
    public static bool IsSafePath(string? path, string? allowedRoot = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.Contains('\0'))
        {
            return false;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            return false;
        }

        // Belt and braces: reject a literal ".." in either the raw or the canonical form.
        if (path.Contains("..", StringComparison.Ordinal) || fullPath.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(allowedRoot))
        {
            string fullRoot;
            try
            {
                fullRoot = Path.GetFullPath(allowedRoot);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
            {
                return false;
            }

            if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
            {
                fullRoot += Path.DirectorySeparatorChar;
            }

            if (!fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>For a relative path under a root owned by another service: no absolute, UNC or ".." segments.</summary>
    public static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.Contains('\0'))
        {
            return false;
        }

        if (Path.IsPathRooted(path))
        {
            return false;
        }

        if (path.StartsWith("\\\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        return !path.Split('/', '\\').Any(segment => segment == "..");
    }

    /// <summary>Combines a trusted root with a user-supplied relative segment; throws if the result could escape the root.</summary>
    public static string CombineSafe(string root, string relativeSegment)
    {
        if (string.IsNullOrWhiteSpace(relativeSegment) || string.IsNullOrWhiteSpace(root))
        {
            throw new InvalidOperationException("Invalid path segment.");
        }

        if (Path.IsPathRooted(relativeSegment) || relativeSegment.Contains("..", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Invalid path segment.");
        }

        var fullRoot = Path.GetFullPath(root);
        var combined = Path.GetFullPath(Path.Combine(fullRoot, relativeSegment));
        var rootWithSeparator = fullRoot.EndsWith(Path.DirectorySeparatorChar) ? fullRoot : fullRoot + Path.DirectorySeparatorChar;

        if (!combined.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Invalid path segment.");
        }

        return combined;
    }
}

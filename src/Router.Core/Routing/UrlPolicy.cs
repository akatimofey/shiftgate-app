using System.Diagnostics.CodeAnalysis;

namespace ChromeUrlRouter.Core.Routing;

/// <summary>
/// Port of v0.3.1 Router.TryUrl: accepts one absolute http/https URL with a DNS, IPv4 or IPv6 host and no user info.
/// Whitespace, control characters, double quotes and backslashes are rejected before parsing, which also closes the
/// class of parser differences where Chrome treats '\' as '/'. The original string is what gets passed to Chrome.
/// </summary>
public static class UrlPolicy
{
    /// <summary>
    /// F11: longest accepted link. Windows limits a whole command line to 32,767 characters; the quoted chrome.exe
    /// path, the --user-data-dir argument and "--" need at most about 600 of them, so 32,000 always fits and a
    /// longer link is refused up front instead of failing inside CreateProcess.
    /// </summary>
    public const int MaxLength = 32_000;

    /// <summary>An http/https link that is refused only because of its length (for a precise message).</summary>
    public static bool IsTooLong(string? raw) =>
        raw is not null
        && raw.Length > MaxLength
        && (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    public static bool TryParse(string? raw, [NotNullWhen(true)] out Uri? url)
    {
        url = null;
        if (string.IsNullOrWhiteSpace(raw)
            || raw.Length > MaxLength            || raw.Any(ch => char.IsControl(ch) || char.IsWhiteSpace(ch) || ch == '"' || ch == '\\'))
        {
            return false;
        }

        if (!Uri.TryCreate(raw, UriKind.Absolute, out var candidate)
            || (candidate.Scheme != Uri.UriSchemeHttp && candidate.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(candidate.Host)
            || !string.IsNullOrEmpty(candidate.UserInfo)
            || candidate.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
        {
            return false;
        }

        url = candidate;
        return true;
    }
}

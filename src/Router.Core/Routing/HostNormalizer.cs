using System.Globalization;

namespace ChromeUrlRouter.Core.Routing;

/// <summary>Host comparison rules of v0.3.1 (Router.Norm / Router.Matches).</summary>
public static class HostNormalizer
{
    private static readonly IdnMapping Idn = new();

    /// <summary>
    /// Removes trailing dots, converts an internationalized (Unicode) name to its ASCII punycode form and lowercases
    /// with the invariant culture. Request hosts already arrive as punycode (<see cref="Uri.IdnHost"/>); the IDN step
    /// fixes F8: a Unicode rule domain typed into config.json by hand used to pass validation but never match.
    /// A name that cannot be converted stays as it is and therefore never matches (fail closed: the link asks).
    /// </summary>
    public static string Normalize(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        string trimmed = host.TrimEnd('.');
        if (trimmed.Any(ch => ch > 127))
        {
            try
            {
                trimmed = Idn.GetAscii(trimmed);
            }
            catch (ArgumentException)
            {
                // Not a valid IDN; left unconverted.
            }
        }

        return trimmed.ToLowerInvariant();
    }

    /// <summary>True when <paramref name="host"/> equals <paramref name="domain"/> or is a subdomain at a DNS label boundary.
    /// Both arguments must already be normalized.</summary>
    public static bool Matches(string host, string domain)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(domain);
        return host == domain || host.EndsWith("." + domain, StringComparison.Ordinal);
    }
}

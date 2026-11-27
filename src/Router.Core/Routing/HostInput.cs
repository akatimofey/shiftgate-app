using System.Diagnostics.CodeAnalysis;

namespace ChromeUrlRouter.Core.Routing;

/// <summary>
/// Port of v0.3.1 Router.NormalizeInput (rule editor input): a pasted http/https URL is reduced to its punycode host;
/// a bare hostname must be ASCII (punycode) letters, digits, dots and hyphens with at least one inner dot.
/// </summary>
public static class HostInput
{
    public static bool TryNormalize(string? input, [NotNullWhen(true)] out string? host)
    {
        host = null;
        string value = (input ?? string.Empty).Trim();
        if (value.Contains("://", StringComparison.Ordinal))
        {
            if (!UrlPolicy.TryParse(value, out var url) || url.HostNameType != UriHostNameType.Dns)
            {
                return false;
            }

            value = url.IdnHost;
        }
        else if (value.Any(ch => ch > 127))
        {
            // As in v0.3.1 (N04): a bare Unicode name is refused; pasting a link gives its punycode host.
            return false;
        }

        value = HostNormalizer.Normalize(value);
        if (Uri.CheckHostName(value) != UriHostNameType.Dns
            || value.IndexOf('.', StringComparison.Ordinal) < 1
            || value.Any(ch => ch > 127 || !(char.IsLetterOrDigit(ch) || ch == '.' || ch == '-')))
        {
            return false;
        }

        host = value;
        return true;
    }
}

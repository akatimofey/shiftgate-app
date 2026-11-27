namespace ChromeUrlRouter.Core.Routing;

/// <summary>
/// Microsoft Defender for Office 365 Safe Links wrappers. A wrapped link is always passed to Chrome unchanged, so
/// Safe Links still checks it. Routing (docs/configuration.md, Microsoft Safe Links): the profile is chosen by the rules for
/// the wrapped address (<see cref="TryGetRoutableDestination"/>); without a usable one the link asks. Rules for the
/// wrapper host itself never apply. Two forms are recognized:
/// Outlook: <c>https://*.safelinks.protection.outlook.com/?url=...</c>;
/// Teams:   <c>https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/.../atp-safelinks.html?url=...</c>.
/// <see cref="TryGetDestination"/> reads the wrapped address (chooser, history, routing). It is never opened itself.
/// </summary>
public static class SafeLinks
{
    public const string OutlookDomain = "safelinks.protection.outlook.com";

    public const string TeamsHost = "teams.public.onecdn.static.microsoft";

    public const string TeamsPathPrefix = "/evergreen-assets/safelinks/";

    public static bool IsWrapper(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        string host = HostNormalizer.Normalize(url.IdnHost);
        return HostNormalizer.Matches(host, OutlookDomain)
            || (host == TeamsHost && url.AbsolutePath.StartsWith(TeamsPathPrefix, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The wrapped http/https address, when the wrapper carries exactly one valid <c>url</c> parameter.</summary>
    public static bool TryGetDestination(Uri url, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? destination)
    {
        destination = null;
        if (!IsWrapper(url))
        {
            return false;
        }

        // Use original query spelling so malformed escapes cannot be repaired during URI normalization.
        var query = url.OriginalString.AsSpan();
        int fragment = query.IndexOf('#');
        if (fragment >= 0)
        {
            query = query[..fragment];
        }

        int question = query.IndexOf('?');
        if (question < 0)
        {
            return false;
        }

        query = query[(question + 1)..];
        string? value = null;
        foreach (Range segment in query.Split('&'))
        {
            var pair = query[segment];
            int equals = pair.IndexOf('=');
            var key = equals < 0 ? pair : pair[..equals];
            if (!key.Equals("url", StringComparison.OrdinalIgnoreCase)
                && (key.IndexOf('%') < 0 || !string.Equals(Unescape(key), "url", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (value is not null || equals < 0)
            {
                return false;
            }

            value = Unescape(pair[(equals + 1)..]);
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }
        }

        return UrlPolicy.TryParse(value, out destination);
    }

    /// <summary>
    /// The wrapped address when it may decide the profile: a valid http/https DNS link that is not itself a Safe Links
    /// wrapper and does not look like another domain. Otherwise false, and the link asks.
    /// </summary>
    public static bool TryGetRoutableDestination(Uri url, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? destination)
    {
        if (TryGetDestination(url, out var candidate)
            && candidate.HostNameType == UriHostNameType.Dns
            && !IsWrapper(candidate)
            && !HostSafety.Analyze(candidate).IsLookalike)
        {
            destination = candidate;
            return true;
        }

        destination = null;
        return false;
    }

    private static string? Unescape(ReadOnlySpan<char> text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '%')
            {
                continue;
            }

            if (i + 2 >= text.Length || !Uri.IsHexDigit(text[i + 1]) || !Uri.IsHexDigit(text[i + 2]))
            {
                return null;
            }

            i += 2;
        }

        return Uri.UnescapeDataString(text.ToString());
    }
}

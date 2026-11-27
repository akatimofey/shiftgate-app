namespace ChromeUrlRouter.Core.Routing;

/// <summary>How a Link History entry was stored. Entries written before the privacy option are <see cref="Full"/>.</summary>
public enum HistoryEntryKind
{
    /// <summary>The link exactly as it was passed to Chrome.</summary>
    Full,

    /// <summary>Scheme, host, port and path only: query, fragment and user info were removed before saving.</summary>
    Sanitized,

    /// <summary>A Safe Links wrapper: only the verified destination host was saved. It can be neither opened nor copied.</summary>
    SafeLinkMetadata,
}

/// <summary>What Link History saves for one opened link. <see cref="Value"/> is a URL, or a host for metadata entries.</summary>
public readonly record struct HistoryRecord(HistoryEntryKind Kind, string Value);

/// <summary>
/// "Remove sensitive URL data" for Link History (FR-19): a pure, deterministic transformation of the link that is
/// about to be saved. It never affects what Chrome receives (always the original link) or how the link is routed.
/// Everything after the path is removed, whatever the parameter names are: the query, the fragment and user info.
/// Scheme, host, a non-default port and the path stay, so the result is not anonymous (host and path can still say
/// a lot). No network access, no unshortening, no Safe Links unwrapping into an openable link.
/// </summary>
public static class HistoryUrlSanitizer
{
    /// <summary>
    /// The entry to save for <paramref name="rawUrl"/>. False means "save nothing": the link is not a valid router link
    /// (<see cref="UrlPolicy"/>), it cannot be sanitized safely, or it is a Safe Links wrapper without a verifiable
    /// destination. With <paramref name="removeSensitiveData"/> off the link is saved unchanged, as before.
    /// </summary>
    public static bool TryPrepare(string? rawUrl, bool removeSensitiveData, out HistoryRecord record)
    {
        record = default;
        if (!UrlPolicy.TryParse(rawUrl, out var url))
        {
            return false;
        }

        if (!removeSensitiveData)
        {
            record = new HistoryRecord(HistoryEntryKind.Full, url.OriginalString);
            return true;
        }

        if (SafeLinks.IsWrapper(url))
        {
            // Neither the wrapper nor the wrapped address is kept: both carry the full destination. Only a destination
            // host that routing would also trust (DNS, not nested, not a lookalike) is saved as metadata.
            if (!SafeLinks.TryGetRoutableDestination(url, out var destination))
            {
                return false;
            }

            string host = HostNormalizer.Normalize(destination.IdnHost);
            if (host.Length == 0)
            {
                return false;
            }

            record = new HistoryRecord(HistoryEntryKind.SafeLinkMetadata, host);
            return true;
        }

        // UrlPolicy rejects whitespace, quotes and backslashes, so '?' and '#' can only start a query or a fragment,
        // and user info was rejected already. Without them there is nothing to remove: keep the link as it was.
        if (url.OriginalString.AsSpan().IndexOfAny('?', '#') < 0)
        {
            record = new HistoryRecord(HistoryEntryKind.Full, url.OriginalString);
            return true;
        }

        if (!TrySanitize(url, out string? sanitized))
        {
            return false;
        }

        record = new HistoryRecord(HistoryEntryKind.Sanitized, sanitized);
        return true;
    }

    /// <summary>Scheme, host, non-default port and path of a parsed link; false when the result is not a valid router link.</summary>
    private static bool TrySanitize(Uri url, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? sanitized)
    {
        sanitized = null;
        string candidate;
        try
        {
            // SchemeAndServer is scheme, host and port (the default port is omitted); UserInfo, Query and Fragment are
            // not requested, so they cannot end up in the result.
            candidate = url.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UriFormatException)
        {
            return false;
        }

        if (!UrlPolicy.TryParse(candidate, out var check)
            || check.Query.Length > 0
            || check.Fragment.Length > 0
            || check.UserInfo.Length > 0
            || !string.Equals(check.IdnHost, url.IdnHost, StringComparison.OrdinalIgnoreCase)
            || check.Port != url.Port)
        {
            return false;
        }

        sanitized = candidate;
        return true;
    }
}

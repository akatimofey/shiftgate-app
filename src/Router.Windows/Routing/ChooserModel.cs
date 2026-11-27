using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Windows.Routing;

/// <summary>One profile button in the chooser. <see cref="Key"/> is "1".."9" or empty after the ninth profile.</summary>
public sealed record ChooserItem(string Id, string Name, string Color, string Initial, string Key);

/// <summary>
/// Everything the chooser shows, computed without UI types so it is unit tested (the WinUI view only renders it).
/// </summary>
public sealed record ChooserModel(
    IReadOnlyList<ChooserItem> Items,
    HostSafetyInfo Safety,
    string Address,
    bool HasHiddenQuery,
    bool CanRemember,
    HostSafetyInfo? Destination = null,
    string? DestinationAddress = null,
    string? RememberHost = null)
{
    /// <summary>Host to show first: the Safe Links destination when known, otherwise the link's own host.</summary>
    public string DisplayHost => Destination?.AsciiHost ?? Safety.AsciiHost;

    /// <summary>Look-alike warning for the link or for the address wrapped by Safe Links.</summary>
    public bool IsLookalike => Safety.IsLookalike || Destination?.IsLookalike == true;

    /// <summary>Maximum number of profiles reachable with number keys.</summary>
    public const int MaxKeys = 9;

    public static ChooserModel Create(RouterConfiguration configuration, Uri url)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(url);

        var items = configuration.Profiles
            .Where(p => !p.Archived)
            .Select((p, index) => new ChooserItem(
                p.Id,
                p.Name,
                p.Color,
                InitialOf(p.Name),
                index < MaxKeys ? (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty))
            .ToArray();

        var safety = HostSafety.Analyze(url);
        string address = AddressOf(url, safety);
        bool hiddenQuery = url.Query.Length > 0 || url.Fragment.Length > 0;
        // Host for "Always open … in" / "Pin link": the link's own host, or for Safe Links the wrapped address
        // (the same host that decides the profile next time, see SafeLinks.TryGetRoutableDestination).
        string? rememberHost = null;
        if (safety.IsSafeLinks)
        {
            if (SafeLinks.TryGetRoutableDestination(url, out var routable) && HostInput.TryNormalize(routable.IdnHost, out var wrappedHost))
            {
                rememberHost = wrappedHost;
            }
        }
        else if (!safety.IsLookalike && url.HostNameType == UriHostNameType.Dns && HostInput.TryNormalize(safety.AsciiHost, out var ownHost))
        {
            rememberHost = ownHost;
        }

        bool canRemember = rememberHost is not null;

        // Safe Links: show where the link goes (display only; Chrome still gets the wrapped link and Safe Links checks it).
        HostSafetyInfo? destination = null;
        string? destinationAddress = null;
        if (SafeLinks.TryGetDestination(url, out var target))
        {
            destination = HostSafety.Analyze(target);
            destinationAddress = AddressOf(target, destination);
            hiddenQuery = target.Query.Length > 0 || target.Fragment.Length > 0;
        }

        return new ChooserModel(items, safety, address, hiddenQuery, canRemember, destination, destinationAddress, rememberHost);
    }

    /// <summary>Profile chosen by a number key, or null.</summary>
    public ChooserItem? ItemForKey(int number) =>
        number >= 1 && number <= Math.Min(Items.Count, MaxKeys) ? Items[number - 1] : null;

    /// <summary>
    /// Shortens a long host in the middle: the beginning stays readable and the last two labels (the part that tells
    /// "microsoft.com.example.net" from "microsoft.com") always stay visible. When even those do not fit, the host is
    /// shortened from the left as before.
    /// </summary>
    public static string HostMiddle(string host, int maxChars)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (maxChars < 2 || host.Length <= maxChars)
        {
            return host;
        }

        string[] labels = host.Split('.');
        string tail = labels.Length >= 2 ? labels[^2] + "." + labels[^1] : host;
        int head = maxChars - 1 - tail.Length;
        return head < 4 ? HostTail(host, maxChars) : host[..head] + "…" + tail;
    }

    private static string AddressOf(Uri url, HostSafetyInfo safety) =>
        url.Scheme + "://" + safety.AsciiHost + (url.IsDefaultPort ? string.Empty : ":" + url.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)) + url.AbsolutePath;

    /// <summary>
    /// Shortens a long host from the left so the end of the domain, which tells a look-alike apart, stays visible.
    /// </summary>
    public static string HostTail(string host, int maxChars)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (maxChars < 2 || host.Length <= maxChars)
        {
            return host;
        }

        return "…" + host[^(maxChars - 1)..];
    }

    private static string InitialOf(string name)
    {
        var first = name.EnumerateRunes().FirstOrDefault(r => System.Text.Rune.IsLetterOrDigit(r));
        return first.Value == 0 ? "?" : first.ToString().ToUpperInvariant();
    }
}

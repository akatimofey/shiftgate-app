using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;

namespace ChromeUrlRouter.Core.Routing;

/// <summary>Port of v0.3.1 Router.Resolve: decides the profile for a URL without opening anything.</summary>
public static class RuleEngine
{
    /// <summary>Microsoft Defender for Office 365 Safe Links (Outlook form); see <see cref="SafeLinks"/>.</summary>
    public const string SafeLinksDomain = SafeLinks.OutlookDomain;

    /// <summary>
    /// Returns a non-archived profile ID or <see cref="ProfileIds.Ask"/>. Only the host takes part (path, query and
    /// fragment are ignored). The longest matching rule domain wins; Exact matches the host only. Archived or missing
    /// targets fall back to Ask, never to another profile.
    /// </summary>
    public static string Resolve(RouterConfiguration configuration, Uri url)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(url);

        return Decide(configuration, url).ActiveProfile?.Id ?? ProfileIds.Ask;
    }

    internal static RouteDecision Decide(RouterConfiguration configuration, Uri url)
    {
        // Safe Links (Outlook and Teams forms): the wrapped address decides; without a usable one the link asks.
        // Chrome still receives the original link, so Safe Links checks it.
        bool viaSafeLinks = SafeLinks.IsWrapper(url);
        if (viaSafeLinks)
        {
            if (!SafeLinks.TryGetRoutableDestination(url, out var destination))
            {
                return new RouteDecision(null, null, SafeLinksStatus.Unroutable);
            }

            url = destination;
        }

        string host = HostNormalizer.Normalize(url.IdnHost);
        var rule = FindRule(configuration, host);
        var profile = configuration.FindProfile(rule is null ? configuration.DefaultTarget : rule.Target);
        return new RouteDecision(rule, profile, viaSafeLinks ? SafeLinksStatus.Routed : SafeLinksStatus.None);
    }

    /// <summary>The longest matching rule for a normalized host, or null. Safe Links is not considered here.</summary>
    public static RoutingRule? FindRule(RouterConfiguration configuration, string normalizedHost)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(normalizedHost);
        RoutingRule? best = null;
        int bestLength = -1;
        foreach (var rule in configuration.Rules)
        {
            string domain = HostNormalizer.Normalize(rule.Domain);
            bool matches = rule.Scope == MatchScope.Exact ? normalizedHost == domain : HostNormalizer.Matches(normalizedHost, domain);
            if (matches && domain.Length > bestLength)
            {
                best = rule;
                bestLength = domain.Length;
            }
        }

        return best;
    }

    /// <summary>True only for the ID of an existing, non-archived profile ("Ask" is not a profile).</summary>
    public static bool IsActiveProfile(RouterConfiguration configuration, string? id)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.FindProfile(id) is { Archived: false };
    }

    /// <summary>The ID itself when it names a non-archived profile, otherwise Ask.</summary>
    public static string ActiveTarget(RouterConfiguration configuration, string? id)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var profile = configuration.FindProfile(id);
        return profile is not null && !profile.Archived ? profile.Id : ProfileIds.Ask;
    }
}

internal enum SafeLinksStatus
{
    None,
    Routed,
    Unroutable,
}

internal readonly record struct RouteDecision(RoutingRule? Rule, BrowserProfile? Profile, SafeLinksStatus SafeLinks)
{
    public BrowserProfile? ActiveProfile => Profile is { Archived: false } ? Profile : null;
}

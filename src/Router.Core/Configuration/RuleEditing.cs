using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Core.Configuration;

/// <summary>Rule changes made outside the full editor (FR-18: "Always open … in" from the chooser).</summary>
public static class RuleEditing
{
    /// <summary>
    /// Adds or replaces an Exact rule for <paramref name="host"/> pointing to an active profile.
    /// Returns null when the host is not an acceptable rule domain or the profile is not active.
    /// </summary>
    public static RouterConfiguration? SetExactRule(RouterConfiguration configuration, string host, string profileId)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!HostInput.TryNormalize(host, out var domain) || !RuleEngine.IsActiveProfile(configuration, profileId))
        {
            return null;
        }

        var rule = new RoutingRule(domain, profileId, MatchScope.Exact);
        var rules = configuration.Rules.Where(r => HostNormalizer.Normalize(r.Domain) != domain).ToList();
        rules.Insert(0, rule);
        var updated = configuration with { Rules = rules };
        ConfigValidator.Validate(updated);
        return updated;
    }
}

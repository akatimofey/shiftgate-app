using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Windows.Settings;

/// <summary>Search and profile filter of the rules list (Settings, FR-05), independent of the UI.</summary>
public static class RuleFilter
{
    public const string AllProfiles = "*";

    /// <param name="query">Text matched against the domain and the target profile name, ignoring case.</param>
    /// <param name="profileId"><see cref="AllProfiles"/> or a profile ID (or "Ask").</param>
    /// <param name="askName">Display name of "Ask" in the current language, for searching.</param>
    public static IReadOnlyList<RoutingRule> Apply(RouterConfiguration configuration, string? query, string profileId, string askName)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        string q = (query ?? string.Empty).Trim();
        return configuration.Rules.Where(rule =>
        {
            if (profileId != AllProfiles && rule.Target != profileId)
            {
                return false;
            }

            if (q.Length == 0)
            {
                return true;
            }

            string targetName = configuration.FindProfile(rule.Target)?.Name ?? askName;
            return rule.Domain.Contains(q, StringComparison.OrdinalIgnoreCase)
                || HostNormalizer.Normalize(rule.Domain).Contains(q, StringComparison.OrdinalIgnoreCase)
                || targetName.Contains(q, StringComparison.OrdinalIgnoreCase);
        }).ToArray();
    }

    /// <summary>Number of rules that point to a profile.</summary>
    public static int CountFor(RouterConfiguration configuration, string profileId)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.Rules.Count(r => r.Target == profileId);
    }
}

using ChromeUrlRouter.Core.Configuration;

namespace ChromeUrlRouter.Core.Routing;

public enum RouteExplanationKind
{
    /// <summary>Nothing entered yet.</summary>
    Empty,

    /// <summary>Not an acceptable http/https link.</summary>
    Invalid,

    /// <summary>Microsoft Safe Links without a usable wrapped address: asks.</summary>
    SafeLinks,

    /// <summary>The chooser would be shown.</summary>
    Ask,

    /// <summary>Opens directly in <see cref="RouteExplanation.Profile"/>.</summary>
    Profile,
}

/// <param name="Kind">The decision.</param>
/// <param name="MatchedRule">The rule that decided, or null when the default for unknown links applied.</param>
/// <param name="Profile">The target profile when it exists (also for an archived target).</param>
/// <param name="ViaSafeLinks">The decision was made for the address wrapped by Safe Links.</param>
public sealed record RouteExplanation(RouteExplanationKind Kind, RoutingRule? MatchedRule, BrowserProfile? Profile, bool ViaSafeLinks = false);

/// <summary>
/// "Test a link" in Settings (FR-05): the same decision as <see cref="RuleEngine.Resolve"/>, plus why.
/// A dry run: nothing is opened.
/// </summary>
public static class RouteExplainer
{
    public static RouteExplanation Explain(RouterConfiguration configuration, string? rawUrl)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return new RouteExplanation(RouteExplanationKind.Empty, null, null);
        }

        if (!UrlPolicy.TryParse(rawUrl.Trim(), out var url))
        {
            return new RouteExplanation(RouteExplanationKind.Invalid, null, null);
        }

        var decision = RuleEngine.Decide(configuration, url);
        if (decision.SafeLinks == SafeLinksStatus.Unroutable)
        {
            return new RouteExplanation(RouteExplanationKind.SafeLinks, null, null);
        }

        var kind = decision.ActiveProfile is null ? RouteExplanationKind.Ask : RouteExplanationKind.Profile;
        return new RouteExplanation(kind, decision.Rule, decision.Profile, decision.SafeLinks == SafeLinksStatus.Routed);
    }
}

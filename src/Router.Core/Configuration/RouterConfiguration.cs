namespace ChromeUrlRouter.Core.Configuration;

/// <summary>How a rule domain is compared with the URL host.</summary>
public enum MatchScope
{
    /// <summary>The domain itself and every subdomain (DNS label boundary). Legacy rules without scope use this.</summary>
    Subdomains,

    /// <summary>Only this exact host.</summary>
    Exact,
}

/// <summary>A routing rule. <see cref="Domain"/> is kept as stored; comparisons use <see cref="Routing.HostNormalizer"/>.</summary>
public sealed record RoutingRule(string Domain, string Target, MatchScope Scope);

/// <summary>A Chrome environment. <see cref="Id"/> is permanent; <see cref="Name"/> and <see cref="Color"/> are editable.</summary>
/// <param name="Locked">Schema 4 profile lock: a locked profile cannot be renamed, archived or removed. Personal is always locked.</param>
/// <param name="DataDirectory">Schema 4, clients only: readable folder name under %LOCALAPPDATA%\Google chosen at creation
/// (for example "Chrome-JustTest"); null means the ID-based folder. Never changes after creation.</param>
public sealed record BrowserProfile(string Id, string Name, string Color, bool Archived, bool Locked = false, string? DataDirectory = null);

/// <summary>
/// A validated configuration (schema <see cref="ConfigSchema.Current"/>). Instances come from <see cref="ConfigJson.Parse"/>
/// or from <see cref="Profiles.ProfileLifecycle"/>; <see cref="ConfigJson.Serialize"/> validates again before writing.
/// </summary>
public sealed record RouterConfiguration(
    string DefaultTarget,
    IReadOnlyList<RoutingRule> Rules,
    IReadOnlyList<BrowserProfile> Profiles)
{
    public int SchemaVersion => ConfigSchema.Current;

    public BrowserProfile? FindProfile(string? id) => Profiles.FirstOrDefault(p => p.Id == id);
}

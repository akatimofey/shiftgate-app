using System.Text.RegularExpressions;
using ChromeUrlRouter.Core.Profiles;
using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Core.Configuration;

/// <summary>
/// Schema 4 rules: Personal must exist, keep its name, is never archived and never has a data folder; any locked
/// profile is not archived; profile IDs are unique ignoring letter case (they are folder and file names); a data folder
/// must be a valid, unique (ignoring case) "Chrome-..." name, so no two profiles share a Chrome directory and Chrome
/// cannot be pointed anywhere else; a named profile ID must carry its data folder. Throws <see cref="ConfigException"/>.
/// </summary>
public static partial class ConfigValidator
{
    public const int MaxProfileNameLength = 60;

    public const string ExactScope = "Exact";

    public const string SubdomainsScope = "Subdomains";

    /// <summary>Validates a configuration built in memory (for example after profile edits).</summary>
    public static void Validate(RouterConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        Validate(ConfigJson.ToDto(configuration));
    }

    /// <summary>True for "Ask" and for IDs of profiles present in the configuration (archived included).</summary>
    public static bool IsChoice(RouterConfiguration configuration, string? id)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return id == ProfileIds.Ask || configuration.FindProfile(id) is not null;
    }

    public static bool IsValidColor(string? color) => color is not null && ColorRegex().IsMatch(color);

    internal static void Validate(ConfigDto? c)
    {
        if (c is null || c.SchemaVersion != ConfigSchema.Current || c.Profiles is null || c.Rules is null)
        {
            throw new ConfigException(ConfigErrorKind.InvalidStructure);
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var idsIgnoringCase = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in c.Profiles)
        {
            if (p is null
                || !ProfileIds.IsKnownFormat(p.Id)
                || !ids.Add(p.Id!)
                || !idsIgnoringCase.Add(p.Id!)
                || string.IsNullOrWhiteSpace(p.Name)
                || p.Name != p.Name.Trim()
                || p.Name.Length > MaxProfileNameLength
                || p.Name.Any(char.IsControl)
                || string.Equals(p.Name, ProfileIds.Ask, StringComparison.OrdinalIgnoreCase)
                || !names.Add(p.Name)
                || !IsValidColor(p.Color)
                || ((p.Id == ProfileIds.Personal || p.Locked) && p.Archived)
                || (p.Id == ProfileIds.Personal && p.Name != ProfileIds.Personal)
                || (p.DataDirectory is null && ProfileStorage.RequiresDataDirectory(p.Id))
                || (p.DataDirectory is not null && (!ProfileStorage.AcceptsDataDirectory(p.Id) || !ProfileStorage.IsValidClientFolder(p.DataDirectory) || !folders.Add(p.DataDirectory))))
            {
                throw new ConfigException(ConfigErrorKind.InvalidProfile);
            }
        }

        if (!ids.Contains(ProfileIds.Personal) || !IsChoice(ids, c.DefaultTarget))
        {
            throw new ConfigException(ConfigErrorKind.InvalidDefaultOrMissingProtectedProfile);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in c.Rules)
        {
            if (r is null
                || string.IsNullOrWhiteSpace(r.Domain)
                || !IsChoice(ids, r.Target)
                || Uri.CheckHostName(r.Domain) != UriHostNameType.Dns
                || r.Domain.IndexOf('.', StringComparison.Ordinal) < 1
                || (r.Scope is not null && r.Scope != ExactScope && r.Scope != SubdomainsScope)
                || !seen.Add(HostNormalizer.Normalize(r.Domain)))
            {
                throw new ConfigException(ConfigErrorKind.InvalidRule);
            }
        }
    }

    private static bool IsChoice(HashSet<string> profileIds, string? id) =>
        id == ProfileIds.Ask || (id is not null && profileIds.Contains(id));

    [GeneratedRegex(@"\A#[0-9a-fA-F]{6}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ColorRegex();
}

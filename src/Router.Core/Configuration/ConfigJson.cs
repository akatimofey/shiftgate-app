using System.Text.Json;
using ChromeUrlRouter.Core.Profiles;

namespace ChromeUrlRouter.Core.Configuration;

/// <summary>
/// Reads and writes config.json text. Pure: no file access (the Windows layer owns files, locking and backups).
/// Parse = deserialize → validate. Only schema 4 is accepted; earlier schemas (private v0.1-v0.4 builds) are rejected
/// as invalid structure, nothing is migrated.
/// </summary>
public static class ConfigJson
{
    /// <summary>JavaScriptSerializer.MaxJsonLength default used by v0.3.1; longer input is rejected (parity).</summary>
    public const int MaxLength = 2_097_152;

    /// <exception cref="ConfigException">The text is not an acceptable configuration.</exception>
    public static RouterConfiguration Parse(string json)
    {
        var dto = Deserialize(json);
        ConfigValidator.Validate(dto);
        return ToDomain(dto!);
    }

    /// <summary>Validates and serializes as schema 4.</summary>
    /// <exception cref="ConfigException">The configuration is invalid; nothing should be written.</exception>
    public static string Serialize(RouterConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var dto = ToDto(configuration);
        ConfigValidator.Validate(dto);
        string json = JsonSerializer.Serialize(dto, ConfigJsonContext.Default.ConfigDto);
        EnsureReadableLength(json);
        return json;
    }

    /// <summary>The schemaVersion stored in the text (0 when absent), or null when the text is not readable JSON.</summary>
    public static int? ReadSchemaVersion(string json)
    {
        try
        {
            return Deserialize(json)?.SchemaVersion;
        }
        catch (ConfigException)
        {
            return null;
        }
    }

    internal static ConfigDto? Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        EnsureReadableLength(json);

        try
        {
            return JsonSerializer.Deserialize(json, ConfigJsonContext.Default.ConfigDto);
        }
        catch (JsonException ex)
        {
            throw new ConfigException(ConfigErrorKind.Malformed, ex);
        }
    }

    private static void EnsureReadableLength(string json)
    {
        if (json.Length > MaxLength)
        {
            throw new ConfigException(ConfigErrorKind.TooLarge);
        }
    }

    internal static RouterConfiguration ToDomain(ConfigDto c) => new(
        c.DefaultTarget!,
        c.Rules!.Select(r => new RoutingRule(
            r!.Domain!,
            r.Target!,
            r.Scope == ConfigValidator.ExactScope ? MatchScope.Exact : MatchScope.Subdomains)).ToArray(),
        c.Profiles!.Select(p => new BrowserProfile(p!.Id!, p.Name!, p.Color!, p.Archived, p.Id == ProfileIds.Personal || p.Locked, p.DataDirectory)).ToArray());

    // A missing legacy scope is written back as "Subdomains": same behaviour, and what the v0.3.1 editor writes too.
    internal static ConfigDto ToDto(RouterConfiguration c) => new()
    {
        SchemaVersion = ConfigSchema.Current,
        DefaultTarget = c.DefaultTarget,
        Rules = c.Rules.Select(r => r is null ? null : new RuleDto
        {
            Domain = r.Domain,
            Target = r.Target,
            Scope = r.Scope == MatchScope.Exact ? ConfigValidator.ExactScope : ConfigValidator.SubdomainsScope,
        }).ToArray(),
        Profiles = c.Profiles.Select(p => p is null ? null : new ProfileDto
        {
            Id = p.Id,
            Name = p.Name,
            Color = p.Color,
            Archived = p.Archived,
            Locked = p.Id == ProfileIds.Personal || p.Locked,
            DataDirectory = p.DataDirectory,
        }).ToArray(),
    };
}

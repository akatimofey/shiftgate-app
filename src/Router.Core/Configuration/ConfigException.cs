namespace ChromeUrlRouter.Core.Configuration;

/// <summary>Why a configuration was rejected. Never carries file content, domains or URLs.</summary>
public enum ConfigErrorKind
{
    /// <summary>Not valid JSON for the schema (syntax, comments, trailing commas, wrong value types).</summary>
    Malformed,

    /// <summary>Longer than <see cref="ConfigJson.MaxLength"/> characters (legacy JavaScriptSerializer limit).</summary>
    TooLarge,

    /// <summary>Null document, unsupported schemaVersion, or missing profiles/rules arrays.</summary>
    InvalidStructure,

    /// <summary>A profile has an unknown ID, duplicate ID, name or data folder, invalid name, color or folder, or a locked profile is archived.</summary>
    InvalidProfile,

    /// <summary>Personal is missing, or defaultTarget is neither Ask nor an existing profile.</summary>
    InvalidDefaultOrMissingProtectedProfile,

    /// <summary>A rule has an invalid or duplicate domain, unknown target or unknown scope.</summary>
    InvalidRule,
}

/// <summary>Configuration rejected; the router must fail closed. The message is safe to show and log.</summary>
public sealed class ConfigException : Exception
{
    public ConfigException(ConfigErrorKind kind)
        : base("Configuration rejected: " + kind + ".")
    {
        Kind = kind;
    }

    public ConfigException(ConfigErrorKind kind, Exception innerException)
        : base("Configuration rejected: " + kind + ".", innerException)
    {
        Kind = kind;
    }

    public ConfigErrorKind Kind { get; }
}

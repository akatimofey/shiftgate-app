using System.Text.Json.Serialization;

namespace ChromeUrlRouter.Core.Configuration;

// JSON shape of config.json: schema 3 (identical to the v0.3.1 classes Config/Rule/BrowserProfile) plus the schema 4
// profile fields "locked" and "dataDirectory".
// Everything is nullable on purpose: the validator, not the deserializer, decides what is acceptable (legacy parity).

internal sealed class ConfigDto
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; }

    [JsonPropertyName("defaultTarget")]
    public string? DefaultTarget { get; set; }

    [JsonPropertyName("rules")]
    public RuleDto?[]? Rules { get; set; }

    [JsonPropertyName("profiles")]
    public ProfileDto?[]? Profiles { get; set; }
}

internal sealed class RuleDto
{
    [JsonPropertyName("domain")]
    public string? Domain { get; set; }

    [JsonPropertyName("target")]
    public string? Target { get; set; }

    /// <summary>"Exact", "Subdomains" or null (legacy files: treated as Subdomains).</summary>
    [JsonPropertyName("scope")]
    public string? Scope { get; set; }
}

internal sealed class ProfileDto
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("color")]
    public string? Color { get; set; }

    [JsonPropertyName("archived")]
    public bool Archived { get; set; }

    /// <summary>Schema 4: profile lock.</summary>
    [JsonPropertyName("locked")]
    public bool Locked { get; set; }

    /// <summary>Schema 4, clients only: readable data folder name; omitted when the ID-based folder is used.</summary>
    [JsonPropertyName("dataDirectory")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DataDirectory { get; set; }
}

/// <summary>
/// Reading is case-insensitive like JavaScriptSerializer (harness V19). Comments, trailing commas and strings in
/// place of numbers/booleans are rejected (V20/V21 deviate from legacy on purpose: decision D4, fail closed).
/// Unknown properties are ignored (V18). Output is indented (schema 4; v0.3.1 cannot read it).
/// </summary>
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, WriteIndented = true)]
[JsonSerializable(typeof(ConfigDto))]
internal sealed partial class ConfigJsonContext : JsonSerializerContext;

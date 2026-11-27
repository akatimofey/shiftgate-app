using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ChromeUrlRouter.Core.Profiles;

namespace ChromeUrlRouter.Windows.Shell;

public enum IconOrigin
{
    /// <summary>Generated from the profile color and initials.</summary>
    Generated,

    /// <summary>A .ico the user imported.</summary>
    Imported,
}

/// <summary>
/// Windows integration state of one environment. No URLs and no command lines: identity, icon choice and pin
/// verification only.
/// </summary>
/// <param name="Initials">Icon initials chosen by the user; null for the default from the name.</param>
/// <param name="Icon">How the managed icon was made.</param>
/// <param name="AppUserModelId">Identity read from the environment's real window.</param>
/// <param name="AppUserModelIdVerifiedUtc">When that identity was read and checked.</param>
/// <param name="PinVerifiedUtc">Last successful manual check of the pinned shortcut.</param>
/// <param name="PinFingerprint">Critical properties of the pinned shortcut at that check; a change resets verification.</param>
public sealed record EnvironmentIntegration(
    string? Initials,
    IconOrigin Icon,
    string? AppUserModelId,
    DateTimeOffset? AppUserModelIdVerifiedUtc,
    DateTimeOffset? PinVerifiedUtc,
    string? PinFingerprint)
{
    public static EnvironmentIntegration Empty { get; } = new(null, IconOrigin.Generated, null, null, null, null);
}

internal sealed class IntegrationDocument
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; }

    [JsonPropertyName("environments")]
    public Dictionary<string, IntegrationEntry>? Environments { get; set; }
}

internal sealed class IntegrationEntry
{
    [JsonPropertyName("initials")]
    public string? Initials { get; set; }

    [JsonPropertyName("icon")]
    public string? Icon { get; set; }

    [JsonPropertyName("appUserModelId")]
    public string? AppUserModelId { get; set; }

    [JsonPropertyName("appUserModelIdVerifiedUtc")]
    public DateTimeOffset? AppUserModelIdVerifiedUtc { get; set; }

    [JsonPropertyName("pinVerifiedUtc")]
    public DateTimeOffset? PinVerifiedUtc { get; set; }

    [JsonPropertyName("pinFingerprint")]
    public string? PinFingerprint { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(IntegrationDocument))]
internal sealed partial class IntegrationJsonContext : JsonSerializerContext;

/// <summary>
/// <c>windows-integration.json</c> next to config.json (config schema 3 stays untouched for v0.3.1). A missing or
/// unreadable file can be displayed as unknown. Updates require a valid document or a missing file.
/// </summary>
public sealed class WindowsIntegrationStore
{
    public const string FileName = "windows-integration.json";
    private const int MaxLength = 256 * 1024;

    public WindowsIntegrationStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FilePath = System.IO.Path.GetFullPath(path);
    }

    public string FilePath { get; }

    public IReadOnlyDictionary<string, EnvironmentIntegration> Load()
    {
        try
        {
            return Read();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return new Dictionary<string, EnvironmentIntegration>(StringComparer.Ordinal);
        }
    }

    private Dictionary<string, EnvironmentIntegration> Read()
    {
        var result = new Dictionary<string, EnvironmentIntegration>(StringComparer.Ordinal);
        string json;
        try
        {
            json = FileRetry.Run(() =>
            {
                using var stream = File.Open(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (stream.Length > MaxLength)
                {
                    throw new InvalidDataException("The Windows integration state is too large.");
                }

                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            });
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return result;
        }

        IntegrationDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(json, IntegrationJsonContext.Default.IntegrationDocument);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("The Windows integration state is malformed.");
        }

        if (document is not { SchemaVersion: 1, Environments: not null })
        {
            throw new InvalidDataException("The Windows integration state has an unsupported structure.");
        }

        foreach (var (id, entry) in document.Environments)
        {
            if (!ProfileIds.IsKnownFormat(id) || entry is null)
            {
                throw new InvalidDataException("The Windows integration state contains an invalid profile entry.");
            }

            result[id] = new EnvironmentIntegration(
                ProfileInitials.Clean(entry.Initials) is { Length: > 0 } initials ? initials : null,
                entry.Icon == "imported" ? IconOrigin.Imported : IconOrigin.Generated,
                string.IsNullOrWhiteSpace(entry.AppUserModelId) ? null : entry.AppUserModelId,
                entry.AppUserModelIdVerifiedUtc,
                entry.PinVerifiedUtc,
                entry.PinFingerprint);
        }

        return result;
    }

    public EnvironmentIntegration Get(string profileId) =>
        Load().TryGetValue(profileId, out var value) ? value : EnvironmentIntegration.Empty;

    /// <summary>Read-modify-write of one environment under an inter-process lock.</summary>
    public EnvironmentIntegration Update(string profileId, Func<EnvironmentIntegration, EnvironmentIntegration> change)
    {
        if (!ProfileIds.IsKnownFormat(profileId))
        {
            throw new ArgumentException("Unknown profile ID.", nameof(profileId));
        }

        ArgumentNullException.ThrowIfNull(change);
        using var writeLock = NamedLock.Acquire("Integration", FilePath, TimeSpan.FromSeconds(5));
        Dictionary<string, EnvironmentIntegration> all;
        try
        {
            all = Read();
        }
        catch (InvalidDataException ex)
        {
            // Integration callers already handle storage failures as IO errors.
            throw new IOException("The existing Windows integration state could not be updated.", ex);
        }
        var updated = change(all.TryGetValue(profileId, out var current) ? current : EnvironmentIntegration.Empty);
        all[profileId] = updated;

        var document = new IntegrationDocument
        {
            SchemaVersion = 1,
            Environments = all.ToDictionary(p => p.Key, p => new IntegrationEntry
            {
                Initials = p.Value.Initials,
                Icon = p.Value.Icon == IconOrigin.Imported ? "imported" : "generated",
                AppUserModelId = p.Value.AppUserModelId,
                AppUserModelIdVerifiedUtc = p.Value.AppUserModelIdVerifiedUtc,
                PinVerifiedUtc = p.Value.PinVerifiedUtc,
                PinFingerprint = p.Value.PinFingerprint,
            }, StringComparer.Ordinal),
        };
        string json = JsonSerializer.Serialize(document, IntegrationJsonContext.Default.IntegrationDocument);
        if (Encoding.UTF8.GetByteCount(json) > MaxLength)
        {
            throw new IOException("The Windows integration state is too large.");
        }
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
        string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            FileRetry.Run(() => File.Move(temporary, FilePath, overwrite: true));
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }

        return updated;
    }
}

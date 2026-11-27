using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChromeUrlRouter.Windows.Settings;

/// <summary>
/// Appearance and behaviour of the app itself (FR-15, FR-16). Stored in settings.json next to config.json and kept
/// out of the routing configuration so that config schema 3 stays readable by v0.3.1 (decision D2).
/// Cosmetic values never fail closed: unknown values fall back to defaults.
/// </summary>
public sealed record AppSettings(string Language, string Theme, string ChooserStyle, bool ShowNames, bool HistoryEnabled = false, string HistoryRetention = AppSettings.TwelveMonths, bool ShowSafeLinksNote = true, bool RemoveSensitiveUrlData = true)
{
    public const string System = "system";
    public const string English = "en";
    public const string Ukrainian = "uk";
    public const string Light = "light";
    public const string Dark = "dark";
    public const string Standard = "standard";
    public const string Minimal = "minimal";
    public const string TwelveMonths = "12m";
    public const string UntilProfileRemoved = "profile";

    public static AppSettings Default { get; } = new(System, System, Standard, ShowNames: true);

    public bool IsMinimal => ChooserStyle == Minimal;

    /// <summary>Link History (FR-19): off by default; retention 12 months unless the user chose otherwise.</summary>
    public History.HistoryRetention Retention => HistoryRetention == UntilProfileRemoved ? History.HistoryRetention.UntilProfileRemoved : History.HistoryRetention.TwelveMonths;

    /// <summary>What Link History may save right now; read again by every writer inside the history lock.</summary>
    public History.HistoryPolicy HistoryPolicy => new(HistoryEnabled, RemoveSensitiveUrlData);
}

internal sealed class AppSettingsDto
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; }

    [JsonPropertyName("language")]
    public string? Language { get; set; }

    [JsonPropertyName("theme")]
    public string? Theme { get; set; }

    [JsonPropertyName("chooserStyle")]
    public string? ChooserStyle { get; set; }

    [JsonPropertyName("showNames")]
    public bool? ShowNames { get; set; }

    [JsonPropertyName("historyEnabled")]
    public bool? HistoryEnabled { get; set; }

    [JsonPropertyName("historyRetention")]
    public string? HistoryRetention { get; set; }

    [JsonPropertyName("showSafeLinksNote")]
    public bool? ShowSafeLinksNote { get; set; }

    [JsonPropertyName("removeSensitiveUrlData")]
    public bool? RemoveSensitiveUrlData { get; set; }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, WriteIndented = true)]
[JsonSerializable(typeof(AppSettingsDto))]
internal sealed partial class AppSettingsJsonContext : JsonSerializerContext;

/// <summary>Reads and writes settings.json. A missing or unreadable file means defaults; it is never overwritten on read.</summary>
public sealed class AppSettingsStore
{
    public const string FileName = "settings.json";
    public const int SchemaVersion = 1;
    private const int MaxLength = 64 * 1024;
    private const string LockScope = "Settings";
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(3);

    public AppSettingsStore(string settingsPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsPath);
        SettingsPath = settingsPath;
    }

    public string SettingsPath { get; }

    /// <summary>Reads retention for a destructive decision. An unreadable existing file fails closed.</summary>
    public History.HistoryRetention LoadCurrentRetention() => ReadForUpdate().Retention;

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath) || new FileInfo(SettingsPath).Length > MaxLength)
            {
                return AppSettings.Default;
            }

            return FromJson(File.ReadAllText(SettingsPath));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return AppSettings.Default;
        }
    }

    /// <summary>The file exists, is not too long and is settings JSON (Load would not fall back to defaults).</summary>
    internal bool IsReadable()
    {
        try
        {
            if (!File.Exists(SettingsPath) || new FileInfo(SettingsPath).Length > MaxLength)
            {
                return false;
            }

            FromJson(File.ReadAllText(SettingsPath));
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Installer step <c>--init-config</c>: writes <paramref name="settings"/> only when nothing exists at
    /// <see cref="SettingsPath"/> (atomic, never replaces; see <see cref="AtomicFile"/>).
    /// </summary>
    /// <returns>True when the file was created; false when it already existed.</returns>
    public bool CreateIfMissing(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        using var writeLock = NamedLock.Acquire(LockScope, SettingsPath, LockTimeout);
        return AtomicFile.CreateIfMissing(SettingsPath, ToJson(settings));
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        using var writeLock = NamedLock.Acquire(LockScope, SettingsPath, LockTimeout);
        Write(ToJson(settings));
    }

    /// <summary>
    /// Applies an edit to the current persisted settings and returns the values written. The edit runs under the
    /// settings lock and must only transform its input. Acquire the history lock first for edits to recording policy.
    /// </summary>
    public AppSettings Update(Func<AppSettings, AppSettings> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        using var writeLock = NamedLock.Acquire(LockScope, SettingsPath, LockTimeout);
        var updated = FromDto(ToDto(edit(ReadForUpdate())));
        Write(Serialize(updated));
        return updated;
    }

    private AppSettings ReadForUpdate()
    {
        try
        {
            using var stream = File.Open(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > MaxLength)
            {
                throw new IOException("The settings file is too large.");
            }

            using var reader = new StreamReader(stream);
            var dto = JsonSerializer.Deserialize(reader.ReadToEnd(), AppSettingsJsonContext.Default.AppSettingsDto);
            return dto is not null ? FromDto(dto) : throw new IOException("The settings file could not be read.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return AppSettings.Default;
        }
        catch (JsonException)
        {
            throw new IOException("The settings file could not be read.");
        }
    }

    private void Write(string json)
    {
        string temporary = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            FileRetry.Run(() => File.Move(temporary, SettingsPath, overwrite: true));
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    /// <summary>The text <see cref="Save"/> writes: normalized values, schema <see cref="SchemaVersion"/>.</summary>
    internal static string ToJson(AppSettings settings) => Serialize(FromDto(ToDto(settings)));

    private static string Serialize(AppSettings settings) =>
        JsonSerializer.Serialize(ToDto(settings), AppSettingsJsonContext.Default.AppSettingsDto);

    /// <exception cref="JsonException">The text is not JSON of the expected shape.</exception>
    internal static AppSettings FromJson(string json)
    {
        var dto = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettingsDto);
        return dto is null ? AppSettings.Default : FromDto(dto);
    }

    private static AppSettings FromDto(AppSettingsDto dto) => new(
        Pick(dto.Language, AppSettings.System, AppSettings.English, AppSettings.Ukrainian),
        Pick(dto.Theme, AppSettings.System, AppSettings.Light, AppSettings.Dark),
        Pick(dto.ChooserStyle, AppSettings.Standard, AppSettings.Minimal),
        dto.ShowNames ?? true,
        dto.HistoryEnabled ?? false,
        Pick(dto.HistoryRetention, AppSettings.TwelveMonths, AppSettings.UntilProfileRemoved),
        dto.ShowSafeLinksNote ?? true,
        // "Remove sensitive URL data": on for new installations. A settings.json written before the option existed
        // with full history already on keeps saving full links until the user turns the option on (no silent change).
        dto.RemoveSensitiveUrlData ?? dto.HistoryEnabled != true);

    private static AppSettingsDto ToDto(AppSettings s) => new()
    {
        SchemaVersion = SchemaVersion,
        Language = s.Language,
        Theme = s.Theme,
        ChooserStyle = s.ChooserStyle,
        ShowNames = s.ShowNames,
        HistoryEnabled = s.HistoryEnabled,
        HistoryRetention = s.HistoryRetention,
        ShowSafeLinksNote = s.ShowSafeLinksNote,
        RemoveSensitiveUrlData = s.RemoveSensitiveUrlData,
    };

    private static string Pick(string? value, string fallback, params string[] allowed)
    {
        string normalized = (value ?? string.Empty).Trim().ToLowerInvariant();
        return normalized == fallback || allowed.Contains(normalized) ? normalized : fallback;
    }
}

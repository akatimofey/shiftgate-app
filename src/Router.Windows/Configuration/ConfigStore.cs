using System.Text;
using ChromeUrlRouter.Core.Configuration;

namespace ChromeUrlRouter.Windows.Configuration;

/// <param name="Configuration">The validated configuration.</param>
/// <param name="OriginalText">File text at load time; used to detect concurrent changes when saving.</param>
public sealed record ConfigSnapshot(RouterConfiguration Configuration, string OriginalText);

public sealed class ConfigConflictException : InvalidOperationException
{
    public ConfigConflictException()
        : base("Configuration changed. Reopen the editor before saving.")
    {
    }
}

/// <summary>
/// File access for config.json (port of v0.3.1 LoadConfig/SaveConfig/MergeSeed). Saving validates first, then, under
/// an inter-process lock (F6), refuses if the file changed since it was loaded, writes UTF-8 without BOM to a
/// temporary file in the same folder and swaps it in with <see cref="File.Replace(string, string, string?)"/>.
/// The lock makes "compare, then replace" one step for every v0.4+ writer (Settings, the chooser's "Always open …
/// in", the installer's --merge-seed), so two of them can never both succeed against the same original.
/// A failed save leaves the previous file in place. v0.3.1 does not take the lock; while it is still installed its
/// own compare-and-replace keeps the old, narrower race (documented in AUDIT F6).
/// </summary>
public sealed class ConfigStore
{
    internal const string LockScope = "Config";
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly TimeSpan lockTimeout;

    public ConfigStore(string configPath)
        : this(configPath, TimeSpan.FromSeconds(5))
    {
    }

    internal ConfigStore(string configPath, TimeSpan lockTimeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);
        if (!Path.IsPathFullyQualified(configPath))
        {
            throw new ArgumentException("The configuration path must be absolute.", nameof(configPath));
        }

        ConfigPath = configPath;
        this.lockTimeout = lockTimeout;
    }

    public string ConfigPath { get; }

    /// <summary>
    /// Reads without the lock: File.Replace swaps the file atomically, so a reader sees the old or the new text,
    /// never a mix. A momentary sharing violation (antivirus) is retried briefly.
    /// </summary>
    /// <exception cref="ConfigException">The file is not an acceptable configuration.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public ConfigSnapshot Load()
    {
        string text = FileRetry.Run(() => File.ReadAllText(ConfigPath));
        return new ConfigSnapshot(ConfigJson.Parse(text), text);
    }

    /// <exception cref="ConfigException">The configuration is invalid; nothing was written.</exception>
    /// <exception cref="ConfigConflictException">The file changed since <paramref name="originalText"/> was read.</exception>
    /// <exception cref="LockTimeoutException">Another writer held the lock too long; nothing was written.</exception>
    public void Save(RouterConfiguration configuration, string originalText) => SaveJson(ConfigJson.Serialize(configuration), originalText);

    /// <summary>Publishes the configuration and returns the exact committed version without another disk read.</summary>
    public ConfigSnapshot SaveCommitted(RouterConfiguration configuration, string originalText)
    {
        string json = ConfigJson.Serialize(configuration);
        var committed = new ConfigSnapshot(ConfigJson.Parse(json), json);
        SaveJson(json, originalText);
        return committed;
    }

    private void SaveJson(string json, string originalText)
    {
        ArgumentNullException.ThrowIfNull(originalText);
        using var writeLock = NamedLock.Acquire(LockScope, ConfigPath, lockTimeout);
        if (FileRetry.Run(() => File.ReadAllText(ConfigPath)) != originalText)
        {
            throw new ConfigConflictException();
        }

        // A write over a file of an earlier schema keeps that file next to it, so the version that wrote it can be
        // restored. Load no longer accepts such files (OD-2), so this is a safety net only. Never deleted automatically.
        if (ConfigJson.ReadSchemaVersion(originalText) is int stored && stored < ConfigSchema.Current)
        {
            string backup = Path.Combine(Path.GetDirectoryName(ConfigPath)!, "config.schema" + stored.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture) + ".json");
            File.WriteAllText(backup, originalText, Utf8NoBom);
        }

        string temporary = ConfigPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, json, Utf8NoBom);
            FileRetry.Run(() => File.Replace(temporary, ConfigPath, destinationBackupFileName: null));
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }

    }

    /// <summary>
    /// Installer step <c>--init-config</c>: writes <paramref name="configuration"/> only when nothing exists at
    /// <see cref="ConfigPath"/>. An existing file is never read, replaced or repaired, even when it is corrupt.
    /// The no-replace move (<see cref="AtomicFile"/>) is what guarantees this; the writer lock only keeps the order
    /// with other v0.4+ writers, which in practice never write while the file is missing (they load it first).
    /// </summary>
    /// <returns>True when the file was created; false when it already existed.</returns>
    /// <exception cref="ConfigException">The configuration is invalid; nothing was written.</exception>
    /// <exception cref="LockTimeoutException">Another writer held the lock too long; nothing was written.</exception>
    public bool CreateIfMissing(RouterConfiguration configuration)
    {
        string json = ConfigJson.Serialize(configuration);
        using var writeLock = NamedLock.Acquire(LockScope, ConfigPath, lockTimeout);
        return AtomicFile.CreateIfMissing(ConfigPath, json);
    }

    /// <summary>Installer step <c>--merge-seed</c>: validates config.json; never reads <paramref name="seedPath"/> (OD-2).</summary>
    /// <returns>False: nothing is migrated or written any more.</returns>
    public bool MergeSeed(string seedPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seedPath);
        string original = FileRetry.Run(() => File.ReadAllText(ConfigPath));
        var result = SeedMerger.Merge(original, () => File.ReadAllText(seedPath));
        if (result.RequiresSave)
        {
            Save(result.Configuration, original);
        }

        return result.RequiresSave;
    }
}

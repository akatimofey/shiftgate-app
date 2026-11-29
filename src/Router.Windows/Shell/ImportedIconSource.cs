using ChromeUrlRouter.Core.Profiles;

namespace ChromeUrlRouter.Windows.Shell;

/// <summary>Identifies the content of an icon file: size and last write time. A changed file gives a new stamp.</summary>
public readonly record struct IconStamp(long Length, DateTime LastWriteUtc)
{
    public static IconStamp? Of(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? new IconStamp(info.Length, info.LastWriteTimeUtc) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}

/// <summary>A one-frame .ico ready for display and the stamp of the file it was taken from.</summary>
public sealed record IconFrame(byte[] Ico, string Path, IconStamp Stamp);

/// <summary>
/// The icon ShiftGate shows for a profile inside its own windows (profile cards, chooser, route tester): the imported
/// .ico when the profile uses one; for Personal, the icon of the installed Google Chrome when a Chrome lookup is
/// given; otherwise nothing, and the caller keeps the colour square with the initial. Personal never uses an imported
/// icon. Every failure (no state, Chrome not found, missing or unreadable file, invalid icon) gives null.
/// <see cref="Load"/> reads files and runs the Chrome lookup, so callers run it off the UI thread.
/// </summary>
public sealed class ImportedIconSource
{
    private readonly string iconsFolder;
    private readonly WindowsIntegrationStore store;
    private readonly Lazy<IReadOnlyDictionary<string, EnvironmentIntegration>> state;
    private readonly Lazy<string?>? chrome;

    /// <param name="chromePath">
    /// Finds the trusted chrome.exe for the Personal icon (production: <c>ChromeLocator.TryFind</c>); called at most
    /// once, on the first <see cref="Load"/> for Personal. Null: Personal keeps the colour square.
    /// </param>
    public ImportedIconSource(string iconsFolder, string integrationPath, Func<string?>? chromePath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(iconsFolder);
        this.iconsFolder = Path.GetFullPath(iconsFolder);
        store = new WindowsIntegrationStore(integrationPath);
        state = new Lazy<IReadOnlyDictionary<string, EnvironmentIntegration>>(store.Load, LazyThreadSafetyMode.ExecutionAndPublication);
        if (chromePath is not null)
        {
            chrome = new Lazy<string?>(() => FindChrome(chromePath), LazyThreadSafetyMode.ExecutionAndPublication);
        }
    }

    /// <summary>Whether <see cref="Load"/> may give an icon for the profile. No file access or lookup: safe on the UI thread.</summary>
    public bool MayShow(string profileId) => profileId == ProfileIds.Personal ? chrome is not null : ManagedPath(profileId) is not null;

    /// <summary>Where the managed icon of the profile would be; no file access. Null for Personal and unknown IDs.</summary>
    public string? ManagedPath(string profileId) =>
        profileId != ProfileIds.Personal && ProfileIds.IsKnownFormat(profileId) ? Path.Combine(iconsFolder, profileId + ".ico") : null;

    /// <summary>The frame of the profile's icon for <paramref name="pixels"/>, or null when the profile has none.</summary>
    public IconFrame? Load(string profileId, int pixels)
    {
        if (profileId == ProfileIds.Personal)
        {
            return chrome?.Value is { } exe ? ExeIcon.Load(exe, pixels) : null;
        }

        string? path = ManagedPath(profileId);
        if (path is null || !state.Value.TryGetValue(profileId, out var entry) || entry.Icon != IconOrigin.Imported)
        {
            return null;
        }

        return LoadFile(path, pixels);
    }

    /// <summary>The frame of any .ico file for <paramref name="pixels"/> (Edit profile preview), or null.</summary>
    public static IconFrame? LoadFile(string path, int pixels)
    {
        try
        {
            if (IconStamp.Of(path) is not { } stamp || stamp.Length > IcoFile.MaxBytes)
            {
                return null;
            }

            return new IconFrame(IcoFile.SelectFrame(File.ReadAllBytes(path), pixels), path, stamp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static string? FindChrome(Func<string?> chromePath)
    {
        try
        {
            return chromePath();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException
            or System.Security.SecurityException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>
/// Decoded profile icons kept per profile and pixel size, so redrawing a page does not flicker. An entry is used only
/// while the file stamp is unchanged and the profile was not invalidated since it was loaded: Save calls
/// <see cref="Invalidate"/>, which also covers a new icon with the same size and time stamp, and Use generated icon.
/// Not thread-safe: used from the UI thread only.
/// </summary>
public sealed class ProfileIconCache<T>
    where T : class
{
    private readonly Dictionary<(string Id, int Pixels), (string Path, IconStamp Stamp, int Generation, T Value)> entries = [];
    private readonly Dictionary<string, int> generations = new(StringComparer.Ordinal);

    public int Generation(string profileId) => generations.GetValueOrDefault(profileId);

    public void Invalidate(string profileId)
    {
        generations[profileId] = Generation(profileId) + 1;
        foreach (var key in entries.Keys.Where(k => k.Id == profileId).ToArray())
        {
            entries.Remove(key);
        }
    }

    /// <summary>Stores a value loaded at <paramref name="generation"/>; ignored when the profile was invalidated since.</summary>
    public void Put(string profileId, int pixels, string path, IconStamp stamp, int generation, T value)
    {
        if (generation == Generation(profileId))
        {
            entries[(profileId, pixels)] = (path, stamp, generation, value);
        }
    }

    /// <summary>The cached value when it is still current; <paramref name="currentStamp"/> reads the file stamp.</summary>
    public T? Get(string profileId, int pixels, Func<string, IconStamp?> currentStamp)
    {
        ArgumentNullException.ThrowIfNull(currentStamp);
        if (!entries.TryGetValue((profileId, pixels), out var entry))
        {
            return null;
        }

        if (entry.Generation != Generation(profileId) || currentStamp(entry.Path) != entry.Stamp)
        {
            entries.Remove((profileId, pixels));
            return null;
        }

        return entry.Value;
    }
}

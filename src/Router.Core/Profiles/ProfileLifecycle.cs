using ChromeUrlRouter.Core.Configuration;

namespace ChromeUrlRouter.Core.Profiles;

/// <summary>
/// Profile operations of the v0.3.1 editor (Admin.cs EditClient/ToggleArchive/RemoveClient) as pure functions.
/// They never touch Chrome data: removing a profile only removes the router entry (docs/architecture.md).
/// Results are not yet validated as a whole; <see cref="ConfigJson.Serialize"/> validates before saving.
/// </summary>
public static class ProfileLifecycle
{
    /// <summary>Editor rule: non-empty after trimming, no control characters, not "Ask", unique ignoring case, at most 60 chars.</summary>
    public static bool IsAcceptableName(RouterConfiguration configuration, string? name, string? exceptProfileId = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        string n = (name ?? string.Empty).Trim();
        return n.Length > 0
            && n.Length <= ConfigValidator.MaxProfileNameLength
            && !n.Any(char.IsControl)
            && !string.Equals(n, ProfileIds.Ask, StringComparison.OrdinalIgnoreCase)
            && !configuration.Profiles.Any(p => p.Id != exceptProfileId && string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Personal is always locked; other profiles when their lock is on.</summary>
    public static bool IsLocked(BrowserProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Id == ProfileIds.Personal || profile.Locked;
    }

    /// <summary>
    /// Adds a new client with a fresh stable ID and a readable data folder from its name (schema 4). The folder is
    /// created later by opening Chrome. <paramref name="folderExists"/> reports folders already on disk, which are
    /// never reused.
    /// </summary>
    public static (RouterConfiguration Configuration, string Id) AddClient(RouterConfiguration configuration, string name, string color, Func<string, bool>? folderExists = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!IsAcceptableName(configuration, name))
        {
            throw new ArgumentException("Enter a unique profile name.", nameof(name));
        }

        var used = new HashSet<string>(configuration.Profiles.Select(p => ProfileStorage.GetRelativeDataDirectory(p)[1]), StringComparer.OrdinalIgnoreCase);
        string folder = ProfileStorage.NewClientFolder(name.Trim(), candidate => used.Contains(candidate) || (folderExists?.Invoke(candidate) ?? false));
        string id = ProfileIds.NewClientId();
        var profile = new BrowserProfile(id, name.Trim(), NormalizeColor(color), Archived: false, Locked: false, DataDirectory: folder);
        return (configuration with { Profiles = [.. configuration.Profiles, profile] }, id);
    }

    /// <summary>Turns the lock on or off. Personal cannot be unlocked; an archived profile must be restored before locking.</summary>
    public static RouterConfiguration SetLocked(RouterConfiguration configuration, string id, bool locked)
    {
        var existing = Require(configuration, id);
        if (id == ProfileIds.Personal && !locked)
        {
            throw new InvalidOperationException("Personal is always locked.");
        }

        if (locked && existing.Archived)
        {
            throw new InvalidOperationException("Restore the profile before locking it.");
        }

        return Replace(configuration, existing with { Locked = locked || id == ProfileIds.Personal });
    }

    /// <summary>Changes display name and color. The ID, data directory and rules stay the same.
    /// Locked profiles keep their name; only the color can change.</summary>
    public static RouterConfiguration Edit(RouterConfiguration configuration, string id, string name, string color)
    {
        var existing = Require(configuration, id);
        string newName = IsLocked(existing) ? existing.Name : (name ?? string.Empty).Trim();
        if (!IsAcceptableName(configuration, newName, id))
        {
            throw new ArgumentException("Enter a unique profile name.", nameof(name));
        }

        return Replace(configuration, existing with { Name = newName, Color = NormalizeColor(color) });
    }

    /// <summary>Archive hides the profile from the chooser; its rules route to Ask until restored. Data and rules are kept.</summary>
    public static RouterConfiguration ToggleArchive(RouterConfiguration configuration, string id)
    {
        var existing = RequireNotProtected(configuration, id);
        return Replace(configuration, existing with { Archived = !existing.Archived });
    }

    /// <summary>Removes the router entry: rules and default that used it become Ask. Chrome data is NOT deleted.</summary>
    public static RouterConfiguration Remove(RouterConfiguration configuration, string id)
    {
        RequireNotProtected(configuration, id);
        return configuration with
        {
            DefaultTarget = configuration.DefaultTarget == id ? ProfileIds.Ask : configuration.DefaultTarget,
            Rules = configuration.Rules.Select(r => r.Target == id ? r with { Target = ProfileIds.Ask } : r).ToArray(),
            Profiles = configuration.Profiles.Where(p => p.Id != id).ToArray(),
        };
    }

    private static string NormalizeColor(string color)
    {
        if (!ConfigValidator.IsValidColor(color))
        {
            throw new ArgumentException("Color must be #RRGGBB.", nameof(color));
        }

        return color.ToUpperInvariant();
    }

    private static BrowserProfile Require(RouterConfiguration configuration, string id)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.FindProfile(id) ?? throw new InvalidOperationException("Profile not found.");
    }

    private static BrowserProfile RequireNotProtected(RouterConfiguration configuration, string id)
    {
        var existing = Require(configuration, id);
        if (IsLocked(existing))
        {
            throw new InvalidOperationException("Locked profiles cannot be archived or removed.");
        }

        return existing;
    }

    private static RouterConfiguration Replace(RouterConfiguration configuration, BrowserProfile profile) =>
        configuration with { Profiles = configuration.Profiles.Select(p => p.Id == profile.Id ? profile : p).ToArray() };
}

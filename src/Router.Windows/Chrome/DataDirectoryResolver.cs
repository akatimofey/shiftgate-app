using ChromeUrlRouter.Core.Profiles;

namespace ChromeUrlRouter.Windows.Chrome;

/// <summary>
/// Absolute Chrome user-data-dir for a profile: fixed relative paths from Core (<see cref="ProfileStorage"/>) under
/// %LOCALAPPDATA%. The root is injected so tests never touch real profile folders.
/// </summary>
public sealed class DataDirectoryResolver
{
    public DataDirectoryResolver(string localAppDataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localAppDataRoot);
        if (!Path.IsPathFullyQualified(localAppDataRoot))
        {
            throw new ArgumentException("The %LOCALAPPDATA% root must be an absolute path.", nameof(localAppDataRoot));
        }

        Root = localAppDataRoot;
    }

    public string Root { get; }

    public static DataDirectoryResolver CreateDefault() =>
        new(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>Folder by ID only: Personal and clients without a readable folder. A named ID has no folder by ID.</summary>
    /// <exception cref="ArgumentException">Unknown or named profile ID.</exception>
    public string Resolve(string profileId) => Path.Combine([Root, .. ProfileStorage.GetRelativeDataDirectory(profileId)]);

    /// <summary>The folder of a configured profile, including its schema 4 readable folder. Use this in product code.</summary>
    /// <exception cref="ArgumentException">Unknown ID, invalid folder, or a named ID without its folder.</exception>
    public string Resolve(Core.Configuration.BrowserProfile profile) => Path.Combine([Root, .. ProfileStorage.GetRelativeDataDirectory(profile)]);
}

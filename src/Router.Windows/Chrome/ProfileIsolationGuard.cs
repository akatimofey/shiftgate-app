namespace ChromeUrlRouter.Windows.Chrome;

public sealed class ProfileIsolationException : InvalidOperationException
{
    public ProfileIsolationException()
        : base("The profile folder path contains a junction or symbolic link. The link was not opened to protect profile isolation.")
    {
    }
}

/// <summary>
/// F3: a junction or symbolic link anywhere between %LOCALAPPDATA% and a profile's data directory could make two
/// environments share one Chrome directory (for example Chrome-TestProfile pointing to User Data) without the router
/// noticing. Every existing folder below the root is checked and any reparse point fails closed. Folders that do not
/// exist yet (profile not initialized) are skipped. %LOCALAPPDATA% itself is not checked: redirecting it moves all
/// environments together and does not merge them.
/// </summary>
public sealed class ProfileIsolationGuard
{
    private readonly Func<string, FileAttributes?> getAttributes;

    /// <param name="getAttributes">Attributes of the path itself (not following links), or null when it does not exist.</param>
    public ProfileIsolationGuard(Func<string, FileAttributes?> getAttributes)
    {
        this.getAttributes = getAttributes ?? throw new ArgumentNullException(nameof(getAttributes));
    }

    public static ProfileIsolationGuard CreateDefault() => new(ReadAttributes);

    /// <exception cref="ProfileIsolationException">A reparse point was found, or the directory is not below the root.</exception>
    public void EnsureNoLinks(string root, string dataDirectory)
    {
        string rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory));
        if (!current.StartsWith(rootPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new ProfileIsolationException();
        }

        while (!string.Equals(current, rootPath, StringComparison.OrdinalIgnoreCase))
        {
            if (getAttributes(current) is { } attributes && attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new ProfileIsolationException();
            }

            current = Path.GetDirectoryName(current) ?? throw new ProfileIsolationException();
        }
    }

    private static FileAttributes? ReadAttributes(string path)
    {
        try
        {
            // GetFileAttributes does not follow the link, so a junction reports Directory | ReparsePoint.
            return File.GetAttributes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}

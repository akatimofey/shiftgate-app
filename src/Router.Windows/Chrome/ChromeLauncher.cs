using System.Diagnostics;
using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Windows.Chrome;

/// <summary>Starts a process. Abstracted so tests can capture or redirect the start without Chrome.</summary>
public interface IProcessStarter
{
    void Start(ProcessStartInfo startInfo);
}

/// <summary>Production starter: fire and forget, the router exits right after launching Chrome.</summary>
public sealed class ProcessStarter : IProcessStarter
{
    public void Start(ProcessStartInfo startInfo)
    {
        using var process = Process.Start(startInfo);
    }
}

public sealed class ProfileNotInitializedException : InvalidOperationException
{
    public ProfileNotInitializedException()
        : base("Profile not initialized. Open it from Settings first.")
    {
    }
}

/// <summary>The Chrome command line, as an argument list (decision D5).</summary>
public static class ChromeArguments
{
    public const string BlankPage = "about:blank";

    /// <summary>
    /// [<c>--user-data-dir=&lt;dir&gt;</c>, <c>--</c>, url]. "--" ends switch parsing so the URL can never become a
    /// Chrome switch; the URL is passed exactly as received. Without a URL Chrome opens about:blank (profile init).
    /// </summary>
    public static IReadOnlyList<string> Build(string dataDirectory, string? url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        return ["--user-data-dir=" + dataDirectory, "--", url ?? BlankPage];
    }
}

/// <summary>
/// Port of v0.3.1 Router.OpenProfile: explicit chrome.exe, explicit user-data-dir, no shell, URL unchanged.
/// A profile whose data directory does not exist is refused unless <c>initialize</c> is set (Settings "Open browser").
/// Hardening: refuses when a Chrome policy manages UserDataDir (F2) or when the profile path contains a junction or
/// symbolic link (F3).
/// </summary>
public sealed class ChromeLauncher
{
    private readonly IChromeLocator locator;
    private readonly DataDirectoryResolver dataDirectories;
    private readonly IProcessStarter starter;
    private readonly Func<string, bool> directoryExists;
    private readonly IChromePolicyGuard policyGuard;
    private readonly ProfileIsolationGuard isolationGuard;

    public ChromeLauncher(
        IChromeLocator locator,
        DataDirectoryResolver dataDirectories,
        IProcessStarter starter,
        Func<string, bool> directoryExists,
        IChromePolicyGuard policyGuard,
        ProfileIsolationGuard isolationGuard)
    {
        this.locator = locator ?? throw new ArgumentNullException(nameof(locator));
        this.dataDirectories = dataDirectories ?? throw new ArgumentNullException(nameof(dataDirectories));
        this.starter = starter ?? throw new ArgumentNullException(nameof(starter));
        this.directoryExists = directoryExists ?? throw new ArgumentNullException(nameof(directoryExists));
        this.policyGuard = policyGuard ?? throw new ArgumentNullException(nameof(policyGuard));
        this.isolationGuard = isolationGuard ?? throw new ArgumentNullException(nameof(isolationGuard));
    }

    public static ChromeLauncher CreateDefault() => new(
        ChromeLocator.CreateDefault(),
        DataDirectoryResolver.CreateDefault(),
        new ProcessStarter(),
        Directory.Exists,
        ChromePolicyGuard.CreateDefault(),
        ProfileIsolationGuard.CreateDefault());

    public bool IsInitialized(string profileId) => directoryExists(dataDirectories.Resolve(profileId));

    public bool IsInitialized(Core.Configuration.BrowserProfile profile) => directoryExists(dataDirectories.Resolve(profile));

    /// <summary>Opens a configured profile (its readable client folder when it has one).</summary>
    public void Open(Core.Configuration.BrowserProfile profile, string? url, bool initialize)
    {
        ArgumentNullException.ThrowIfNull(profile);
        OpenDirectory(dataDirectories.Resolve(profile), url, initialize);
    }

    /// <param name="profileId">Target profile (never "Ask").</param>
    /// <param name="url">The original URL string, or null to open about:blank.</param>
    /// <param name="initialize">Allow Chrome to create a missing data directory.</param>
    /// <exception cref="ArgumentException">Unknown profile ID or a URL that fails <see cref="UrlPolicy"/>.</exception>
    /// <exception cref="ProfileNotInitializedException">The data directory does not exist and <paramref name="initialize"/> is false.</exception>
    /// <exception cref="ProfileIsolationException">The profile path contains a junction or symbolic link.</exception>
    /// <exception cref="ChromePolicyException">A Chrome policy manages UserDataDir.</exception>
    /// <exception cref="ChromeNotFoundException">Chrome is not installed.</exception>
    /// <exception cref="ChromeNotTrustedException">Chrome is installed but its signature is not valid.</exception>
    public void Open(string profileId, string? url, bool initialize) => OpenDirectory(dataDirectories.Resolve(profileId), url, initialize);

    private void OpenDirectory(string dataDirectory, string? url, bool initialize)
    {
        if (url is not null && !UrlPolicy.TryParse(url, out _))
        {
            throw new ArgumentException("Expected one valid HTTP or HTTPS URL.", nameof(url));
        }

        isolationGuard.EnsureNoLinks(dataDirectories.Root, dataDirectory);

        if (!directoryExists(dataDirectory) && !initialize)
        {
            throw new ProfileNotInitializedException();
        }

        policyGuard.EnsureUserDataDirNotManaged();

        var startInfo = new ProcessStartInfo(locator.Find()) { UseShellExecute = false };
        foreach (string argument in ChromeArguments.Build(dataDirectory, url))
        {
            startInfo.ArgumentList.Add(argument);
        }

        starter.Start(startInfo);
    }
}

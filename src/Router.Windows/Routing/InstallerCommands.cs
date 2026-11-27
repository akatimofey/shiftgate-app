using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;
using ChromeUrlRouter.Core.Routing;
using ChromeUrlRouter.Windows.Chrome;
using ChromeUrlRouter.Windows.Configuration;
using ChromeUrlRouter.Windows.Settings;

namespace ChromeUrlRouter.Windows.Routing;

/// <summary>
/// The headless commands installers rely on (decision D9). They never show UI, never launch Chrome, never print
/// URLs, and report only through the exit code: 0 success, 2 failure.
/// </summary>
public static class InstallerCommands
{
    /// <summary>
    /// <c>--self-test</c>: the configuration loads and validates, the routing engine behaves (synthetic check),
    /// existing profile folders contain no junctions or symbolic links, no managed UserDataDir policy, and a genuine
    /// signed Chrome is installed. Unit tests that v0.3.1 ran here now live in the xUnit suites.
    /// </summary>
    public static int SelfTest(ConfigStore configStore, IChromeLocator locator, IChromePolicyGuard policyGuard, DataDirectoryResolver dataDirectories, ProfileIsolationGuard isolationGuard)
    {
        ArgumentNullException.ThrowIfNull(configStore);
        ArgumentNullException.ThrowIfNull(locator);
        ArgumentNullException.ThrowIfNull(policyGuard);
        ArgumentNullException.ThrowIfNull(dataDirectories);
        ArgumentNullException.ThrowIfNull(isolationGuard);
        try
        {
            var configuration = configStore.Load().Configuration;
            RoutingSanityCheck();
            foreach (var profile in configuration.Profiles)
            {
                isolationGuard.EnsureNoLinks(dataDirectories.Root, dataDirectories.Resolve(profile));
            }

            policyGuard.EnsureUserDataDirNotManaged();
            locator.Find();
            return ExitCodes.Success;
        }
        catch (Exception)
        {
            return ExitCodes.CommandFailed;
        }
    }

    /// <summary>Upper bound for <c>--package-self-test</c> (the checks take milliseconds; WixQuietExec has no timeout).</summary>
    public static readonly TimeSpan PackageSelfTestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// <c>--package-self-test</c> (v0.7 MSI, runs before <c>--init-config</c>): this build works on this machine,
    /// independent of the user's data. Synthetic routing decisions, and the minimal configuration and default
    /// settings survive a JSON round trip (the AOT build's serializers are intact). Reads and writes no file,
    /// does not look for Chrome, starts no process and no UI, uses no network. One status line on standard output
    /// for the MSI log (no paths, no data); exit code 0 passed, 2 failed or timed out.
    /// </summary>
    public static int PackageSelfTest(TextWriter output) => PackageSelfTest(output, PackageSelfTestTimeout, PackageChecks);

    internal static int PackageSelfTest(TextWriter output, TimeSpan timeout, Func<string?> checks)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(checks);
        string? failed;
        var run = Task.Run(checks);
        try
        {
            failed = run.Wait(timeout) ? run.Result : "timeout";
        }
        catch (AggregateException)
        {
            failed = "unexpected";
        }

        output.WriteLine(failed is null ? "package-self-test: passed" : "package-self-test: failed (" + failed + ")");
        output.Flush();
        return failed is null ? ExitCodes.Success : ExitCodes.CommandFailed;
    }

    /// <returns>Null when every check passed, otherwise the name of the first failed check.</returns>
    internal static string? PackageChecks()
    {
        try
        {
            RoutingSanityCheck();
        }
        catch (Exception)
        {
            return "routing";
        }

        try
        {
            var minimal = ConfigJson.Parse(ConfigJson.Serialize(InitialConfiguration.Minimal));
            if (minimal.DefaultTarget != ProfileIds.Ask || minimal.Rules.Count != 0 || minimal.Profiles.Count != 1
                || minimal.Profiles[0] != InitialConfiguration.Minimal.Profiles[0])
            {
                return "config";
            }
        }
        catch (Exception)
        {
            return "config";
        }

        try
        {
            var settings = AppSettingsStore.FromJson(AppSettingsStore.ToJson(AppSettings.Default));
            if (settings != AppSettings.Default || settings.HistoryEnabled || !settings.RemoveSensitiveUrlData)
            {
                return "settings";
            }
        }
        catch (Exception)
        {
            return "settings";
        }

        return null;
    }

    /// <summary>
    /// <c>--init-config</c> (v0.7 MSI, clean installation): creates the minimal config.json (Personal only, no rules,
    /// unknown links ask) and settings.json with the defaults (Link History off, "Remove sensitive URL data" on), each
    /// only when nothing exists at its path. Idempotent; never replaces, repairs or deletes anything that exists.
    /// A folder (or anything else that is not a file) at either path fails before anything is written: it is left
    /// as it is and success is never reported without a config file. An existing file that is not a valid
    /// configuration is kept untouched and reported as "kept (not valid)" with exit code 0, so a damaged file never
    /// blocks installing a fixed version; the router itself fails closed on it (decision M3, docs/installation.md).
    /// One status line on standard output (no paths, no content); exit code 0 created or kept, 2 failed.
    /// </summary>
    public static int InitConfig(ConfigStore configStore, AppSettingsStore settingsStore, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(configStore);
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(output);
        int code;
        try
        {
            string? notAFile = NotAFile(configStore.ConfigPath) ? "config.json is not a file"
                : NotAFile(settingsStore.SettingsPath) ? "settings.json is not a file"
                : null;
            if (notAFile is null)
            {
                bool config = configStore.CreateIfMissing(InitialConfiguration.Minimal);
                bool settings = settingsStore.CreateIfMissing(AppSettings.Default);
                notAFile = !File.Exists(configStore.ConfigPath) ? "config.json is not a file"
                    : !File.Exists(settingsStore.SettingsPath) ? "settings.json is not a file"
                    : null;
                if (notAFile is null)
                {
                    string configState = config ? "created" : IsValidConfig(configStore) ? "kept" : "kept (not valid)";
                    string settingsState = settings ? "created" : settingsStore.IsReadable() ? "kept" : "kept (not valid)";
                    output.WriteLine("init-config: config " + configState + ", settings " + settingsState);
                }
            }

            if (notAFile is not null)
            {
                output.WriteLine("init-config: failed (" + notAFile + ")");
            }

            code = notAFile is null ? ExitCodes.Success : ExitCodes.CommandFailed;
        }
        catch (Exception)
        {
            output.WriteLine("init-config: failed");
            code = ExitCodes.CommandFailed;
        }

        output.Flush();
        return code;
    }

    /// <summary>
    /// <c>--legacy-check</c> (v0.7 MSI M4, runs after the files are copied and before the registration is written):
    /// the installation would keep using the configuration the currently registered handler uses. The handler is the
    /// EXE in the ProgID open command (v0.3.1, Deploy-Router or a previous MSI, which a major upgrade has already
    /// removed by then); its configuration is resolved with the same <see cref="RouterPaths"/> rule the router
    /// itself applies (a config.json beside that EXE wins). When it differs from <paramref name="newConfigPath"/>,
    /// the MSI would switch links to another configuration (or create the minimal one in place of a working one), so
    /// the installation is refused; the two files are never merged or overwritten. Reads one registry value and
    /// checks for one file; writes nothing. Status line without paths; exit code 0 ready, 2 refused or failed.
    /// </summary>
    public static int LegacyCheck(string newConfigPath, string? registeredCommand, string localAppData, Func<string, bool> fileExists, TextWriter output)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newConfigPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(localAppData);
        ArgumentNullException.ThrowIfNull(fileExists);
        ArgumentNullException.ThrowIfNull(output);
        string status;
        bool ready;
        try
        {
            if (string.IsNullOrWhiteSpace(registeredCommand))
            {
                (status, ready) = ("no previous registration", true);
            }
            else if (CommandExecutable(registeredCommand) is not { } exe || !Path.IsPathFullyQualified(exe) || Path.GetDirectoryName(exe) is not { Length: > 0 } folder)
            {
                (status, ready) = ("refused (the registered command cannot be read)", false);
            }
            else if (string.Equals(Path.GetFullPath(RouterPaths.Resolve(folder, localAppData, fileExists).ConfigPath), Path.GetFullPath(newConfigPath), StringComparison.OrdinalIgnoreCase))
            {
                (status, ready) = ("same configuration", true);
            }
            else
            {
                (status, ready) = ("refused (the registered EXE uses a separate config.json)", false);
            }
        }
        catch (Exception)
        {
            (status, ready) = ("failed", false);
        }

        output.WriteLine("legacy-check: " + status);
        output.Flush();
        return ready ? ExitCodes.Success : ExitCodes.CommandFailed;
    }

    /// <summary>The ProgID open command of the current user (HKCU only), or null when there is none.</summary>
    public static string? ReadRegisteredCommand()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(LegacyInstallLayout.ProgIdKey + @"\shell\open\command");
        return key?.GetValue(string.Empty, null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    /// <summary>The EXE of a command such as <c>"C:\...\ChromeURLRouter.exe" "%1"</c> (quoted or up to the first space).</summary>
    internal static string? CommandExecutable(string command)
    {
        string text = command.Trim();
        if (text.StartsWith('"'))
        {
            int end = text.IndexOf('"', 1);
            return end > 1 ? text[1..end] : null;
        }

        int space = text.IndexOfAny([' ', '\t']);
        return space < 0 ? text : text[..space];
    }

    /// <summary>Something exists at the path, but it is not a regular file (a folder, for example).</summary>
    private static bool NotAFile(string path) => Path.Exists(path) && !File.Exists(path);

    private static bool IsValidConfig(ConfigStore configStore)
    {
        try
        {
            configStore.Load();
            return true;
        }
        catch (Exception ex) when (ex is ConfigException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary><c>--merge-seed</c>: succeeds only for a valid schema 4 config.json, which is left as it is (OD-2).</summary>
    public static int MergeSeed(ConfigStore configStore, string seedPath)
    {
        ArgumentNullException.ThrowIfNull(configStore);
        try
        {
            configStore.MergeSeed(seedPath);
            return ExitCodes.Success;
        }
        catch (Exception)
        {
            return ExitCodes.CommandFailed;
        }
    }

    /// <summary>A few synthetic decisions that must hold in any correct build.</summary>
    internal static void RoutingSanityCheck()
    {
        var configuration = ConfigJson.Parse("""
            {"schemaVersion":4,"defaultTarget":"Ask",
             "profiles":[
              {"id":"Personal","name":"Personal","color":"#375C41","locked":true},
              {"id":"TestProfile","name":"TestProfile","color":"#005C96","dataDirectory":"Chrome-TestProfile"}],
             "rules":[
              {"domain":"work.example","target":"TestProfile","scope":"Subdomains"},
              {"domain":"special.work.example","target":"Personal","scope":"Exact"}]}
            """);
        (string Url, string Expected)[] cases =
        [
            ("https://work.example/", "TestProfile"),
            ("https://a.work.example/x", "TestProfile"),
            ("https://SPECIAL.work.example./", "Personal"),
            ("https://work.example.example.org/", "Ask"),
            ("https://example.org/?q=work.example", "Ask"),
            ("https://x.safelinks.protection.outlook.com/?url=https%3A%2F%2Fwork.example", "TestProfile"),
            ("https://x.safelinks.protection.outlook.com/?data=1", "Ask"),
            ("https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?url=https%3A%2F%2Fxn--80ak6aa92e.com", "Ask"),
        ];
        foreach (var (raw, expected) in cases)
        {
            if (!UrlPolicy.TryParse(raw, out var url) || RuleEngine.Resolve(configuration, url) != expected)
            {
                throw new InvalidOperationException("Routing sanity check failed.");
            }
        }

        foreach (string rejected in new[] { "file:///C:/x", "javascript:alert(1)", "--incognito", "https://work.example@evil.example/" })
        {
            if (UrlPolicy.TryParse(rejected, out _))
            {
                throw new InvalidOperationException("Routing sanity check failed.");
            }
        }
    }
}

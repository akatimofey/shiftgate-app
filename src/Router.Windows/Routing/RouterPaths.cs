namespace ChromeUrlRouter.Windows.Routing;

/// <summary>
/// Where config.json and seed.json are read from (decision D6).
/// A config.json next to the EXE wins: that is the v0.3.1 layout and the installer staging layout
/// (<c>--merge-seed</c> / <c>--self-test</c> run on a staged copy). Otherwise the EXE lives in a versioned app folder
/// and reads the shared %LOCALAPPDATA%\ChromeURLRouter\config.json, the same file v0.3.1 uses.
/// </summary>
public sealed record RouterPaths(string ConfigPath, string SeedPath)
{
    public const string SeedFileName = "seed.json";

    /// <summary>settings.json (language, theme, chooser style) lives next to config.json.</summary>
    public string SettingsPath => Path.Combine(Path.GetDirectoryName(ConfigPath)!, Settings.AppSettingsStore.FileName);

    /// <summary>Link History folder (FR-19) next to config.json; used only when the user turned history on.</summary>
    public string HistoryDirectory => Path.Combine(Path.GetDirectoryName(ConfigPath)!, History.HistoryStore.FolderName);

    /// <summary>Managed environment icons (outside the versioned app folder, so they survive updates).</summary>
    public string IconsDirectory => Path.Combine(Path.GetDirectoryName(ConfigPath)!, "icons");

    /// <summary>Staging and backups of shortcut changes.</summary>
    public string ShortcutsWorkDirectory => Path.Combine(Path.GetDirectoryName(ConfigPath)!, "shortcuts");

    /// <summary>Windows integration state (identities, icon choice, pin verification).</summary>
    public string IntegrationPath => Path.Combine(Path.GetDirectoryName(ConfigPath)!, Shell.WindowsIntegrationStore.FileName);

    public static RouterPaths Resolve(string executableDirectory, string localAppData, Func<string, bool> fileExists)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(localAppData);
        ArgumentNullException.ThrowIfNull(fileExists);

        string besideExecutable = Path.Combine(executableDirectory, LegacyInstallLayout.ConfigFileName);
        string configPath = fileExists(besideExecutable)
            ? besideExecutable
            : Path.Combine(localAppData, LegacyInstallLayout.DataFolderName, LegacyInstallLayout.ConfigFileName);
        return new RouterPaths(configPath, Path.Combine(executableDirectory, SeedFileName));
    }

    public static RouterPaths ResolveDefault() => Resolve(
        AppContext.BaseDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        File.Exists);
}

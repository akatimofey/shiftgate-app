namespace ChromeUrlRouter.Windows;

/// <summary>
/// Names fixed by the v0.3.1 installer (the v0.3.1 script installer). They are a compatibility contract:
/// changing any of them would orphan the existing registration or configuration (decision D2).
/// </summary>
public static class LegacyInstallLayout
{
    /// <summary>Folder under %LOCALAPPDATA% that holds config.json, backups and the legacy EXE.</summary>
    public const string DataFolderName = "ChromeURLRouter";

    public const string ExecutableName = "ChromeURLRouter.exe";

    public const string ConfigFileName = "config.json";

    public const string ProgId = "ChromeURLRouter.Url";

    public const string ProgIdKey = @"Software\Classes\" + ProgId;

    public const string StartMenuInternetKey = @"Software\Clients\StartMenuInternet\ChromeURLRouter";

    public const string RegisteredApplicationName = "Chrome URL Router";

    public const string SettingsShortcutName = "Chrome URL Router - Settings.lnk";
}

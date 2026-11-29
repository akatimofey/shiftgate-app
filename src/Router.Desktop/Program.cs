using System.Globalization;
using ChromeUrlRouter.Windows;
using ChromeUrlRouter.Windows.Chrome;
using ChromeUrlRouter.Windows.Configuration;
using ChromeUrlRouter.Windows.History;
using ChromeUrlRouter.Windows.Localization;
using ChromeUrlRouter.Windows.Routing;
using ChromeUrlRouter.Windows.Settings;
using ChromeUrlRouter.Windows.Shell;

namespace ChromeUrlRouter.Desktop;

internal static class Program
{
    /// <summary>
    /// Fast path first: a link with a matching rule opens Chrome and exits without loading WinUI.
    /// WinUI starts only when the user has to choose (decision D12).
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        var command = CommandLine.Parse(args);
        string language = AppSettings.English;
        try
        {
            // Before any path is resolved: the package check uses no file at all. WinExe: the status line is
            // visible only when the caller redirects standard output (the MSI custom action logs it).
            if (command.Kind == CommandKind.PackageSelfTest)
            {
                return InstallerCommands.PackageSelfTest(Console.Out);
            }

            var paths = RouterPaths.ResolveDefault();
            var configStore = new ConfigStore(paths.ConfigPath);
            switch (command.Kind)
            {
                case CommandKind.SelfTest:
                    return InstallerCommands.SelfTest(
                        configStore,
                        ChromeLocator.CreateDefault(),
                        ChromePolicyGuard.CreateDefault(),
                        DataDirectoryResolver.CreateDefault(),
                        ProfileIsolationGuard.CreateDefault());

                case CommandKind.MergeSeed:
                    return InstallerCommands.MergeSeed(configStore, paths.SeedPath);

                case CommandKind.InitConfig:
                    return InstallerCommands.InitConfig(configStore, new AppSettingsStore(paths.SettingsPath), Console.Out);

                case CommandKind.LegacyCheck:
                    return InstallerCommands.LegacyCheck(
                        paths.ConfigPath,
                        InstallerCommands.ReadRegisteredCommand(),
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        File.Exists,
                        Console.Out);

                case CommandKind.Version:
                    // WinExe: visible only when the caller redirects standard output (installer, scripts).
                    Console.Out.Write(AppVersion.Current);
                    Console.Out.Flush();
                    return ExitCodes.Success;
            }

            var settingsStore = new AppSettingsStore(paths.SettingsPath);
            var settings = settingsStore.Load();
            language = UiStrings.ResolveLanguage(settings.Language, CultureInfo.CurrentUICulture);
            switch (command.Kind)
            {
                case CommandKind.Settings:
                    RouterApp.Run(settings, () => new SettingsWindow(configStore, settingsStore, settings, language, paths));
                    return ExitCodes.Success;

                case CommandKind.Route:
                    var history = settings.HistoryEnabled ? HistoryStore.CreateDefault(paths.HistoryDirectory, settings.Retention,
                        () => settingsStore.Load().HistoryPolicy, settingsStore.LoadCurrentRetention,
                        id => configStore.Load().Configuration.FindProfile(id) is not null) : null;
                    var router = new LinkRouter(configStore, ChromeLauncher.CreateDefault(), new WinUiChooser(settings, language, new ImportedIconSource(paths.IconsDirectory, paths.IntegrationPath, () => ChromeLocator.CreateDefault().TryFind())), history);
                    var result = router.Route(command.Url!);
                    if (result.Failure != RoutingFailure.None)
                    {
                        NativeDialogs.Failure(language, result.Failure);
                    }
                    else if (result.RuleSaveFailed)
                    {
                        NativeDialogs.Info(language, UiKey.RuleNotSaved);
                    }

                    return result.ExitCode;

                case CommandKind.UrlTooLong:
                    NativeDialogs.Failure(language, RoutingFailure.UrlTooLong);
                    return ExitCodes.RoutingFailed;

                default:
                    NativeDialogs.Failure(language, RoutingFailure.InvalidArguments);
                    return ExitCodes.RoutingFailed;
            }
        }
        catch (Exception)
        {
            // Never show or log exception details: they could contain a confidential URL.
            if (CommandLine.IsHeadless(command.Kind))
            {
                return ExitCodes.CommandFailed;
            }

            NativeDialogs.Error(language, UiKey.FailUnexpected);
            return ExitCodes.RoutingFailed;
        }
    }
}

using System.Runtime.InteropServices;
using ChromeUrlRouter.Windows.Localization;
using ChromeUrlRouter.Windows.Routing;

namespace ChromeUrlRouter.Desktop;

/// <summary>
/// Error and info messages through the standard Windows message box: no WinUI start-up cost on failure paths,
/// AOT-safe, localized. Texts never contain the URL.
/// </summary>
internal static class NativeDialogs
{
    private const uint MbOk = 0x0;
    private const uint MbIconError = 0x10;
    private const uint MbIconInformation = 0x40;
    private const uint MbSetForeground = 0x10000;
    private const uint MbTopmost = 0x40000;

    public static void Failure(string language, RoutingFailure failure)
    {
        var key = failure switch
        {
            RoutingFailure.InvalidArguments => UiKey.FailInvalidArguments,
            RoutingFailure.UrlTooLong => UiKey.FailUrlTooLong,
            RoutingFailure.InvalidConfiguration => UiKey.FailInvalidConfiguration,
            RoutingFailure.ConfigurationUnreadable => UiKey.FailConfigurationUnreadable,
            RoutingFailure.InvalidChoice => UiKey.FailInvalidChoice,
            RoutingFailure.ProfileNotInitialized => UiKey.FailProfileNotInitialized,
            RoutingFailure.ProfileIsolation => UiKey.FailProfileIsolation,
            RoutingFailure.ManagedPolicy => UiKey.FailManagedPolicy,
            RoutingFailure.ChromeNotFound => UiKey.FailChromeNotFound,
            RoutingFailure.ChromeNotTrusted => UiKey.FailChromeNotTrusted,
            RoutingFailure.LaunchFailed => UiKey.FailLaunchFailed,
            _ => UiKey.FailUnexpected,
        };

        if (failure == RoutingFailure.ProfileNotInitialized)
        {
            Info(language, key);
        }
        else
        {
            Error(language, key);
        }
    }

    public static void Error(string language, UiKey key) => Show(language, key, MbIconError);

    public static void Info(string language, UiKey key) => Show(language, key, MbIconInformation);

    private static void Show(string language, UiKey key, uint icon)
    {
        string text = UiStrings.Get(language, key);
        if (key.ToString().StartsWith("Fail", StringComparison.Ordinal))
        {
            text += Environment.NewLine + Environment.NewLine + UiStrings.Get(language, UiKey.LinkNotLogged);
        }

        _ = MessageBoxW(IntPtr.Zero, text, UiStrings.Get(language, UiKey.AppTitle), MbOk | icon | MbSetForeground | MbTopmost);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}

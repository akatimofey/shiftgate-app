using ChromeUrlRouter.Windows.Settings;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;

namespace ChromeUrlRouter.Desktop;

/// <summary>
/// The WinUI application shell for one window (the chooser or Settings). Built in code (no App.xaml), so it
/// provides the Fluent control metadata itself; required for XamlControlsResources in an unpackaged app (U2).
/// The process exits when the window closes.
/// </summary>
internal sealed partial class RouterApp : Application, IXamlMetadataProvider
{
    private readonly Func<Window> createWindow;
    private XamlControlsXamlMetaDataProvider? metadata;
    private Window? window;

    public RouterApp(AppSettings settings, Func<Window> createWindow)
    {
        this.createWindow = createWindow;

        // Application.RequestedTheme can only be set here; "system" follows Windows.
        if (settings.Theme == AppSettings.Light)
        {
            RequestedTheme = ApplicationTheme.Light;
        }
        else if (settings.Theme == AppSettings.Dark)
        {
            RequestedTheme = ApplicationTheme.Dark;
        }
    }

    private XamlControlsXamlMetaDataProvider Metadata => metadata ??= new XamlControlsXamlMetaDataProvider();

    public IXamlType GetXamlType(Type type) => Metadata.GetXamlType(type);

    public IXamlType GetXamlType(string fullName) => Metadata.GetXamlType(fullName);

    public XmlnsDefinition[] GetXmlnsDefinitions() => Metadata.GetXmlnsDefinitions();

    /// <summary>Runs the WinUI message loop until the window closes.</summary>
    public static void Run(AppSettings settings, Func<Window> createWindow)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(callbackParams =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new RouterApp(settings, createWindow);
        });
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Resources.MergedDictionaries.Add(new XamlControlsResources());
        window = createWindow();
        window.Closed += (_, _) => Exit();
        window.Activate();
    }
}

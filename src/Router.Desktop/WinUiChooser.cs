using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Windows.Routing;
using ChromeUrlRouter.Windows.Settings;

namespace ChromeUrlRouter.Desktop;

/// <summary>Shows the WinUI chooser and blocks until the user decides. WinUI is started only here.</summary>
internal sealed class WinUiChooser(AppSettings settings, string language) : IProfileChooser
{
    public ChooserDecision? Choose(RouterConfiguration configuration, Uri url)
    {
        var model = ChooserModel.Create(configuration, url);
        ChooserDecision? decision = null;
        RouterApp.Run(settings, () => new ChooserWindow(model, settings, language, result => decision = result));
        return decision;
    }
}

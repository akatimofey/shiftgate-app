using System.Diagnostics;
using System.Runtime.InteropServices;
using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Windows.Chrome;
using ChromeUrlRouter.Windows.Configuration;
using ChromeUrlRouter.Windows.Localization;
using ChromeUrlRouter.Windows.Routing;
using ChromeUrlRouter.Windows.Settings;
using ChromeUrlRouter.Windows.Shell;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace ChromeUrlRouter.Desktop;

/// <summary>
/// Settings (FR-05..FR-08, FR-15, FR-16, FR-18, FR-19) as in design/ui-mockups: Routing rules, Browser profiles,
/// Link history, General.
/// Every change is validated and saved immediately with Undo; a concurrent change (another editor, the chooser's
/// "Always open … in") is detected by ConfigStore and the page reloads instead of overwriting it.
/// </summary>
internal sealed partial class SettingsWindow : Window
{
    private const string PageRules = "rules";
    private const string PageProfiles = "profiles";
    private const string PageGeneral = "general";
    private const string PageHistory = "history";
    private const string PageAbout = "about";

    private readonly ConfigStore configStore;
    private readonly string historyDirectory;
    private readonly IconService icons;
    private readonly WindowsIntegrationStore integration;
    private readonly RouterPaths paths;
    private ImportedIconSource? iconSource;

    // Hidden host for rendering generated icons (RenderTargetBitmap needs an element in the live tree).
    private readonly Canvas renderHost = new() { IsHitTestVisible = false, Width = 0, Height = 0 };
    private readonly AppSettingsStore settingsStore;
    private readonly DataDirectoryResolver dataDirectories = DataDirectoryResolver.CreateDefault();
    private readonly NavigationView navigation = new();
    private readonly ScrollViewer pageHost = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly TextBlock titleText = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly InfoBar toast = new() { IsClosable = true, IsOpen = false, Margin = new Thickness(28, 0, 28, 16), VerticalAlignment = VerticalAlignment.Bottom };
    private AppSettings settings;
    private string language;
    private ConfigSnapshot? snapshot;
    private ConfigException? loadError;
    private sealed record ConfigUndo(RouterConfiguration Previous, string CommittedText);

    private ConfigUndo? undo;
    private string page = PageRules;

    public SettingsWindow(ConfigStore configStore, AppSettingsStore settingsStore, AppSettings settings, string language, RouterPaths paths)
    {
        this.configStore = configStore;
        this.paths = paths;
        historyDirectory = paths.HistoryDirectory;
        icons = new IconService(paths.IconsDirectory, TimeProvider.System);
        integration = new WindowsIntegrationStore(paths.IntegrationPath);
        this.settingsStore = settingsStore;
        this.settings = settings;
        this.language = language;

        Ui.SetAppIcon(this);

        // The system caption follows the app theme, not only the Windows default mode.
        AppWindow.TitleBar.PreferredTheme = settings.Theme switch
        {
            AppSettings.Light => TitleBarTheme.Light,
            AppSettings.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
        navigation.PaneDisplayMode = NavigationViewPaneDisplayMode.Left;
        navigation.IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed;
        navigation.IsSettingsVisible = false;
        navigation.IsPaneToggleButtonVisible = false;
        navigation.OpenPaneLength = 240;
        navigation.SelectionChanged += (_, args) =>
        {
            if (args.SelectedItem is NavigationViewItem { Tag: string tag } && tag != page)
            {
                page = tag;
                historyCache = null;
                toast.IsOpen = false;
                RenderPage();
            }
        };

        var contentGrid = new Grid();
        contentGrid.Children.Add(pageHost);
        contentGrid.Children.Add(toast);
        navigation.Content = contentGrid;

        // Own title row in the content area: the system-drawn caption picks up Mica (wallpaper tint) even
        // without a backdrop on the window, so the whole window, caption included, uses the plain background.
        var root = new Grid { Background = Ui.WindowBackground() };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Padding = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (Ui.AppIconImage(16) is { } icon)
        {
            titleRow.Children.Add(icon);
        }

        titleRow.Children.Add(titleText);
        root.Children.Add(titleRow);
        Grid.SetRow(navigation, 1);
        root.Children.Add(navigation);
        Grid.SetRow(renderHost, 1);
        root.Children.Add(renderHost);
        Content = root;
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        SetTitleBar(titleRow);

        // Coming back to Settings (for example after opening a link from Teams) shows new history entries.
        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated && page == PageHistory && historyCache is not null)
            {
                RefreshHistory();
            }
        };

        Reload();
        RenderShell();
        PlaceWindow(1100, 780);
    }

    private string T(UiKey key, params (string Name, string Value)[] values) => UiStrings.Get(language, key, values);

    /// <summary>Navigation items in the current language; keeps the current page selected.</summary>
    private void RenderShell()
    {
        Title = T(UiKey.SettingsTitle);
        titleText.Text = Title;
        navigation.MenuItems.Clear();
        NavigationViewItem? selected = null;
        foreach (var (tag, key, glyph) in new[] { (PageRules, UiKey.NavRules, ""), (PageProfiles, UiKey.NavProfiles, ""), (PageHistory, UiKey.NavHistory, "\uE81C"), (PageGeneral, UiKey.NavGeneral, ""), (PageAbout, UiKey.NavAbout, "") })
        {
            var item = new NavigationViewItem { Content = T(key), Tag = tag, Icon = new FontIcon { Glyph = glyph } };
            navigation.MenuItems.Add(item);
            if (tag == page)
            {
                selected = item;
            }
        }

        navigation.SelectedItem = selected;
        RenderPage();
    }

    /// <summary>Profile icons for this render (the icon choices are read once per page, Chrome is looked up on first use).</summary>
    private ImportedIconSource IconSource => iconSource ??= new ImportedIconSource(paths.IconsDirectory, paths.IntegrationPath, () => ChromeLocator.CreateDefault().TryFind());

    private void RenderPage()
    {
        iconSource = null;
        var body = new StackPanel { Spacing = 20, Padding = new Thickness(28, 20, 28, 96), MaxWidth = 1040, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (page == PageAbout)
        {
            // Independent of the configuration: About also opens when config.json cannot be read.
            BuildAboutPage(body);
        }
        else if (snapshot is null)
        {
            body.Children.Add(Ui.PageHeader(T(UiKey.NavRules), T(UiKey.FailInvalidConfiguration)));
            body.Children.Add(Ui.Text(configStore.ConfigPath, 13, secondary: true, wrap: true));
            if (loadError is not null)
            {
                body.Children.Add(Ui.Text(loadError.Message, 12, secondary: true, wrap: true));
            }
        }
        else
        {
            switch (page)
            {
                case PageProfiles:
                    BuildProfilesPage(body, snapshot.Configuration);
                    break;
                case PageGeneral:
                    BuildGeneralPage(body);
                    break;
                case PageHistory:
                    BuildHistoryPage(body, snapshot.Configuration);
                    break;
                default:
                    BuildRulesPage(body, snapshot.Configuration);
                    break;
            }
        }

        pageHost.Content = body;
    }

    private void Reload()
    {
        try
        {
            snapshot = configStore.Load();
            loadError = null;
        }
        catch (ConfigException ex)
        {
            snapshot = null;
            loadError = ex;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            snapshot = null;
            loadError = null;
        }
    }

    /// <summary>Validates and saves a changed configuration immediately; offers Undo for ordinary edits.</summary>
    private bool SaveConfig(RouterConfiguration updated, UiKey toastKey, string item, bool undoable = true, string? expectedText = null)
    {
        if (snapshot is null)
        {
            return false;
        }

        var previous = snapshot;

        try
        {
            snapshot = configStore.SaveCommitted(updated, expectedText ?? previous.OriginalText);
        }
        catch (ConfigConflictException)
        {
            Reload();
            undo = null;
            ShowToast(T(UiKey.ToastChangedElsewhere), InfoBarSeverity.Warning, offerUndo: false);
            RenderPage();
            return false;
        }
        catch (Exception ex) when (ex is ConfigException or IOException or UnauthorizedAccessException)
        {
            ShowToast(T(UiKey.ToastSaveFailed), InfoBarSeverity.Error, offerUndo: false);
            RenderPage();
            return false;
        }

        undo = undoable ? new ConfigUndo(previous.Configuration, snapshot.OriginalText) : null;
        try
        {
            RenderPage();
            ShowToast(T(toastKey, ("item", item)), InfoBarSeverity.Success, undoable);
        }
        catch (Exception ex) when (ex is ConfigException or IOException or UnauthorizedAccessException or COMException)
        {
            ShowToast(T(UiKey.ToastSavedRefreshFailed), InfoBarSeverity.Warning, undoable);
        }

        return true;
    }

    private void ShowToast(string message, InfoBarSeverity severity, bool offerUndo)
    {
        toast.Message = message;
        toast.Severity = severity;
        if (offerUndo && undo is { } change)
        {
            var undoButton = new Button { Content = T(UiKey.Undo) };
            undoButton.Click += (_, _) =>
            {
                if (ReferenceEquals(undo, change))
                {
                    undo = null;
                    SaveConfig(change.Previous, UiKey.ToastUndone, string.Empty, undoable: false, expectedText: change.CommittedText);
                }
            };
            toast.ActionButton = undoButton;
        }
        else
        {
            toast.ActionButton = null;
        }

        toast.IsOpen = true;
    }

    private bool SaveSettings(Func<AppSettings, AppSettings> edit)
    {
        try
        {
            settings = settingsStore.Update(edit);
            ShowToast(T(UiKey.ToastSettingsSaved), InfoBarSeverity.Success, offerUndo: false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            ShowToast(T(UiKey.ToastSaveFailed), InfoBarSeverity.Error, offerUndo: false);
            return false;
        }
    }

    /// <summary>The theme of a running WinUI app is fixed at start-up, so Settings reopen to apply it.</summary>
    private void RestartSettings()
    {
        string? exe = Environment.ProcessPath;
        if (exe is null)
        {
            return;
        }

        var start = new ProcessStartInfo(exe) { UseShellExecute = false };
        start.ArgumentList.Add(ChromeUrlRouter.Windows.Routing.CommandLine.SettingsSwitch);
        using (Process.Start(start))
        {
        }

        Close();
    }

    private void PlaceWindow(double width, double height)
    {
        var point = GetCursorPos(out var cursor) ? new PointInt32(cursor.X, cursor.Y) : new PointInt32(0, 0);
        var area = DisplayArea.GetFromPoint(point, DisplayAreaFallback.Nearest).WorkArea;
        double scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        int w = Math.Min((int)(width * scale), area.Width);
        int h = Math.Min((int)(height * scale), area.Height);
        AppWindow.MoveAndResize(new RectInt32(area.X + ((area.Width - w) / 2), area.Y + ((area.Height - h) / 2), w, h));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}

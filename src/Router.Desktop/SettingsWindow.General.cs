using System.Globalization;
using ChromeUrlRouter.Windows.Chrome;
using ChromeUrlRouter.Windows.Localization;
using ChromeUrlRouter.Windows.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ChromeUrlRouter.Desktop;

/// <summary>General page: language, theme, chooser style, safety checks (live), settings files.</summary>
internal sealed partial class SettingsWindow
{
    private void BuildGeneralPage(StackPanel body)
    {
        body.Children.Add(Ui.PageHeader(T(UiKey.NavGeneral), T(UiKey.GeneralSub)));

        string currentLanguage = UiStrings.ResolveLanguage(settings.Language, CultureInfo.CurrentUICulture);
        var languages = Choice(T(UiKey.LanguageTitle), ["English", "Українська"], currentLanguage == AppSettings.Ukrainian ? 1 : 0, index =>
        {
            string code = index == 1 ? AppSettings.Ukrainian : AppSettings.English;
            if (SaveSettings(current => current with { Language = code }))
            {
                language = code;
                RenderShell();
            }
            else
            {
                RenderPage();
            }
        });
        body.Children.Add(Ui.SettingRow(T(UiKey.LanguageTitle), T(UiKey.LanguageSub), languages));

        string[] themeIds = [AppSettings.System, AppSettings.Light, AppSettings.Dark];
        var themes = Choice(T(UiKey.ThemeTitle), [T(UiKey.ThemeSystem), T(UiKey.ThemeLight), T(UiKey.ThemeDark)], Array.IndexOf(themeIds, settings.Theme), index =>
        {
            if (SaveSettings(current => current with { Theme = themeIds[index] }))
            {
                RestartSettings();
            }
            else
            {
                RenderPage();
            }
        });
        body.Children.Add(Ui.SettingRow(T(UiKey.ThemeTitle), T(UiKey.ThemeSub) + " " + T(UiKey.ThemeRestartNote), themes));

        var names = new ToggleSwitch { IsOn = settings.ShowNames, IsEnabled = settings.IsMinimal, OnContent = string.Empty, OffContent = string.Empty, MinWidth = 0 };
        AutomationProperties.SetName(names, T(UiKey.ShowNamesTitle));
        names.Toggled += (_, _) =>
        {
            SaveSettings(current => current with { ShowNames = names.IsOn });
            RenderPage();
        };
        body.Children.Add(BuildChooserStyleCard());
        body.Children.Add(Ui.SettingRow(T(UiKey.ShowNamesTitle), T(UiKey.ShowNamesSub), names));

        var safeLinksNote = new ToggleSwitch { IsOn = settings.ShowSafeLinksNote, OnContent = string.Empty, OffContent = string.Empty, MinWidth = 0 };
        AutomationProperties.SetName(safeLinksNote, T(UiKey.SafeLinksNoteTitle));
        safeLinksNote.Toggled += (_, _) =>
        {
            SaveSettings(current => current with { ShowSafeLinksNote = safeLinksNote.IsOn });
            RenderPage();
        };
        body.Children.Add(Ui.SettingRow(T(UiKey.SafeLinksNoteTitle), T(UiKey.SafeLinksNoteSub), safeLinksNote));

        body.Children.Add(BuildHistorySettingsCard());
        body.Children.Add(BuildChecksCard());

        var files = new StackPanel { Spacing = 4 };
        files.Children.Add(Ui.Text(T(UiKey.FilesTitle), 16, bold: true));
        var pathRow = new Grid { ColumnSpacing = 4 };
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var path = Ui.Text(configStore.ConfigPath, 13, wrap: true);
        path.IsTextSelectionEnabled = true;
        path.VerticalAlignment = VerticalAlignment.Center;
        pathRow.Children.Add(path);
        var openFolder = Ui.IconButton("", T(UiKey.OpenConfigFolder), (_, _) => OpenFolder(Path.GetDirectoryName(configStore.ConfigPath)!));
        openFolder.Width = 32;
        openFolder.Height = 28;
        Grid.SetColumn(openFolder, 1);
        pathRow.Children.Add(openFolder);
        files.Children.Add(pathRow);
        files.Children.Add(Ui.Text(T(UiKey.FilesSub), 12, secondary: true, wrap: true));
        var version = Ui.Text(T(UiKey.VersionLabel, ("version", ChromeUrlRouter.Windows.AppVersion.Current)), 12, secondary: true);
        version.IsTextSelectionEnabled = true;
        version.Margin = new Thickness(0, 6, 0, 0);
        files.Children.Add(version);
        body.Children.Add(Ui.Card(files));
    }

    /// <summary>
    /// Chooser style as two clickable previews: a schematic Standard window (heading, address, list, Cancel) and the
    /// compact Minimal window (Esc, address, profile icons), drawn in the colors of the user's own profiles.
    /// </summary>
    private Border BuildChooserStyleCard()
    {
        var texts = new StackPanel();
        texts.Children.Add(Ui.Text(T(UiKey.ChooserStyleTitle), 14, bold: true));
        texts.Children.Add(Ui.Text(T(settings.IsMinimal ? UiKey.MinimalSub : UiKey.StandardSub), 12, secondary: true, wrap: true));

        string[] colors = (snapshot?.Configuration.Profiles.Where(p => !p.Archived).Select(p => p.Color).Take(3).ToArray() is { Length: > 0 } own ? own : [])
            .Concat(["#375C41", "#005C96", "#A6192D"]).Take(3).ToArray();
        var tiles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        tiles.Children.Add(StyleTile(T(UiKey.StyleStandard), StandardPreview(colors), selected: !settings.IsMinimal, AppSettings.Standard));
        tiles.Children.Add(StyleTile(T(UiKey.StyleMinimal), MinimalPreview(colors), selected: settings.IsMinimal, AppSettings.Minimal));

        var stack = new StackPanel { Spacing = 14 };
        stack.Children.Add(texts);
        stack.Children.Add(tiles);
        return Ui.Card(stack);
    }

    private Button StyleTile(string label, UIElement preview, bool selected, string style)
    {
        var area = new Border
        {
            Width = 200,
            Height = 136,
            CornerRadius = new CornerRadius(6),
            Background = Ui.Res("SolidBackgroundFillColorBaseBrush"),
            Child = preview,
        };
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(area);
        var caption = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        if (selected)
        {
            caption.Children.Add(new FontIcon { Glyph = "\uE73E", FontSize = 12, Foreground = Ui.Res("AccentTextFillColorPrimaryBrush"), VerticalAlignment = VerticalAlignment.Center });
        }

        caption.Children.Add(Ui.Text(label, 13, bold: selected));
        content.Children.Add(caption);

        var tile = new Button
        {
            Content = content,
            Padding = new Thickness(8),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(selected ? 2 : 1),
            BorderBrush = Ui.Res(selected ? "AccentFillColorDefaultBrush" : "CardStrokeColorDefaultBrush"),
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
        };
        tile.Resources["ButtonBorderBrushPointerOver"] = Ui.Res(selected ? "AccentFillColorDefaultBrush" : "ControlStrokeColorDefaultBrush");
        AutomationProperties.SetName(tile, T(UiKey.ChooserStyleTitle) + ": " + label);
        if (selected)
        {
            AutomationProperties.SetItemStatus(tile, "Selected");
        }

        tile.Click += (_, _) =>
        {
            if (settings.ChooserStyle != style)
            {
                SaveSettings(current => current with { ChooserStyle = style });
                RenderPage();
            }
        };
        return tile;
    }

    // Schematic shapes only: bars stand for text, squares for profile icons.
    private static Border Bar(double width, double height, string brush, double radius = 2) => new()
    {
        Width = width,
        Height = height,
        CornerRadius = new CornerRadius(radius),
        Background = Ui.Res(brush),
        HorizontalAlignment = HorizontalAlignment.Left,
    };

    private static Border Square(string color, double size, double radius) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(radius),
        Background = Ui.ColorBrush(color),
    };

    private static Border MiniWindow(UIElement content, double width, double height) => new()
    {
        Width = width,
        Height = height,
        CornerRadius = new CornerRadius(5),
        BorderThickness = new Thickness(1),
        BorderBrush = Ui.Res("CardStrokeColorDefaultBrush"),
        Background = Ui.Res("CardBackgroundFillColorDefaultBrush"),
        Child = content,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static Border StandardPreview(string[] colors)
    {
        var stack = new StackPanel { Spacing = 5, Padding = new Thickness(8, 6, 8, 6) };
        stack.Children.Add(Bar(46, 4, "ControlStrongFillColorDisabledBrush"));
        stack.Children.Add(Bar(70, 6, "TextFillColorPrimaryBrush"));
        stack.Children.Add(Bar(132, 9, "ControlStrokeColorDefaultBrush", 3));
        foreach (string color in colors)
        {
            var row = new Grid { ColumnSpacing = 5, Height = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(Square(color, 10, 2));
            var name = Bar(42, 4, "TextFillColorSecondaryBrush");
            name.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(name, 1);
            row.Children.Add(name);
            var key = Bar(7, 7, "ControlStrokeColorDefaultBrush", 1);
            key.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(key, 2);
            row.Children.Add(key);
            stack.Children.Add(row);
        }

        var cancel = new Border { Width = 30, Height = 10, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), BorderBrush = Ui.Res("ControlStrongStrokeColorDefaultBrush"), HorizontalAlignment = HorizontalAlignment.Right };
        stack.Children.Add(cancel);
        return MiniWindow(stack, 156, 120);
    }

    private Border MinimalPreview(string[] colors)
    {
        var stack = new StackPanel { Spacing = 6, Padding = new Thickness(7, 6, 7, 7) };
        var top = new Grid { Height = 8 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.Children.Add(new Border { Width = 14, Height = 8, CornerRadius = new CornerRadius(2), BorderThickness = new Thickness(1), BorderBrush = Ui.Res("ControlStrongStrokeColorDefaultBrush") });
        var address = Bar(44, 4, "TextFillColorPrimaryBrush");
        address.HorizontalAlignment = HorizontalAlignment.Right;
        address.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(address, 1);
        top.Children.Add(address);
        stack.Children.Add(top);

        var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (string color in colors)
        {
            var tile = new StackPanel { Spacing = 3 };
            tile.Children.Add(Square(color, 20, 4));
            if (settings.ShowNames)
            {
                var name = Bar(16, 3, "TextFillColorSecondaryBrush");
                name.HorizontalAlignment = HorizontalAlignment.Center;
                tile.Children.Add(name);
            }

            icons.Children.Add(tile);
        }

        stack.Children.Add(icons);
        return MiniWindow(stack, 94, settings.ShowNames ? 54 : 48);
    }

    /// <summary>Link History switch (off by default) and, when on, the retention choice (FR-19).</summary>
    private Border BuildHistorySettingsCard()
    {
        var toggle = new ToggleSwitch { IsOn = settings.HistoryEnabled, IsEnabled = !privacyBusy, OnContent = string.Empty, OffContent = string.Empty, MinWidth = 0 };
        AutomationProperties.SetName(toggle, T(UiKey.HistSettingsTitle));
        toggle.Toggled += (_, _) => SetHistoryEnabled(toggle.IsOn);

        var top = new Grid { ColumnSpacing = 16 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text(T(UiKey.HistSettingsTitle), 14, bold: true));
        texts.Children.Add(Ui.Text(T(UiKey.HistSettingsSub), 12, secondary: true, wrap: true));
        top.Children.Add(texts);
        Grid.SetColumn(toggle, 1);
        top.Children.Add(toggle);

        var stack = new StackPanel { Spacing = 14 };
        stack.Children.Add(top);
        stack.Children.Add(BuildSanitizeRow());
        if (settings.HistoryEnabled)
        {
            bool twelve = settings.HistoryRetention == AppSettings.TwelveMonths;
            var retention = Choice(T(UiKey.RetentionTitle), [T(UiKey.Retention12), T(UiKey.RetentionProfile)], twelve ? 0 : 1, index =>
                SetHistoryRetention(index == 0 ? AppSettings.TwelveMonths : AppSettings.UntilProfileRemoved));
            var row = new Grid { ColumnSpacing = 16, Padding = new Thickness(0, 12, 0, 0), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Ui.Res("CardStrokeColorDefaultBrush") };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var retentionTexts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            retentionTexts.Children.Add(Ui.Text(T(UiKey.RetentionTitle), 14));
            retentionTexts.Children.Add(Ui.Text(T(twelve ? UiKey.Retention12Sub : UiKey.RetentionProfileSub), 12, secondary: true, wrap: true));
            row.Children.Add(retentionTexts);
            Grid.SetColumn(retention, 1);
            row.Children.Add(retention);
            stack.Children.Add(row);
        }

        return Ui.Card(stack);
    }

    /// <summary>"Remove sensitive URL data": always visible, disabled (value kept) while history is off.</summary>
    private Grid BuildSanitizeRow()
    {
        bool enabled = settings.HistoryEnabled && !privacyBusy;
        var toggle = new ToggleSwitch { IsOn = settings.RemoveSensitiveUrlData, IsEnabled = enabled, OnContent = string.Empty, OffContent = string.Empty, MinWidth = 0 };
        AutomationProperties.SetName(toggle, T(UiKey.SanitizeTitle));
        AutomationProperties.SetHelpText(toggle, T(UiKey.SanitizeSub));
        toggle.Toggled += (_, _) => SetRemoveSensitiveUrlData(toggle.IsOn);

        var row = new Grid { ColumnSpacing = 16, Padding = new Thickness(0, 12, 0, 0), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Ui.Res("CardStrokeColorDefaultBrush") };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = Ui.Text(T(UiKey.SanitizeTitle), 14);
        var sub = Ui.Text(T(UiKey.SanitizeSub), 12, secondary: true, wrap: true);
        if (!settings.HistoryEnabled)
        {
            title.Foreground = Ui.Res("TextFillColorDisabledBrush");
            sub.Foreground = Ui.Res("TextFillColorDisabledBrush");
        }

        texts.Children.Add(title);
        texts.Children.Add(sub);
        row.Children.Add(texts);
        Grid.SetColumn(toggle, 1);
        row.Children.Add(toggle);
        return row;
    }

    private static RadioButtons Choice(string accessibleName, string[] options, int selected, Action<int> onChange)
    {
        var choice = new RadioButtons { MaxColumns = options.Length };
        foreach (string option in options)
        {
            choice.Items.Add(option);
        }

        choice.SelectedIndex = Math.Max(0, selected);
        AutomationProperties.SetName(choice, accessibleName);
        choice.SelectionChanged += (_, _) =>
        {
            if (choice.SelectedIndex >= 0 && choice.SelectedIndex != selected)
            {
                onChange(choice.SelectedIndex);
            }
        };
        return choice;
    }

    /// <summary>Live results of the same checks the router performs before every launch (read-only).</summary>
    private Border BuildChecksCard()
    {
        bool chromeOk = ChromeLocator.CreateDefault().TryFind() is not null;
        bool policyOk = !ChromePolicyGuard.CreateDefault().IsUserDataDirManaged();
        bool foldersOk = true;
        if (snapshot is not null)
        {
            var guard = ProfileIsolationGuard.CreateDefault();
            foreach (var profile in snapshot.Configuration.Profiles)
            {
                try
                {
                    guard.EnsureNoLinks(dataDirectories.Root, dataDirectories.Resolve(profile));
                }
                catch (ProfileIsolationException)
                {
                    foldersOk = false;
                }
            }
        }

        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(Ui.Text(T(UiKey.ChecksTitle), 16, bold: true));
        stack.Children.Add(CheckRow(chromeOk, T(chromeOk ? UiKey.CheckChromeOk : UiKey.CheckChromeFail), null));
        stack.Children.Add(CheckRow(policyOk, T(policyOk ? UiKey.CheckPolicyOk : UiKey.CheckPolicyFail), null));
        stack.Children.Add(CheckRow(foldersOk, T(foldersOk ? UiKey.CheckFoldersOk : UiKey.CheckFoldersFail), null));
        stack.Children.Add(CheckRow(true, T(UiKey.CheckPrivacy), T(UiKey.CheckPrivacyDetail)));
        return Ui.Card(stack);
    }

    private static Grid CheckRow(bool ok, string title, string? detail)
    {
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new FontIcon
        {
            Glyph = ok ? "" : "",
            FontSize = 16,
            Foreground = Ui.Res(ok ? "SystemFillColorSuccessBrush" : "SystemFillColorCautionBrush"),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0),
        });
        var texts = new StackPanel();
        texts.Children.Add(Ui.Text(title, 14, bold: true, wrap: true));
        if (detail is not null)
        {
            texts.Children.Add(Ui.Text(detail, 12, secondary: true, wrap: true));
        }

        Grid.SetColumn(texts, 1);
        row.Children.Add(texts);
        return row;
    }
}

using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;
using ChromeUrlRouter.Windows.Chrome;
using ChromeUrlRouter.Windows.History;
using ChromeUrlRouter.Windows.Localization;
using ChromeUrlRouter.Windows.Settings;
using ChromeUrlRouter.Windows.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ChromeUrlRouter.Desktop;

/// <summary>
/// Browser profiles page (FR-06..FR-08): cards, add client, edit name/color, open Chrome to set up, archive/restore,
/// remove from the router, profile lock (schema 4). Chrome data is never deleted; Personal is always locked.
/// </summary>
internal sealed partial class SettingsWindow
{
    private static readonly string[] Palette =
    [
        "#375C41", "#005C96", "#A6192D", "#6B4FA0", "#0E7C86", "#B4009E",
        "#8A5A00", "#5C6B00", "#C239B3", "#2D7D9A", "#E3008C", "#4A5459",
    ];

    private void BuildProfilesPage(StackPanel body, RouterConfiguration config)
    {
        var header = new Grid { ColumnSpacing = 16 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(Ui.PageHeader(T(UiKey.NavProfiles), T(UiKey.ProfilesSub)));
        var add = Ui.AccentButton(T(UiKey.AddClient));
        add.VerticalAlignment = VerticalAlignment.Bottom;
        add.Click += async (_, _) => await ShowProfileDialogAsync(config, existing: null);
        Grid.SetColumn(add, 1);
        header.Children.Add(add);
        body.Children.Add(header);

        body.Children.Add(CardGrid(config, config.Profiles.Where(p => !p.Archived)));
        var archived = config.Profiles.Where(p => p.Archived).ToArray();
        if (archived.Length > 0)
        {
            body.Children.Add(Ui.Text(T(UiKey.ArchivedHeading), 16, bold: true));
            body.Children.Add(CardGrid(config, archived));
        }
    }

    /// <summary>Cards of equal width in a compact masonry layout (an expanded card never pushes the others down a row).</summary>
    private MasonryPanel CardGrid(RouterConfiguration config, IEnumerable<BrowserProfile> profiles)
    {
        var grid = new MasonryPanel { ColumnWidth = 368, Spacing = 12 };
        foreach (var profile in profiles)
        {
            grid.Children.Add(ProfileCard(config, profile));
        }

        return grid;
    }

    private Border ProfileCard(RouterConfiguration config, BrowserProfile profile)
    {
        string dataDirectory = dataDirectories.Resolve(profile);
        bool ready = Directory.Exists(dataDirectory);
        bool locked = ProfileLifecycle.IsLocked(profile);

        var top = new Grid { ColumnSpacing = 12 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var swatch = Ui.Swatch(profile.Color, Ui.InitialOf(profile.Name), 40, 8, 17);
        ProfileIcons.Attach(swatch, IconSource, profile.Id, 40);
        swatch.Opacity = profile.Archived ? 0.7 : 1;
        top.Children.Add(swatch);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Ui.Text(profile.Name, 16, bold: true));
        names.Children.Add(Ui.Text(UiStrings.RuleCount(language, RuleFilter.CountFor(config, profile.Id)) + " · " + T(ready ? UiKey.FolderReady : UiKey.FolderNotOpened), 12, secondary: true));
        Grid.SetColumn(names, 1);
        top.Children.Add(names);

        // The folder path with a button that opens it in File Explorer (only once Chrome has created it).
        var path = new Grid { ColumnSpacing = 4 };
        path.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        path.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var pathText = Ui.Text(dataDirectory, 12, secondary: true);
        pathText.VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(pathText, dataDirectory);
        path.Children.Add(pathText);
        if (ready)
        {
            var openFolder = Ui.IconButton("", T(UiKey.OpenFolder), (_, _) => OpenFolder(dataDirectory));
            openFolder.Height = 28;
            openFolder.Width = 32;
            Grid.SetColumn(openFolder, 1);
            path.Children.Add(openFolder);
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (!profile.Archived)
        {
            var open = new Button { Content = T(ready ? UiKey.OpenChrome : UiKey.OpenToSetUp) };
            open.Click += (_, _) => OpenChrome(profile);
            actions.Children.Add(open);
        }

        var edit = new Button { Content = T(UiKey.Edit) };
        edit.Click += async (_, _) => await ShowProfileDialogAsync(config, profile);
        actions.Children.Add(edit);

        actions.Children.Add(LockControl(config, profile));
        // Second row for lifecycle actions, so long labels (Ukrainian) never get cut off.
        var lifecycle = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (settings.HistoryEnabled)
        {
            var history = new Button { Content = T(UiKey.HistoryButton) };
            history.Click += (_, _) => OpenHistoryFor(profile.Id);
            lifecycle.Children.Add(history);
        }

        if (!locked)
        {
            var archive = new Button { Content = T(profile.Archived ? UiKey.Restore : UiKey.Archive) };
            archive.Click += (_, _) => SaveConfig(ProfileLifecycle.ToggleArchive(config, profile.Id), profile.Archived ? UiKey.ToastRestored : UiKey.ToastArchived, profile.Name);
            lifecycle.Children.Add(archive);
            var remove = new Button { Content = T(UiKey.Remove), Foreground = Ui.Res("SystemFillColorCriticalBrush"), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0) };
            remove.Click += async (_, _) => await ConfirmRemoveAsync(config, profile);
            lifecycle.Children.Add(remove);
        }

        var stack = new StackPanel { Spacing = 12 };
        stack.Children.Add(top);
        stack.Children.Add(path);
        stack.Children.Add(actions);
        if (lifecycle.Children.Count > 0)
        {
            stack.Children.Add(lifecycle);
        }

        stack.Children.Add(IntegrationSection(config, profile));
        var card = Ui.Card(stack);
        card.Width = 368;
        card.VerticalAlignment = VerticalAlignment.Top;
        AutomationProperties.SetName(card, profile.Name);
        return card;
    }

    /// <summary>
    /// Schema 4 profile lock. Personal: a fixed "Permanent" label. Others: a lock button; unlocking asks first, locking
    /// is immediate (an archived profile is restored before it can be locked). Locked profiles cannot be renamed,
    /// archived or removed. Chrome data is never touched either way.
    /// </summary>
    private UIElement LockControl(RouterConfiguration config, BrowserProfile profile)
    {
        bool locked = ProfileLifecycle.IsLocked(profile);
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(new FontIcon { Glyph = locked ? "\uE72E" : "\uE785", FontSize = 12, Foreground = Ui.Res("TextFillColorSecondaryBrush") });
        content.Children.Add(Ui.Text(T(profile.Id == ProfileIds.Personal ? UiKey.Permanent : locked ? UiKey.Locked : UiKey.Unlocked), 12, secondary: true));
        if (profile.Id == ProfileIds.Personal)
        {
            content.VerticalAlignment = VerticalAlignment.Center;
            content.Margin = new Thickness(6, 0, 0, 0);
            return content;
        }

        var button = new Button
        {
            Content = content,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(6, 4, 6, 4),
            IsEnabled = locked || !profile.Archived,
        };
        string tip = T(locked ? UiKey.LockTip : UiKey.UnlockTip);
        ToolTipService.SetToolTip(button, tip);
        AutomationProperties.SetName(button, tip);
        button.Click += async (_, _) =>
        {
            if (locked)
            {
                var dialog = new ContentDialog
                {
                    XamlRoot = Content.XamlRoot,
                    Title = T(UiKey.ConfirmUnlockTitle, ("name", profile.Name)),
                    Content = Ui.Text(T(UiKey.ConfirmUnlock, ("name", profile.Name)), 14, wrap: true),
                    PrimaryButtonText = T(UiKey.Unlock),
                    CloseButtonText = T(UiKey.Keep),
                    DefaultButton = ContentDialogButton.Close,
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                {
                    return;
                }
            }

            SaveConfig(ProfileLifecycle.SetLocked(config, profile.Id, !locked), locked ? UiKey.ToastUnlocked : UiKey.ToastLocked, profile.Name);
        };
        return button;
    }

    /// <summary>
    /// Opens the profile folder in File Explorer: explorer.exe from the Windows folder, the path as one argument,
    /// no shell. Nothing inside the folder is read or changed.
    /// </summary>
    private void OpenFolder(string folder)
    {
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        if (!Directory.Exists(folder) || !File.Exists(explorer))
        {
            ShowToast(T(UiKey.ToastFolderMissing), InfoBarSeverity.Warning, offerUndo: false);
            return;
        }

        try
        {
            var start = new System.Diagnostics.ProcessStartInfo(explorer) { UseShellExecute = false };
            start.ArgumentList.Add(folder);
            using (System.Diagnostics.Process.Start(start))
            {
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowToast(T(UiKey.ToastFolderMissing), InfoBarSeverity.Warning, offerUndo: false);
        }
    }

    private void OpenChrome(BrowserProfile profile)
    {
        try
        {
            ChromeLauncher.CreateDefault().Open(profile, url: null, initialize: true);
            ShowToast(T(UiKey.ToastChromeOpened, ("item", profile.Name)), InfoBarSeverity.Informational, offerUndo: false);
        }
        catch (Exception ex)
        {
            var key = ex switch
            {
                ProfileIsolationException => UiKey.FailProfileIsolation,
                ChromePolicyException => UiKey.FailManagedPolicy,
                ChromeNotTrustedException => UiKey.FailChromeNotTrusted,
                ChromeNotFoundException => UiKey.FailChromeNotFound,
                _ => UiKey.FailLaunchFailed,
            };
            ShowToast(T(key), InfoBarSeverity.Error, offerUndo: false);
        }
    }

    /// <summary>
    /// Removing a profile never touches its Chrome folder. Its link history: deleted with it under "until profile is
    /// removed"; under 12 months the user decides with a check box (off by default).
    /// </summary>
    private async Task ConfirmRemoveAsync(RouterConfiguration config, BrowserProfile profile)
    {
        int historyCount = HistoryCountFor(profile.Id);
        int shortcutCount = 0;
        try
        {
            shortcutCount = Integration.CountShortcuts(profile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            shortcutCount = 0;
        }

        bool autoDelete = settingsStore.Load().Retention == HistoryRetention.UntilProfileRemoved;
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(Ui.Text(T(UiKey.ConfirmRemove), 14, wrap: true));
        CheckBox? alsoHistory = null;
        bool hasHistory = historyCount > 0 || HistoryArtifactProfiles().Contains(profile.Id, StringComparer.Ordinal);
        if (hasHistory)
        {
            string count = Number(historyCount);
            if (autoDelete)
            {
                content.Children.Add(Ui.Text(T(UiKey.RemoveHistoryAuto, ("count", count)), 14, wrap: true));
            }
            else
            {
                alsoHistory = new CheckBox { Content = T(UiKey.RemoveHistoryToo, ("count", count)), IsChecked = false };
                content.Children.Add(alsoHistory);
            }
        }

        // Shortcuts stay by default (they still open the environment); the user can move them to the backup folder.
        CheckBox? alsoShortcuts = null;
        if (shortcutCount > 0)
        {
            alsoShortcuts = new CheckBox { Content = T(UiKey.RemoveShortcutsToo, ("count", Number(shortcutCount))), IsChecked = false };
            content.Children.Add(alsoShortcuts);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = T(UiKey.ConfirmRemoveTitle, ("name", profile.Name)),
            Content = content,
            PrimaryButtonText = T(UiKey.Remove),
            CloseButtonText = T(UiKey.Keep),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        bool deleteHistory = hasHistory && (autoDelete || alsoHistory?.IsChecked == true);
        bool moveShortcuts = alsoShortcuts?.IsChecked == true;

        // Undo cannot bring deleted history back, so it is offered only when the history stays.
        bool removed = SaveConfig(ProfileLifecycle.Remove(config, profile.Id), UiKey.ToastRemoved, profile.Name, undoable: !deleteHistory);
        if (removed && moveShortcuts)
        {
            try
            {
                Integration.RetireShortcuts(profile);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                ShowToast(T(UiKey.FailShortcutWrite), InfoBarSeverity.Error, offerUndo: false);
            }
        }

        if (removed && deleteHistory)
        {
            try
            {
                History().DeleteProfileAfterRemoval(profile.Id, explicitlySelected: alsoHistory?.IsChecked == true);
                historyCache = null;
            }
            catch (Exception ex) when (ex is ConfigException || IsHistoryFailure(ex))
            {
                ShowToast(T(UiKey.ToastHistoryDeleteIncomplete), InfoBarSeverity.Error, offerUndo: false);
            }
        }
    }

    private async Task ShowProfileDialogAsync(RouterConfiguration config, BrowserProfile? existing)
    {
        bool permanent = existing is not null && ProfileLifecycle.IsLocked(existing);
        string selectedColor = existing?.Color.ToUpperInvariant() ?? Palette[4];
        var name = new TextBox { Header = T(UiKey.NameLabel), Text = existing?.Name ?? string.Empty, MaxLength = ConfigValidator.MaxProfileNameLength, IsReadOnly = permanent };
        var error = Ui.Text(T(UiKey.NameInvalid), 12, wrap: true);
        error.Foreground = Ui.Res("SystemFillColorCriticalBrush");
        error.Visibility = Visibility.Collapsed;

        // Icon (FR Windows integration): generated from color and initials, or an imported .ico. Not for Personal,
        // which is the standard Chrome profile with Chrome's own icon.
        bool withIcon = existing is null || existing.Id != ProfileIds.Personal;
        var state = existing is null ? EnvironmentIntegration.Empty : integration.Get(existing.Id);
        var mode = state.Icon == IconOrigin.Imported && existing is not null && icons.Exists(existing.Id) ? IconOrigin.Imported : IconOrigin.Generated;
        string? pendingImport = null;
        var initialsBox = new TextBox { Header = T(UiKey.IconInitials), Text = state.Initials ?? string.Empty, PlaceholderText = ProfileInitials.Default(name.Text), MaxLength = ProfileInitials.MaxLength, Width = 120 };
        var preview = new Border { Width = 64, Height = 64, VerticalAlignment = VerticalAlignment.Bottom };
        var importButton = new Button { Content = T(UiKey.IconImport) };
        var useGenerated = new HyperlinkButton { Content = T(UiKey.IconUseGenerated), Padding = new Thickness(0) };
        var iconError = Ui.Text(T(UiKey.IconInvalid), 12, wrap: true);
        iconError.Foreground = Ui.Res("SystemFillColorCriticalBrush");
        iconError.Visibility = Visibility.Collapsed;
        string Initials() => ProfileInitials.Clean(initialsBox.Text) is { Length: > 0 } chosen ? chosen : ProfileInitials.Default(name.Text);
        string? previewFile = null;
        void UpdatePreview()
        {
            if (mode == IconOrigin.Imported)
            {
                // The frame for the real pixel size; the whole .ico in a BitmapImage shows its 16 px frame scaled up.
                string file = pendingImport ?? icons.PathFor(existing!.Id);
                if (file != previewFile)
                {
                    previewFile = file;
                    preview.Child = null;
                    ProfileIcons.AttachFile(preview, file, 64, () => preview.Child = IconRenderer.Build(selectedColor, Initials(), 64));
                }
            }
            else
            {
                previewFile = null;
                ProfileIcons.Cancel(preview);
                preview.Child = IconRenderer.Build(selectedColor, Initials(), 64);
            }

            initialsBox.IsEnabled = mode == IconOrigin.Generated;
            useGenerated.Visibility = mode == IconOrigin.Imported ? Visibility.Visible : Visibility.Collapsed;
        }

        name.TextChanged += (_, _) =>
        {
            initialsBox.PlaceholderText = ProfileInitials.Default(name.Text);
            UpdatePreview();
        };
        initialsBox.TextChanged += (_, _) => UpdatePreview();
        importButton.Click += async (_, _) =>
        {
            var picker = new global::Windows.Storage.Pickers.FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeFilter.Add(".ico");
            var picked = await picker.PickSingleFileAsync();
            if (picked is null)
            {
                return;
            }

            try
            {
                if (new FileInfo(picked.Path).Length > IcoFile.MaxBytes)
                {
                    throw new InvalidIconException();
                }

                IcoFile.Validate(await File.ReadAllBytesAsync(picked.Path));
                pendingImport = picked.Path;
                previewFile = null;
                mode = IconOrigin.Imported;
                iconError.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex) when (ex is InvalidIconException or IOException or UnauthorizedAccessException)
            {
                iconError.Visibility = Visibility.Visible;
            }

            UpdatePreview();
        };
        useGenerated.Click += (_, _) =>
        {
            mode = IconOrigin.Generated;
            pendingImport = null;
            UpdatePreview();
        };

        var colors = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 44, ItemHeight = 44 };
        var palette = Palette.Contains(selectedColor) ? Palette : [selectedColor, .. Palette];
        var swatches = new List<(Button Button, string Color)>();
        void Mark()
        {
            foreach (var (button, color) in swatches)
            {
                button.BorderThickness = new Thickness(color == selectedColor ? 3 : 0);
            }
        }

        foreach (string color in palette)
        {
            var swatch = Ui.ColorChoice(color, 36, 8);
            AutomationProperties.SetName(swatch, color);
            swatch.Click += (_, _) =>
            {
                selectedColor = color;
                Mark();
                UpdatePreview();
            };
            swatches.Add((swatch, color));
            colors.Children.Add(swatch);
        }

        Mark();
        var content = new StackPanel { Spacing = 12, MinWidth = 380 };
        content.Children.Add(name);
        content.Children.Add(error);
        content.Children.Add(Ui.Text(T(UiKey.ColorLabel), 14));
        content.Children.Add(colors);
        if (withIcon)
        {
            UpdatePreview();
            var iconRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            iconRow.Children.Add(preview);
            iconRow.Children.Add(initialsBox);
            var iconActions = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Bottom };
            iconActions.Children.Add(importButton);
            iconActions.Children.Add(useGenerated);
            iconRow.Children.Add(iconActions);
            content.Children.Add(Ui.Text(T(UiKey.IconTitle), 14));
            content.Children.Add(iconRow);
            content.Children.Add(iconError);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = T(existing is null ? UiKey.AddClientTitle : UiKey.EditProfileTitle),
            Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            PrimaryButtonText = T(UiKey.Save),
            CloseButtonText = T(UiKey.Cancel),
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            bool ok = permanent || ProfileLifecycle.IsAcceptableName(config, name.Text, existing?.Id);
            error.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
            args.Cancel = !ok;
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        string id;
        bool saved;
        if (existing is null)
        {
            var (updated, newId) = ProfileLifecycle.AddClient(config, name.Text, selectedColor, folder => Directory.Exists(Path.Combine(dataDirectories.Root, "Google", folder)));
            id = newId;
            saved = SaveConfig(updated, UiKey.ToastClientAdded, name.Text.Trim());
        }
        else
        {
            id = existing.Id;
            saved = SaveConfig(ProfileLifecycle.Edit(config, existing.Id, name.Text, selectedColor), UiKey.ToastSaved, existing.Name);
        }

        if (saved && withIcon)
        {
            await SaveIconAsync(id, mode, pendingImport, selectedColor, Initials(), ProfileInitials.Clean(initialsBox.Text));
        }
    }

    /// <summary>Stores the icon choice and writes the managed .ico (generated or imported). Shortcuts are not touched.</summary>
    private async Task SaveIconAsync(string profileId, IconOrigin mode, string? importPath, string color, string initials, string chosenInitials)
    {
        try
        {
            if (mode == IconOrigin.Imported && importPath is not null)
            {
                icons.Import(profileId, importPath);
            }
            else if (mode == IconOrigin.Generated)
            {
                icons.SaveGenerated(profileId, await IconRenderer.RenderAsync(renderHost, color, initials));
            }

            integration.Update(profileId, e => e with { Initials = chosenInitials.Length > 0 ? chosenInitials : null, Icon = mode });
        }
        catch (Exception ex) when (ex is InvalidIconException or IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            ShowToast(T(UiKey.ToastIconFailed), InfoBarSeverity.Error, offerUndo: false);
        }

        // The new icon shows at once in ShiftGate; Windows is told that the icon file and this profile's shortcuts
        // changed (paths stay, shortcuts are not rewritten); the integration status is computed again.
        ProfileIcons.Invalidate(profileId);
        InvalidateIntegration(profileId);
        var service = Integration;
        try
        {
            if (configStore.Load().Configuration.FindProfile(profileId) is { } profile)
            {
                await Task.Run(() => service.NotifyIconChanged(profile));
            }
        }
        catch (Exception ex) when (ex is ConfigException or IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            // Only a cache refresh: the icon itself is saved.
        }

        RenderPage();
    }
}

using System.Globalization;
using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Routing;
using ChromeUrlRouter.Windows.Chrome;
using ChromeUrlRouter.Windows.History;
using ChromeUrlRouter.Windows.Localization;
using ChromeUrlRouter.Windows.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using DataTransfer = global::Windows.ApplicationModel.DataTransfer;

namespace ChromeUrlRouter.Desktop;

/// <summary>
/// Link history page (FR-19) as in the SettingsHistory mock-up: profile chips (archived and removed profiles too),
/// search, day filter, grouping by day, open again in the same profile, copy, clear. URLs are shown only here and
/// never go to toasts, errors or logs.
/// </summary>
internal sealed partial class SettingsWindow
{
    private const string HistoryAll = "";
    private const string HistoryRemoved = "?removed";
    private const int HistoryPageSize = 200;

    private string historyProfile = HistoryAll;
    private string historyQuery = string.Empty;
    private DateTimeOffset? historyDay;
    private int historyLimit = HistoryPageSize;
    private IReadOnlyList<HistoryEntry>? historyCache;

    /// <summary>Read together with <see cref="historyCache"/>; null until the history page has been read.</summary>
    private HistoryHealth? historyHealth;
    private bool privacyBusy;

    private HistoryStore History() => HistoryStore.CreateDefault(historyDirectory, settings.Retention,
        () => settingsStore.Load().HistoryPolicy, settingsStore.LoadCurrentRetention,
        id => configStore.Load().Configuration.FindProfile(id) is not null);

    /// <summary>Profile card "History" button.</summary>
    private void OpenHistoryFor(string profileId)
    {
        historyProfile = profileId;
        historyQuery = string.Empty;
        historyDay = null;
        historyLimit = HistoryPageSize;
        page = PageHistory;
        toast.IsOpen = false;
        RenderShell();
    }

    /// <summary>Reloads the history page with the newest entries; filters, search and day stay as they are.</summary>
    private void RefreshHistory()
    {
        if (page != PageHistory)
        {
            return;
        }

        historyCache = null;
        RenderPage();
    }

    /// <summary>Reads (and prunes) the history once per visit; null when it could not be read.</summary>
    private IReadOnlyList<HistoryEntry>? LoadHistory()
    {
        if (historyCache is null)
        {
            try
            {
                var store = History();
                store.Prune();
                // One read of every month file for both the list and the status card (P4-HIST-01).
                var snapshot = store.ReadAllWithHealth();
                historyCache = snapshot.Entries;
                historyHealth = snapshot.Health;
            }
            catch (Exception ex) when (IsHistoryFailure(ex))
            {
                return null;
            }
        }

        return historyCache;
    }

    /// <summary>
    /// Files that the retention and "Remove sensitive URL data" leave alone, and profiles whose recording is stopped
    /// by data that could not be read. Shown on the history page only, never when a link is opened.
    /// </summary>
    private Border? BuildHistoryHealthCard(RouterConfiguration config)
    {
        if (historyHealth is not { HasIssues: true } health)
        {
            return null;
        }

        var stack = new StackPanel { Spacing = 8 };
        if (settings.HistoryEnabled)
        {
            // Only profiles still in the configuration record links, so removed ones are not listed.
            string[] names = health.RecordingBlockedProfiles
                .Select(id => config.FindProfile(id)?.Name).OfType<string>().ToArray();
            if (names.Length > 0)
            {
                stack.Children.Add(Ui.Text(T(UiKey.HistoryHealthNotRecording, ("names", string.Join(", ", names))), 14, wrap: true));
            }
        }

        if (health.UnprocessedFiles > 0)
        {
            stack.Children.Add(Ui.Text(T(UiKey.HistoryHealthUnprocessed, ("count", Number(health.UnprocessedFiles))), 14, wrap: true));
        }

        return stack.Children.Count > 0 ? Ui.Card(stack) : null;
    }

    private static bool IsHistoryFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or TimeoutException or CryptographicDataException or WaitHandleCannotBeOpenedException;

    private void BuildHistoryPage(StackPanel body, RouterConfiguration config)
    {
        body.Children.Add(Ui.PageHeader(T(UiKey.NavHistory), T(UiKey.HistorySub)));
        if (privacyBusy)
        {
            // Saved history is being sanitized: show nothing from before; the page reloads when it is done.
            body.Children.Add(Ui.Card(Ui.Text(T(UiKey.SanitizeRunning), 14, wrap: true)));
            return;
        }

        var ownedProfiles = HistoryArtifactProfiles();
        var entries = LoadHistory();
        if (entries is null)
        {
            body.Children.Add(Ui.Card(Ui.Text(T(UiKey.ToastHistoryFailed), 14, wrap: true)));
            entries = [];
        }
        else if (BuildHistoryHealthCard(config) is { } healthCard)
        {
            body.Children.Add(healthCard);
        }

        if (!settings.HistoryEnabled)
        {
            body.Children.Add(BuildHistoryOffCard(entries.Count, ownedProfiles.Count > 0));
            return;
        }

        var activeIds = config.Profiles.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        bool hasRemoved = ownedProfiles.Any(id => !activeIds.Contains(id)) || entries.Any(e => !activeIds.Contains(e.ProfileId));
        if (historyProfile != HistoryAll && historyProfile != HistoryRemoved && !activeIds.Contains(historyProfile))
        {
            historyProfile = HistoryAll;
        }

        body.Children.Add(BuildHistoryChips(config, hasRemoved));

        var list = new StackPanel();
        void RenderList()
        {
            list.Children.Clear();
            RenderHistoryList(list, config, entries, activeIds, RenderList);
        }

        body.Children.Add(BuildHistoryFilters(RenderList));
        RenderList();
        body.Children.Add(Ui.Card(list, new Thickness(0)));

        int readableCount = entries.Count(e => InScope(e, activeIds));
        bool clearAll = historyProfile == HistoryAll;
        var ownedScope = ownedProfiles.Where(id => clearAll || (historyProfile == HistoryRemoved ? !activeIds.Contains(id) : historyProfile == id)).ToArray();
        var footer = new Grid { ColumnSpacing = 12 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var note = Ui.Text(T(settings.Retention == HistoryRetention.TwelveMonths ? UiKey.HistFooter12 : UiKey.HistFooterProfile), 12, secondary: true, wrap: true);
        note.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(note);
        string scopeName = historyProfile switch
        {
            HistoryAll => string.Empty,
            HistoryRemoved => T(UiKey.RemovedProfile),
            _ => config.FindProfile(historyProfile)?.Name ?? T(UiKey.RemovedProfile),
        };
        var clear = DangerButton(historyProfile == HistoryAll ? T(UiKey.ClearAll) : T(UiKey.ClearProfile, ("name", scopeName)));
        clear.IsEnabled = ownedScope.Length > 0;
        clear.Click += async (_, _) => await ConfirmClearAsync(ownedScope, readableCount, scopeName, clearAll);
        Grid.SetColumn(clear, 1);
        footer.Children.Add(clear);
        body.Children.Add(footer);
    }

    private Border BuildHistoryOffCard(int storedCount, bool hasArtifacts)
    {
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(new FontIcon { Glyph = "", FontSize = 28, Foreground = Ui.Res("TextFillColorSecondaryBrush"), HorizontalAlignment = HorizontalAlignment.Left });
        stack.Children.Add(Ui.Text(T(UiKey.HistoryOffTitle), 16, bold: true));
        var text = Ui.Text(T(UiKey.HistoryOffText), 14, secondary: true, wrap: true);
        text.MaxWidth = 640;
        text.HorizontalAlignment = HorizontalAlignment.Left;
        stack.Children.Add(text);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        var turnOn = Ui.AccentButton(T(UiKey.HistoryTurnOn));
        turnOn.Click += (_, _) => SetHistoryEnabled(true);
        actions.Children.Add(turnOn);
        if (storedCount > 0)
        {
            var stored = Ui.Text(T(UiKey.HistoryStoredWhileOff, ("count", Number(storedCount))), 12, secondary: true);
            stored.VerticalAlignment = VerticalAlignment.Center;
            actions.Children.Add(stored);
        }

        if (hasArtifacts)
        {
            var clear = DangerButton(T(UiKey.ClearAll));
            clear.Click += async (_, _) => await ConfirmClearAsync([], storedCount, string.Empty, clearAll: true);
            actions.Children.Add(clear);
        }

        stack.Children.Add(actions);
        return Ui.Card(stack, new Thickness(24));
    }

    private WrapPanel BuildHistoryChips(RouterConfiguration config, bool hasRemoved)
    {
        var row = new WrapPanel();
        var chips = new List<(string Id, string Label)> { (HistoryAll, T(UiKey.ChipAll)) };
        chips.AddRange(config.Profiles.Select(p => (p.Id, p.Name + (p.Archived ? " · " + T(UiKey.ArchivedChip) : string.Empty))));
        if (hasRemoved)
        {
            chips.Add((HistoryRemoved, T(UiKey.RemovedProfile)));
        }

        foreach (var (id, label) in chips)
        {
            var chip = new ToggleButton { Content = label, IsChecked = historyProfile == id, CornerRadius = new CornerRadius(16) };
            chip.Click += (_, _) =>
            {
                historyProfile = id;
                historyLimit = HistoryPageSize;
                RenderPage();
            };
            row.Children.Add(chip);
        }

        return row;
    }

    private StackPanel BuildHistoryFilters(Action renderList)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var search = new TextBox { PlaceholderText = T(UiKey.HistSearch), Text = historyQuery, Width = 320 };
        AutomationProperties.SetName(search, T(UiKey.HistSearch));
        search.TextChanged += (_, _) =>
        {
            historyQuery = search.Text;
            historyLimit = HistoryPageSize;
            renderList();
        };
        row.Children.Add(search);

        var day = new CalendarDatePicker
        {
            PlaceholderText = T(UiKey.HistDay),
            Date = historyDay,
            Language = language == AppSettings.Ukrainian ? "uk-UA" : "en-GB",
            MaxDate = DateTimeOffset.Now,
        };
        AutomationProperties.SetName(day, T(UiKey.HistDay));
        var anyDay = new Button { Content = T(UiKey.HistAnyDay), Visibility = historyDay is null ? Visibility.Collapsed : Visibility.Visible };
        day.DateChanged += (_, _) =>
        {
            historyDay = day.Date;
            historyLimit = HistoryPageSize;
            anyDay.Visibility = historyDay is null ? Visibility.Collapsed : Visibility.Visible;
            renderList();
        };
        anyDay.Click += (_, _) => day.Date = null;
        row.Children.Add(day);
        row.Children.Add(anyDay);

        // Links opened while Settings stay open: reload on demand (and automatically when the window is activated).
        var refresh = Ui.IconButton("\uE72C", T(UiKey.HistRefresh), (_, _) => RefreshHistory());
        refresh.Height = 32;
        row.Children.Add(refresh);
        return row;
    }

    private bool InScope(HistoryEntry entry, HashSet<string> activeIds) => historyProfile switch
    {
        HistoryAll => true,
        HistoryRemoved => !activeIds.Contains(entry.ProfileId),
        _ => entry.ProfileId == historyProfile,
    };

    private void RenderHistoryList(StackPanel list, RouterConfiguration config, IReadOnlyList<HistoryEntry> entries, HashSet<string> activeIds, Action renderList)
    {
        string queryText = historyQuery.Trim();
        DateTime? dayFilter = historyDay?.Date;
        var matches = entries
            .Where(e => InScope(e, activeIds))
            .Where(e => dayFilter is null || e.OpenedAt.ToLocalTime().Date == dayFilter.Value)
            .Where(e => queryText.Length == 0 || SearchText(e.Url).Contains(queryText, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (matches.Length == 0)
        {
            var empty = Ui.Text(T(entries.Count == 0 ? UiKey.HistNone : UiKey.HistEmpty), 14, secondary: true, wrap: true);
            empty.Margin = new Thickness(16, 24, 16, 24);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            list.Children.Add(empty);
            return;
        }

        var culture = CultureInfo.GetCultureInfo(language == AppSettings.Ukrainian ? "uk-UA" : "en-GB");
        var today = DateTime.Now.Date;
        DateTime? currentDay = null;
        foreach (var entry in matches.Take(historyLimit))
        {
            var local = entry.OpenedAt.ToLocalTime();
            if (local.Date != currentDay)
            {
                currentDay = local.Date;
                string label = local.Date == today ? T(UiKey.Today)
                    : local.Date == today.AddDays(-1) ? T(UiKey.Yesterday)
                    : CapitalizeFirst(local.ToString("ddd, d MMMM yyyy", culture), culture);
                var heading = Ui.Text(label, 12, bold: true, secondary: true);
                heading.Margin = new Thickness(16, 12, 16, 6);
                list.Children.Add(heading);
            }

            list.Children.Add(HistoryRow(config, entry, local, culture));
        }

        if (matches.Length > historyLimit)
        {
            var more = new Button { Content = T(UiKey.HistShowMore), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 12) };
            more.Click += (_, _) =>
            {
                historyLimit += HistoryPageSize;
                renderList();
            };
            list.Children.Add(more);
        }

        var count = Ui.Text(T(UiKey.RuleListCount, ("shown", Number(Math.Min(historyLimit, matches.Length))), ("total", Number(matches.Length))), 12, secondary: true);
        count.HorizontalAlignment = HorizontalAlignment.Right;
        count.Margin = new Thickness(16, 6, 16, 10);
        list.Children.Add(count);
    }

    private Grid HistoryRow(RouterConfiguration config, HistoryEntry entry, DateTimeOffset local, CultureInfo culture)
    {
        var profile = config.FindProfile(entry.ProfileId);
        string profileName = profile?.Name ?? T(UiKey.RemovedProfile);
        string host = string.Empty, detail = entry.Url, tooltip = entry.Url;
        bool metadata = entry.Kind == HistoryEntryKind.SafeLinkMetadata;
        if (metadata)
        {
            // Safe Links with "Remove sensitive URL data": only the destination domain exists; nothing to open or copy.
            host = entry.Url;
            detail = T(UiKey.MetadataDetail) + " · " + T(UiKey.ViaSafeLinks);
            tooltip = T(UiKey.MetadataTip);
        }
        else if (Uri.TryCreate(entry.Url, UriKind.Absolute, out var uri))
        {
            // Safe Links (Teams, Outlook): show the wrapped address. "Open again" and "Copy" keep the original link,
            // so Safe Links still checks it.
            var shown = SafeLinks.TryGetDestination(uri, out var destination) ? destination : uri;
            host = shown.IdnHost;
            detail = shown.AbsolutePath + (shown.Query.Length > 0 || shown.Fragment.Length > 0 ? "?…" : string.Empty);
            if (destination is not null)
            {
                detail += " · " + T(UiKey.ViaSafeLinks);
                tooltip = destination.OriginalString + "\n" + T(UiKey.ViaSafeLinks) + " · " + uri.IdnHost;
            }
        }

        if (historyProfile == HistoryAll || historyProfile == HistoryRemoved)
        {
            detail += " · " + profileName;
        }

        var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(16, 6, 8, 6), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Ui.Res("CardStrokeColorDefaultBrush") };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var time = Ui.Text(local.ToString("HH:mm", culture), 12, secondary: true);
        time.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(time);

        var hostLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        hostLine.Children.Add(new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Center,
            Background = profile is null ? Ui.Res("ControlStrokeColorDefaultBrush") : Ui.ColorBrush(profile.Color),
        });
        hostLine.Children.Add(Ui.Text(host.Length > 0 ? host : entry.Url, 14, bold: true));
        if (entry.Kind == HistoryEntryKind.Sanitized)
        {
            var shield = new FontIcon { Glyph = "\uEA18", FontSize = 12, Foreground = Ui.Res("TextFillColorSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(shield, T(UiKey.SanitizedBadge));
            ToolTipService.SetToolTip(shield, T(UiKey.SanitizedBadge));
            hostLine.Children.Add(shield);
        }

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(hostLine);
        var detailText = Ui.Text(detail, 12, secondary: true);
        detailText.Margin = new Thickness(16, 0, 0, 0);
        texts.Children.Add(detailText);
        ToolTipService.SetToolTip(texts, tooltip);
        Grid.SetColumn(texts, 1);
        row.Children.Add(texts);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        if (!metadata)
        {
            if (profile is { Archived: false })
            {
                bool sanitized = entry.Kind == HistoryEntryKind.Sanitized;
                actions.Children.Add(Ui.IconButton("", T(UiKey.OpenAgain, ("host", host), ("name", profileName)), async (_, _) => await OpenAgainAsync(profile, entry, sanitized)));
            }

            // A sanitized entry copies what was saved; nothing is restored.
            actions.Children.Add(Ui.IconButton("", T(UiKey.CopyLink, ("host", host)), (_, _) => CopyLink(entry)));
        }
        Grid.SetColumn(actions, 2);
        row.Children.Add(actions);
        return row;
    }

    /// <summary>
    /// Opens the link again in its own profile with the same checks as routing; never another profile. A sanitized
    /// link is confirmed first: its parameters and fragment are gone and the page may differ.
    /// </summary>
    private async Task OpenAgainAsync(BrowserProfile profile, HistoryEntry entry, bool sanitized)
    {
        if (privacyBusy)
        {
            return;
        }

        if (sanitized)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = T(UiKey.OpenSanitizedTitle),
                Content = Ui.Text(T(UiKey.OpenSanitizedText), 14, wrap: true),
                PrimaryButtonText = T(UiKey.OpenSanitizedConfirm),
                CloseButtonText = T(UiKey.Cancel),
                DefaultButton = ContentDialogButton.Primary,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }
        }

        if (!privacyBusy)
        {
            OpenAgain(profile, entry);
        }
    }

    private void ShowHistoryEntryChanged()
    {
        historyCache = null;
        RenderPage();
        ShowToast(T(UiKey.HistEntryChanged), InfoBarSeverity.Warning, offerUndo: false);
    }

    private void OpenAgain(BrowserProfile profile, HistoryEntry entry)
    {
        if (!UrlPolicy.TryParse(entry.Url, out _))
        {
            ShowToast(T(UiKey.FailInvalidArguments), InfoBarSeverity.Error, offerUndo: false);
            return;
        }

        try
        {
            var launcher = ChromeLauncher.CreateDefault();
            if (!launcher.IsInitialized(profile))
            {
                ShowToast(T(UiKey.FailProfileNotInitialized), InfoBarSeverity.Error, offerUndo: false);
                return;
            }

            if (!History().TryUseSavedEntry(entry, url => launcher.Open(profile, url, initialize: false)))
            {
                ShowHistoryEntryChanged();
                return;
            }

            ShowToast(T(UiKey.ToastChromeOpened, ("item", profile.Name)), InfoBarSeverity.Informational, offerUndo: false);
        }
        catch (Exception ex)
        {
            ShowToast(T(UiStrings.HistoryOpenFailure(ex)), InfoBarSeverity.Error, offerUndo: false);
            return;
        }

        try
        {
            History().Record(profile.Id, entry.Url);
            historyCache = null;
        }
        catch (Exception ex) when (IsHistoryFailure(ex) || ex is System.Text.Json.JsonException or InvalidDataException)
        {
            // Opened; only the new history entry is missing.
        }
    }

    /// <summary>Copies the link without adding it to Windows clipboard history or cloud clipboard sync.</summary>
    private void CopyLink(HistoryEntry entry)
    {
        if (privacyBusy)
        {
            return;
        }

        bool copied = false;
        bool current;
        try
        {
            current = History().TryUseSavedEntry(entry, url =>
            {
                var package = new DataTransfer.DataPackage();
                package.SetText(url);
                try
                {
                    copied = DataTransfer.Clipboard.SetContentWithOptions(package,
                        new DataTransfer.ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false });
                }
                catch (System.Runtime.InteropServices.COMException)
                {
                    copied = false;
                }
            });
        }
        catch (Exception ex) when (IsHistoryFailure(ex))
        {
            current = false;
        }

        if (current)
        {
            ShowToast(T(UiStrings.HistoryCopyFeedback(copied)), copied ? InfoBarSeverity.Success : InfoBarSeverity.Error, offerUndo: false);
        }
        else
        {
            ShowHistoryEntryChanged();
        }
    }

    private IReadOnlyList<string> HistoryArtifactProfiles()
    {
        try
        {
            return History().ProfilesWithArtifacts();
        }
        catch (Exception ex) when (IsHistoryFailure(ex))
        {
            return [];
        }
    }

    private async Task ConfirmClearAsync(IReadOnlyList<string> profiles, int readableCount, string scopeName, bool clearAll)
    {
        string count = Number(readableCount);
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = clearAll ? T(UiKey.ClearAll) : T(UiKey.ClearProfile, ("name", scopeName)),
            Content = Ui.Text(clearAll ? T(UiKey.ClearAllConfirm, ("count", count)) : T(UiKey.ClearProfileConfirm, ("count", count), ("name", scopeName)), 14, wrap: true),
            PrimaryButtonText = T(UiKey.Delete),
            CloseButtonText = T(UiKey.Cancel),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            var store = History();
            if (clearAll)
            {
                store.Clear();
            }
            else
            {
                foreach (string id in profiles)
                {
                    store.DeleteProfile(id);
                }
            }

            historyCache = null;
            ShowToast(T(UiKey.ToastCleared), InfoBarSeverity.Success, offerUndo: false);
        }
        catch (Exception ex) when (IsHistoryFailure(ex))
        {
            historyCache = null;
            ShowToast(T(UiKey.ToastHistoryDeleteIncomplete), InfoBarSeverity.Error, offerUndo: false);
        }

        RenderPage();
    }

    /// <summary>General page switch. Turning it off asks what to do with saved links.</summary>
    private async void SetHistoryEnabled(bool enabled)
    {
        if (enabled == settings.HistoryEnabled || privacyBusy)
        {
            return;
        }

        var store = History();
        privacyBusy = true;
        try
        {
            bool deleteExisting = false;
            if (!enabled)
            {
                int stored = 0;
                bool hasArtifacts = false;
                try
                {
                    hasArtifacts = (await Task.Run(store.ProfilesWithArtifacts)).Count > 0;
                    // Counting for the prompt must not prune history before saving the user's decision.
                    stored = await Task.Run(() => store.ReadAll().Count);
                }
                catch (Exception ex) when (IsHistoryFailure(ex))
                {
                    // Turning off recording is still possible when saved links cannot be read.
                }

                if (hasArtifacts || stored > 0)
                {
                    var dialog = new ContentDialog
                    {
                        XamlRoot = Content.XamlRoot,
                        Title = T(UiKey.TurnOffTitle),
                        Content = Ui.Text(T(UiKey.TurnOffText, ("count", Number(stored))), 14, wrap: true),
                        PrimaryButtonText = T(UiKey.TurnOffKeep),
                        SecondaryButtonText = T(UiKey.TurnOffDelete),
                        CloseButtonText = T(UiKey.Cancel),
                        DefaultButton = ContentDialogButton.Primary,
                    };
                    var answer = await dialog.ShowAsync();
                    if (answer == ContentDialogResult.None)
                    {
                        return;
                    }

                    deleteExisting = answer == ContentDialogResult.Secondary;
                }
            }

            var updated = settings;
            bool complete = await Task.Run(() => store.ChangeRecording(
                () => updated = settingsStore.Update(current => current with { HistoryEnabled = enabled }),
                deleteExisting));
            settings = updated;
            historyCache = null;
            if (complete)
            {
                ShowToast(T(enabled ? UiKey.ToastHistoryOn : UiKey.ToastHistoryOff), InfoBarSeverity.Success, offerUndo: false);
            }
            else
            {
                ShowToast(T(UiKey.ToastHistoryOffDeleteIncomplete), InfoBarSeverity.Warning, offerUndo: false);
            }
        }
        catch (Exception ex) when (IsHistoryFailure(ex))
        {
            ShowToast(T(UiKey.ToastSaveFailed), InfoBarSeverity.Error, offerUndo: false);
        }
        finally
        {
            privacyBusy = false;
            RenderPage();
        }
    }

    /// <summary>Switching to 12 months deletes older links, so it is confirmed when there are any.</summary>
    private async void SetHistoryRetention(string retention)
    {
        if (retention == settings.HistoryRetention)
        {
            return;
        }

        if (retention == AppSettings.TwelveMonths)
        {
            try
            {
                int older = History().CountOlderThan(DateTimeOffset.UtcNow.AddMonths(-12));
                if (older > 0)
                {
                    var dialog = new ContentDialog
                    {
                        XamlRoot = Content.XamlRoot,
                        Title = T(UiKey.RetentionPruneTitle),
                        Content = Ui.Text(T(UiKey.RetentionPruneText, ("count", Number(older))), 14, wrap: true),
                        PrimaryButtonText = T(UiKey.Delete),
                        CloseButtonText = T(UiKey.Cancel),
                        DefaultButton = ContentDialogButton.Close,
                    };
                    if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                    {
                        RenderPage();
                        return;
                    }
                }
            }
            catch (Exception ex) when (IsHistoryFailure(ex))
            {
                ShowToast(T(UiKey.ToastHistoryFailed), InfoBarSeverity.Error, offerUndo: false);
                RenderPage();
                return;
            }
        }

        var updated = settings;
        bool cleaned;
        try
        {
            var store = History();
            cleaned = await Task.Run(() => store.ChangeRetention(
                () => updated = settingsStore.Update(current => current with { HistoryRetention = retention })));
        }
        catch (Exception ex) when (IsHistoryFailure(ex))
        {
            ShowToast(T(UiKey.ToastSaveFailed), InfoBarSeverity.Error, offerUndo: false);
            RenderPage();
            return;
        }

        settings = updated;
        historyCache = null;
        ShowToast(T(cleaned ? UiKey.ToastRetention : UiKey.ToastRetentionCleanupIncomplete),
            cleaned ? InfoBarSeverity.Success : InfoBarSeverity.Warning, offerUndo: false);
        RenderPage();
    }

    /// <summary>
    /// "Remove sensitive URL data". Turning it on with full links already saved asks whether to sanitize them too
    /// (irreversible) or to apply the option to new links only. The setting is saved and existing history sanitized
    /// under the history lock, off the UI thread, so a router process with older settings cannot add a full link
    /// afterwards. Turning it off restores nothing.
    /// </summary>
    private async void SetRemoveSensitiveUrlData(bool on)
    {
        if (on == settings.RemoveSensitiveUrlData || privacyBusy)
        {
            return;
        }

        var store = History();
        int unsanitized = 0;
        bool sanitizeExisting = false;
        privacyBusy = true;
        try
        {
            if (on)
            {
                try
                {
                    unsanitized = await Task.Run(store.CountUnsanitized);
                }
                catch (Exception ex) when (IsHistoryFailure(ex))
                {
                    ShowToast(T(UiKey.ToastHistoryFailed), InfoBarSeverity.Error, offerUndo: false);
                    return;
                }

                if (unsanitized > 0)
                {
                    var dialog = new ContentDialog
                    {
                        XamlRoot = Content.XamlRoot,
                        Title = T(UiKey.SanitizeExistingTitle),
                        Content = Ui.Text(T(UiKey.SanitizeExistingText, ("count", Number(unsanitized))), 14, wrap: true),
                        PrimaryButtonText = T(UiKey.SanitizeExisting),
                        SecondaryButtonText = T(UiKey.SanitizeFutureOnly),
                        CloseButtonText = T(UiKey.Cancel),
                        DefaultButton = ContentDialogButton.Close,
                    };
                    var answer = await dialog.ShowAsync();
                    if (answer == ContentDialogResult.None)
                    {
                        return;
                    }

                    sanitizeExisting = answer == ContentDialogResult.Primary;
                }
            }

            if (sanitizeExisting)
            {
                historyCache = null;
                ShowToast(T(UiKey.SanitizeRunning), InfoBarSeverity.Informational, offerUndo: false);
            }

            var updated = settings;
            HistorySanitizeReport report;
            try
            {
                report = await Task.Run(() => store.ChangePrivacy(
                    () => updated = settingsStore.Update(current => current with { RemoveSensitiveUrlData = on }),
                    sanitizeExisting));
            }
            catch (Exception ex) when (IsHistoryFailure(ex))
            {
                ShowToast(T(UiKey.ToastHistoryFailed), InfoBarSeverity.Error, offerUndo: false);
                return;
            }

            settings = updated;
            historyCache = null;
            var feedback = UiStrings.SanitizeFeedback(on, sanitizeExisting, unsanitized, report);
            var severity = feedback switch
            {
                UiKey.ToastSanitizeScanIncomplete or UiKey.ToastSanitizePartial => InfoBarSeverity.Warning,
                UiKey.ToastSanitizeFuture => InfoBarSeverity.Informational,
                _ => InfoBarSeverity.Success,
            };
            ShowToast(T(feedback, ("processed", Number(report.FilesProcessed)), ("skipped", Number(report.FilesSkipped))), severity, offerUndo: false);
        }
        finally
        {
            privacyBusy = false;
            RenderPage();
        }
    }

    /// <summary>Number of saved links of a profile, 0 when the history cannot be read.</summary>
    private int HistoryCountFor(string profileId)
    {
        try
        {
            return History().Count(profileId);
        }
        catch (Exception ex) when (IsHistoryFailure(ex))
        {
            return 0;
        }
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Search covers the link and, for Safe Links, the readable wrapped address.</summary>
    private static string SearchText(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && SafeLinks.TryGetDestination(uri, out var destination)
            ? destination.OriginalString + " " + url
            : url;

    /// <summary>"ср, 25 листопада" becomes "Ср, 25 листопада": only the first letter, month names stay as they are.</summary>
    private static string CapitalizeFirst(string text, CultureInfo culture) =>
        text.Length == 0 ? text : char.ToUpper(text[0], culture) + text[1..];

    private static Button DangerButton(string text) => new()
    {
        Content = text,
        Foreground = Ui.Res("SystemFillColorCriticalBrush"),
        Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
        BorderThickness = new Thickness(0),
    };
}

using System.Globalization;
using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Windows.Localization;
using ChromeUrlRouter.Windows.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ChromeUrlRouter.Desktop;

/// <summary>
/// Windows integration section of a profile card (docs/configuration.md, Windows integration): a compact summary line that expands
/// into the six statuses and the actions. Statuses are computed off the UI thread and cached per profile; every
/// change happens only on a button press.
/// </summary>
internal sealed partial class SettingsWindow
{
    private readonly Dictionary<string, IntegrationStatus> integrationStatus = new(StringComparer.Ordinal);
    private readonly HashSet<string> integrationPending = new(StringComparer.Ordinal);
    private readonly HashSet<string> integrationExpanded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> integrationBusy = new(StringComparer.Ordinal);
    private WindowsIntegrationService? integrationService;

    private WindowsIntegrationService Integration => integrationService ??= WindowsIntegrationService.CreateDefault(paths.IconsDirectory, paths.ShortcutsWorkDirectory, paths.IntegrationPath);

    private UIElement IntegrationSection(RouterConfiguration config, BrowserProfile profile)
    {
        var section = new StackPanel { Spacing = 10, Padding = new Thickness(0, 12, 0, 0), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Ui.Res("CardStrokeColorDefaultBrush") };
        if (!WindowsIntegrationService.IsSupported(profile))
        {
            section.Children.Add(Ui.Text(T(UiKey.WinIntPersonal), 12, secondary: true, wrap: true));
            return section;
        }

        integrationStatus.TryGetValue(profile.Id, out var status);
        if (status is null)
        {
            RefreshIntegration(config, profile);
        }

        bool expanded = integrationExpanded.Contains(profile.Id);
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(Ui.Text(T(UiKey.WinIntTitle), 13, bold: true));
        var summary = Ui.Text(status is null ? T(UiKey.WinIntChecking) : T(UiKey.WinIntSummary, ("ready", Number(status.ReadyCount)), ("total", Number(IntegrationStatus.Total))), 12, secondary: true);
        summary.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(summary, 1);
        header.Children.Add(summary);
        var chevron = new FontIcon { Glyph = expanded ? "" : "", FontSize = 11, Foreground = Ui.Res("TextFillColorSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(chevron, 2);
        header.Children.Add(chevron);
        var toggle = new Button
        {
            Content = header,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0, 4, 0, 4),
        };
        AutomationProperties.SetName(toggle, T(UiKey.WinIntTitle));
        toggle.Click += (_, _) =>
        {
            if (!integrationExpanded.Remove(profile.Id))
            {
                integrationExpanded.Add(profile.Id);
            }

            RenderPage();
        };
        section.Children.Add(toggle);
        if (!expanded || status is null)
        {
            return section;
        }

        section.Children.Add(StatusRow(T(UiKey.StatusEnvironment), status.Environment switch
        {
            EnvironmentState.Ready => (Level.Ok, T(UiKey.ValReady)),
            EnvironmentState.NotSetUp => (Level.Info, T(UiKey.ValNotSetUp)),
            _ => (Level.Warning, T(UiKey.ValBlocked)),
        }));
        section.Children.Add(StatusRow(T(UiKey.StatusIcon), status.Icon switch
        {
            IconState.Managed => (Level.Ok, T(UiKey.ValReady)),
            IconState.External => (Level.Info, T(UiKey.ValExternal)),
            _ => (Level.Info, T(UiKey.ValNotCreated)),
        }));
        section.Children.Add(StatusRow("AppUserModelID", status.Identity switch
        {
            IdentityState.Verified => (Level.Ok, T(UiKey.ValVerified)),
            IdentityState.Conflict => (Level.Warning, T(UiKey.ValConflict)),
            _ => (Level.Info, T(UiKey.ValNotVerified)),
        }));
        section.Children.Add(StatusRow(T(UiKey.StatusDesktop), ShortcutValue(status.Desktop.Health)));
        section.Children.Add(StatusRow(T(UiKey.StatusStartMenu), ShortcutValue(status.StartMenu.Health)));
        section.Children.Add(StatusRow(T(UiKey.StatusPin), status.Pin switch
        {
            PinState.PinnedVerified => (Level.Ok, T(UiKey.ValPinVerified, ("date", status.PinVerifiedUtc?.ToLocalTime().ToString("d", CultureInfo.CurrentCulture) ?? string.Empty))),
            PinState.DetectedNotVerified => (Level.Pin, T(UiKey.ValPinNotVerified)),
            PinState.Drift => (Level.Info, T(UiKey.ValDrift)),
            PinState.CriticalDrift => (Level.Warning, T(UiKey.ValCritical)),
            _ => (Level.Pin, T(UiKey.ValPinConfirmation)),
        }));

        if (integrationBusy.TryGetValue(profile.Id, out string? busyText))
        {
            var busy = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            busy.Children.Add(new ProgressRing { IsActive = true, Width = 16, Height = 16 });
            busy.Children.Add(Ui.Text(busyText, 12, secondary: true, wrap: true));
            section.Children.Add(busy);
            return section;
        }

        if (profile.Archived)
        {
            section.Children.Add(Ui.Text(T(UiKey.WinIntArchived), 12, secondary: true, wrap: true));
        }

        bool canChange = !profile.Archived && status.Environment != EnvironmentState.Blocked;
        var primary = Ui.AccentButton(T(status.HasShortcuts ? UiKey.BtnPin : UiKey.BtnCreateShortcuts));
        primary.HorizontalAlignment = HorizontalAlignment.Stretch;
        primary.IsEnabled = canChange;
        primary.Click += async (_, _) =>
        {
            if (status.HasShortcuts)
            {
                await AssistPinAsync(config, profile);
            }
            else
            {
                await CreateShortcutsAsync(config, profile);
            }
        };

        // Already pinned and verified: nothing left to pin; Verify stays available below.
        if (status.Pin != PinState.PinnedVerified)
        {
            section.Children.Add(primary);
        }

        var secondary = new Grid { ColumnSpacing = 8 };
        secondary.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        secondary.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var repair = new Button { Content = T(UiKey.BtnRepair), HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = canChange && status.HasShortcuts };
        repair.Click += async (_, _) => await CreateShortcutsAsync(config, profile);
        secondary.Children.Add(repair);
        string? location = status.Desktop.Path ?? status.StartMenu.Path;
        var open = new Button { Content = T(UiKey.BtnOpenLocation), HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = location is not null };
        open.Click += (_, _) => OpenShortcutLocation(location!);
        Grid.SetColumn(open, 1);
        secondary.Children.Add(open);
        section.Children.Add(secondary);

        if (status.Pin is PinState.DetectedNotVerified or PinState.PinnedVerified or PinState.Drift)
        {
            var verify = new HyperlinkButton { Content = T(UiKey.BtnVerifyPin), Padding = new Thickness(0) };
            verify.Click += async (_, _) => await VerifyPinAsync(config, profile);
            section.Children.Add(verify);
        }

        return section;
    }

    private enum Level
    {
        Ok,
        Info,
        Warning,
        Pin,
    }

    private (Level, string) ShortcutValue(ShortcutHealth health) => health switch
    {
        ShortcutHealth.Healthy => (Level.Ok, T(UiKey.ValHealthy)),
        ShortcutHealth.Drift => (Level.Info, T(UiKey.ValDrift)),
        ShortcutHealth.CriticalDrift => (Level.Warning, T(UiKey.ValCritical)),
        _ => (Level.Info, T(UiKey.ValNotDetected)),
    };

    private static Grid StatusRow(string label, (Level Level, string Text) value)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new FontIcon
        {
            Glyph = value.Level switch { Level.Ok => "", Level.Warning => "", Level.Pin => "", _ => "" },
            FontSize = 13,
            Foreground = Ui.Res(value.Level switch { Level.Ok => "SystemFillColorSuccessBrush", Level.Warning => "SystemFillColorCautionBrush", _ => "TextFillColorSecondaryBrush" }),
            VerticalAlignment = VerticalAlignment.Center,
        });
        var name = Ui.Text(label, 12);
        name.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(name, 1);
        row.Children.Add(name);
        var text = Ui.Text(value.Text, 12, secondary: true);
        text.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(text, 2);
        row.Children.Add(text);
        return row;
    }

    /// <summary>Computes the status off the UI thread, then redraws the profiles page.</summary>
    private void RefreshIntegration(RouterConfiguration config, BrowserProfile profile)
    {
        if (!integrationPending.Add(profile.Id))
        {
            return;
        }

        var service = Integration;
        var profiles = config.Profiles.ToArray();
        _ = Task.Run(() =>
        {
            IntegrationStatus? result;
            try
            {
                result = service.GetStatus(profile, profiles);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                result = null;
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                integrationPending.Remove(profile.Id);
                if (result is not null)
                {
                    integrationStatus[profile.Id] = result;
                }

                if (page == PageProfiles)
                {
                    RenderPage();
                }
            });
        });
    }

    private void InvalidateIntegration(string profileId)
    {
        integrationStatus.Remove(profileId);
    }

    /// <summary>Create shortcuts and Repair: the same verified operation (idempotent).</summary>
    private async Task CreateShortcutsAsync(RouterConfiguration config, BrowserProfile profile)
    {
        integrationBusy[profile.Id] = T(UiKey.WinIntOpening, ("item", profile.Name));
        RenderPage();
        var service = Integration;
        var profiles = config.Profiles.ToArray();
        IntegrationResult result;
        try
        {
            result = await Task.Run(() => service.CreateOrRepairAsync(profile, profiles, CancellationToken.None));
            if (result.Failure == IntegrationFailure.IconMissing)
            {
                // No managed or earlier icon: generate one from the profile color and initials, then try again.
                var state = integration.Get(profile.Id);
                icons.SaveGenerated(profile.Id, await IconRenderer.RenderAsync(renderHost, profile.Color, state.Initials ?? ProfileInitials.Default(profile.Name)));
                result = await Task.Run(() => service.CreateOrRepairAsync(profile, profiles, CancellationToken.None));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            result = IntegrationResult.Fail(IntegrationFailure.ShortcutWriteFailed);
        }

        integrationBusy.Remove(profile.Id);
        InvalidateIntegration(profile.Id);
        ProfileIcons.Invalidate(profile.Id);
        integrationExpanded.Add(profile.Id);
        if (result.Failure == IntegrationFailure.None)
        {
            ShowToast(T(result.Changed ? UiKey.ToastShortcutsCreated : UiKey.ToastShortcutsUnchanged, ("item", profile.Name)), InfoBarSeverity.Success, offerUndo: false);
        }
        else
        {
            ShowToast(FailureText(result, profile), InfoBarSeverity.Error, offerUndo: false);
        }

        RenderPage();
    }

    private string FailureText(IntegrationResult result, BrowserProfile profile) => result.Failure switch
    {
        IntegrationFailure.ChromeUnavailable => T(UiKey.FailChromeNotTrusted),
        IntegrationFailure.ManagedPolicy => T(UiKey.FailManagedPolicy),
        IntegrationFailure.ProfileIsolation => T(UiKey.FailProfileIsolation),
        IntegrationFailure.WindowNotConfirmed => T(UiKey.FailWindowNotConfirmed, ("item", profile.Name)),
        IntegrationFailure.IdentityAmbiguous => T(UiKey.FailIdentityAmbiguous, ("item", profile.Name)),
        IntegrationFailure.IdentitySameAsPersonal => T(UiKey.FailIdentityPersonal, ("item", profile.Name)),
        IntegrationFailure.IdentityUsedByAnotherEnvironment => T(UiKey.FailIdentityUsed),
        IntegrationFailure.ShortcutConflict => T(UiKey.FailShortcutConflict, ("name", result.ConflictName ?? string.Empty)),
        _ => T(UiKey.FailShortcutWrite),
    };

    /// <summary>
    /// File Explorer with the shortcut selected: explorer.exe from the Windows folder with its documented
    /// <c>/select,"path"</c> argument. The path is an existing absolute file without quotes.
    /// </summary>
    private void OpenShortcutLocation(string path)
    {
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        if (!Path.IsPathFullyQualified(path) || path.Contains('"', StringComparison.Ordinal) || !File.Exists(path) || !File.Exists(explorer))
        {
            ShowToast(T(UiKey.ToastFolderMissing), InfoBarSeverity.Warning, offerUndo: false);
            return;
        }

        try
        {
            var start = new System.Diagnostics.ProcessStartInfo(explorer) { UseShellExecute = false, Arguments = "/select,\"" + path + "\"" };
            using (System.Diagnostics.Process.Start(start))
            {
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowToast(T(UiKey.ToastFolderMissing), InfoBarSeverity.Warning, offerUndo: false);
        }
    }
}

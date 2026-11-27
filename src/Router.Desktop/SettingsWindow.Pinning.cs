using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Windows.Localization;
using ChromeUrlRouter.Windows.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ChromeUrlRouter.Desktop;

/// <summary>
/// Phase E, assisted pinning (the supported path): the router prepares and verifies the shortcut, File Explorer opens
/// with it selected, and the user pins it with the standard Windows menu. No API call, no automation of the Windows
/// UI, no registry. The manual verification then proves the pinned icon really opens this environment.
/// </summary>
internal sealed partial class SettingsWindow
{
    private static readonly TimeSpan PinCloseTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PinStartTimeout = TimeSpan.FromMinutes(3);

    private async Task AssistPinAsync(RouterConfiguration config, BrowserProfile profile)
    {
        var service = Integration;
        var profiles = config.Profiles.ToArray();
        var status = await Task.Run(() => service.GetStatus(profile, profiles));
        if (!status.ShortcutsHealthy)
        {
            await CreateShortcutsAsync(config, profile);
            status = await Task.Run(() => service.GetStatus(profile, profiles));
            if (!status.ShortcutsHealthy)
            {
                return;
            }
        }

        string? shortcut = service.PinCandidate(status);
        if (shortcut is null)
        {
            return;
        }

        OpenShortcutLocation(shortcut);
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = T(UiKey.PinDialogTitle, ("item", profile.Name)),
            Content = Ui.Text(T(UiKey.PinDialogSteps, ("item", profile.Name), ("name", Path.GetFileNameWithoutExtension(shortcut))), 14, wrap: true),
            PrimaryButtonText = T(UiKey.BtnVerifyPin),
            CloseButtonText = T(UiKey.PinDialogLater),
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await VerifyPinAsync(config, profile);
        }
    }

    /// <summary>Waits for the environment to close, then for a fresh start from the taskbar; shows progress.</summary>
    private async Task VerifyPinAsync(RouterConfiguration config, BrowserProfile profile)
    {
        var text = Ui.Text(T(UiKey.VerifyClose, ("item", profile.Name)), 14, wrap: true);
        var bar = new ProgressBar { IsIndeterminate = true };
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(bar);
        content.Children.Add(text);
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = T(UiKey.VerifyTitle),
            Content = content,
            CloseButtonText = T(UiKey.Cancel),
        };

        using var cancellation = new CancellationTokenSource();
        var progress = new Progress<PinVerificationStep>(step =>
            text.Text = step == PinVerificationStep.WaitingForStart ? T(UiKey.VerifyStart, ("item", profile.Name)) : T(UiKey.VerifyClose, ("item", profile.Name)));
        var service = Integration;
        var verification = Task.Run(() => service.VerifyPinAsync(profile, progress, PinCloseTimeout, PinStartTimeout, cancellation.Token));

        // Wait on the UI thread for whichever comes first: the check finishing or the user closing the dialog. The
        // dialog is closed here, on its own thread (closing it from a background continuation left it open, found in
        // manual acceptance 25.11). If Hide ever has no effect, the dialog still shows the result and a Close button.
        var shown = dialog.ShowAsync().AsTask();
        if (await Task.WhenAny(shown, verification) == verification)
        {
            bar.Visibility = Visibility.Collapsed;
            text.Text = T(verification.Result == PinVerificationResult.Verified ? UiKey.ToastPinVerified : UiKey.VerifyFinished, ("item", profile.Name));
            dialog.CloseButtonText = T(UiKey.Close);
            dialog.Hide();
            await shown;
        }
        else
        {
            await cancellation.CancelAsync();
        }

        var result = await verification;
        InvalidateIntegration(profile.Id);
        integrationExpanded.Add(profile.Id);
        switch (result)
        {
            case PinVerificationResult.Verified:
                ShowToast(T(UiKey.ToastPinVerified, ("item", profile.Name)), InfoBarSeverity.Success, offerUndo: false);
                break;
            case PinVerificationResult.NoPinnedShortcut:
                ShowToast(T(UiKey.FailPinNotFound, ("item", profile.Name)), InfoBarSeverity.Warning, offerUndo: false);
                break;
            case PinVerificationResult.PinnedShortcutCritical:
                ShowToast(T(UiKey.FailPinCritical, ("item", profile.Name)), InfoBarSeverity.Error, offerUndo: false);
                break;
            case PinVerificationResult.IdentityMismatch:
                ShowToast(T(UiKey.FailVerifyIdentity), InfoBarSeverity.Error, offerUndo: false);
                break;
            case PinVerificationResult.TimedOut:
                ShowToast(T(UiKey.FailVerifyTimeout, ("item", profile.Name)), InfoBarSeverity.Warning, offerUndo: false);
                break;
        }

        if (page == PageProfiles)
        {
            RenderPage();
        }
    }
}

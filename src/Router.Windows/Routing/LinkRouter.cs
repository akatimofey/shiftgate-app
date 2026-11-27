using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;
using ChromeUrlRouter.Core.Routing;
using ChromeUrlRouter.Windows.Chrome;
using ChromeUrlRouter.Windows.Configuration;
using ChromeUrlRouter.Windows.History;

namespace ChromeUrlRouter.Windows.Routing;

/// <param name="ProfileId">The chosen profile.</param>
/// <param name="RememberHost">"Always open … in": add an Exact rule for the host (FR-18).</param>
public sealed record ChooserDecision(string ProfileId, bool RememberHost);

/// <summary>Asks the user which profile to use. Returns null when the user cancels.</summary>
public interface IProfileChooser
{
    ChooserDecision? Choose(RouterConfiguration configuration, Uri url);
}

/// <summary>Why a link was not opened. Safe to show: never contains the URL (docs/privacy.md).</summary>
public enum RoutingFailure
{
    None,
    InvalidArguments,
    UrlTooLong,
    InvalidConfiguration,
    ConfigurationUnreadable,
    InvalidChoice,
    ProfileNotInitialized,
    ProfileIsolation,
    ManagedPolicy,
    ChromeNotFound,
    ChromeNotTrusted,
    LaunchFailed,
}

/// <param name="ExitCode">Process exit code (<see cref="ExitCodes"/>).</param>
/// <param name="Failure">What to tell the user; <see cref="RoutingFailure.None"/> when the link opened or the user cancelled.</param>
/// <param name="RuleSaveFailed">The link opened, but the rule requested with "Always open … in" was not saved.</param>
public sealed record RoutingResult(int ExitCode, RoutingFailure Failure, bool RuleSaveFailed = false)
{
    public static RoutingResult Opened { get; } = new(ExitCodes.Success, RoutingFailure.None);

    public static RoutingResult Cancelled { get; } = new(ExitCodes.Success, RoutingFailure.None);

    public static RoutingResult Failed(RoutingFailure failure) => new(ExitCodes.RoutingFailed, failure);
}

/// <summary>
/// The routing flow of v0.3.1 Router.Main for one URL: validate, load config, resolve, ask when needed, refuse
/// uninitialized profiles, launch. Every failure is fail closed and reported as a <see cref="RoutingFailure"/>.
/// </summary>
public sealed class LinkRouter
{
    private readonly ConfigStore configStore;
    private readonly ChromeLauncher launcher;
    private readonly IProfileChooser chooser;
    private readonly ILinkHistory? history;

    /// <param name="history">Link History when the user turned it on; null otherwise (nothing is recorded).</param>
    public LinkRouter(ConfigStore configStore, ChromeLauncher launcher, IProfileChooser chooser, ILinkHistory? history = null)
    {
        this.history = history;
        this.configStore = configStore ?? throw new ArgumentNullException(nameof(configStore));
        this.launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        this.chooser = chooser ?? throw new ArgumentNullException(nameof(chooser));
    }

    public RoutingResult Route(string rawUrl)
    {
        if (UrlPolicy.IsTooLong(rawUrl))
        {
            return RoutingResult.Failed(RoutingFailure.UrlTooLong);
        }

        if (!UrlPolicy.TryParse(rawUrl, out var url))
        {
            return RoutingResult.Failed(RoutingFailure.InvalidArguments);
        }

        ConfigSnapshot snapshot;
        try
        {
            snapshot = configStore.Load();
        }
        catch (ConfigException)
        {
            return RoutingResult.Failed(RoutingFailure.InvalidConfiguration);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return RoutingResult.Failed(RoutingFailure.ConfigurationUnreadable);
        }

        var configuration = snapshot.Configuration;
        string target = RuleEngine.Resolve(configuration, url);
        string? rememberHost = null;
        if (target == ProfileIds.Ask)
        {
            var decision = chooser.Choose(configuration, url);
            if (decision is null)
            {
                return RoutingResult.Cancelled;
            }

            // Only an active profile of this configuration is acceptable; anything else fails closed.
            if (!RuleEngine.IsActiveProfile(configuration, decision.ProfileId))
            {
                return RoutingResult.Failed(RoutingFailure.InvalidChoice);
            }

            target = decision.ProfileId;
            rememberHost = decision.RememberHost ? ChooserModel.Create(configuration, url).RememberHost : null;
        }

        try
        {
            var profile = configuration.FindProfile(target) ?? throw new ArgumentException("Unknown profile.");
            if (!launcher.IsInitialized(profile))
            {
                return RoutingResult.Failed(RoutingFailure.ProfileNotInitialized);
            }

            launcher.Open(profile, rawUrl, initialize: false);
        }
        catch (ProfileNotInitializedException)
        {
            return RoutingResult.Failed(RoutingFailure.ProfileNotInitialized);
        }
        catch (ProfileIsolationException)
        {
            return RoutingResult.Failed(RoutingFailure.ProfileIsolation);
        }
        catch (ChromePolicyException)
        {
            return RoutingResult.Failed(RoutingFailure.ManagedPolicy);
        }
        catch (ChromeNotTrustedException)
        {
            return RoutingResult.Failed(RoutingFailure.ChromeNotTrusted);
        }
        catch (ChromeNotFoundException)
        {
            return RoutingResult.Failed(RoutingFailure.ChromeNotFound);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return RoutingResult.Failed(RoutingFailure.LaunchFailed);
        }

        // The link is already open; history and the rule are saved afterwards and never block or cancel it.
        TryRecordHistory(target, rawUrl);
        return rememberHost is not null && !TrySaveExactRule(snapshot, rememberHost, target)
            ? RoutingResult.Opened with { RuleSaveFailed = true }
            : RoutingResult.Opened;
    }

    /// <summary>History is best effort: a failure is silent and never reported with the URL.</summary>
    private void TryRecordHistory(string profileId, string rawUrl)
    {
        if (history is null)
        {
            return;
        }

        try
        {
            history.Record(profileId, rawUrl);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or CryptographicDataException or System.Text.Json.JsonException or InvalidDataException or WaitHandleCannotBeOpenedException)
        {
            // Not recorded. The link is open; nothing else to do.
        }
    }

    private bool TrySaveExactRule(ConfigSnapshot snapshot, string host, string profileId)
    {
        try
        {
            var updated = RuleEditing.SetExactRule(snapshot.Configuration, host, profileId);
            if (updated is null)
            {
                return false;
            }

            configStore.Save(updated, snapshot.OriginalText);
            return true;
        }
        catch (Exception ex) when (ex is ConfigException or ConfigConflictException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

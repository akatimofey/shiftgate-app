using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;
using ChromeUrlRouter.Windows.Chrome;

namespace ChromeUrlRouter.Windows.Shell;

public enum EnvironmentState
{
    Ready,
    NotSetUp,

    /// <summary>Chrome missing or untrusted, managed UserDataDir policy or a junction in the profile path.</summary>
    Blocked,
}

public enum IconState
{
    /// <summary>The router's own icon in the icons folder.</summary>
    Managed,

    /// <summary>A shortcut uses an icon file elsewhere (for example from the earlier setup scripts).</summary>
    External,

    Missing,
}

public enum IdentityState
{
    Verified,
    NotVerified,

    /// <summary>The stored identity is also used by another environment or equals personal Chrome.</summary>
    Conflict,
}

public enum PinState
{
    NotDetected,
    DetectedNotVerified,
    PinnedVerified,
    Drift,
    CriticalDrift,
}

/// <param name="Path">The shortcut file, when one belongs to the environment.</param>
public sealed record ShortcutState(string? Path, ShortcutHealth Health, IReadOnlyList<ShortcutFinding> Findings)
{
    public static ShortcutState None { get; } = new(null, ShortcutHealth.NotDetected, []);
}

/// <summary>The six statuses of the Windows integration card.</summary>
public sealed record IntegrationStatus(
    bool IsPersonal,
    EnvironmentState Environment,
    IconState Icon,
    IdentityState Identity,
    string? AppUserModelId,
    ShortcutState Desktop,
    ShortcutState StartMenu,
    PinState Pin,
    string? PinnedPath,
    DateTimeOffset? PinVerifiedUtc)
{
    public int ReadyCount =>
        (Environment == EnvironmentState.Ready ? 1 : 0)
        + (Icon == IconState.Managed ? 1 : 0)
        + (Identity == IdentityState.Verified ? 1 : 0)
        + (Desktop.Health == ShortcutHealth.Healthy ? 1 : 0)
        + (StartMenu.Health == ShortcutHealth.Healthy ? 1 : 0)
        + (Pin == PinState.PinnedVerified ? 1 : 0);

    public const int Total = 6;

    public bool HasShortcuts => Desktop.Health != ShortcutHealth.NotDetected || StartMenu.Health != ShortcutHealth.NotDetected;

    public bool ShortcutsHealthy => Desktop.Health == ShortcutHealth.Healthy && StartMenu.Health == ShortcutHealth.Healthy;
}

/// <summary>Why creating or repairing shortcuts stopped. Nothing was changed in each case.</summary>
public enum IntegrationFailure
{
    None,
    NotSupportedForProfile,
    ChromeUnavailable,
    ManagedPolicy,
    ProfileIsolation,
    IconMissing,
    WindowNotConfirmed,
    IdentityAmbiguous,
    IdentitySameAsPersonal,
    IdentityUsedByAnotherEnvironment,
    ShortcutConflict,
    ShortcutWriteFailed,
}

public sealed record IntegrationResult(IntegrationFailure Failure, bool Changed, string? ConflictName = null)
{
    public static IntegrationResult Fail(IntegrationFailure failure, string? conflictName = null) => new(failure, false, conflictName);
}

public enum PinVerificationStep
{
    WaitingForClose,
    WaitingForStart,
}

public enum PinVerificationResult
{
    Verified,
    NoPinnedShortcut,
    PinnedShortcutCritical,
    TimedOut,
    IdentityMismatch,
    Cancelled,
}

/// <summary>Folders the integration works with; injected so tests never touch the real desktop or Start menu.</summary>
/// <param name="TaskbarPins">The per-user pinned taskbar folder; only ever read (diagnostics, not an API).</param>
public sealed record ShellFolders(string Desktop, string StartMenuPrograms, string TaskbarPins, IReadOnlyList<string> ChromeShortcutFolders)
{
    public static ShellFolders CreateDefault()
    {
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        string commonPrograms = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
        string pins = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");
        return new ShellFolders(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), programs, pins, [programs, commonPrograms, pins]);
    }
}

/// <summary>
/// Shortcut Manager for Chrome environments (docs/configuration.md, Windows integration). Fully supported operations only: statuses,
/// creating and repairing desktop and Start menu shortcuts with the identity read from the environment's real window,
/// retiring shortcuts, and the manual verification of a pinned shortcut. Personal (standard Chrome) is never changed.
/// Pinned copies in the taskbar folder are read for diagnostics only.
/// </summary>
public sealed class WindowsIntegrationService
{
    private static readonly TimeSpan WindowTimeout = TimeSpan.FromSeconds(90);

    private readonly ShellFolders folders;
    private readonly IShortcutService shortcuts;
    private readonly IIconService icons;
    private readonly WindowsIntegrationStore store;
    private readonly IChromeWindowLocator locator;
    private readonly IProcessCommandLineReader reader;
    private readonly IChromeLocator chromeLocator;
    private readonly DataDirectoryResolver dataDirectories;
    private readonly IChromePolicyGuard policy;
    private readonly ProfileIsolationGuard isolation;
    private readonly IProcessStarter starter;
    private readonly TimeProvider time;
    private readonly IShellIconNotifier notifier;

    public WindowsIntegrationService(
        ShellFolders folders,
        IShortcutService shortcuts,
        IIconService icons,
        WindowsIntegrationStore store,
        IChromeWindowLocator locator,
        IProcessCommandLineReader reader,
        IChromeLocator chromeLocator,
        DataDirectoryResolver dataDirectories,
        IChromePolicyGuard policy,
        ProfileIsolationGuard isolation,
        IProcessStarter starter,
        TimeProvider time,
        IShellIconNotifier? notifier = null)
    {
        this.folders = folders ?? throw new ArgumentNullException(nameof(folders));
        this.shortcuts = shortcuts ?? throw new ArgumentNullException(nameof(shortcuts));
        this.icons = icons ?? throw new ArgumentNullException(nameof(icons));
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.locator = locator ?? throw new ArgumentNullException(nameof(locator));
        this.reader = reader ?? throw new ArgumentNullException(nameof(reader));
        this.chromeLocator = chromeLocator ?? throw new ArgumentNullException(nameof(chromeLocator));
        this.dataDirectories = dataDirectories ?? throw new ArgumentNullException(nameof(dataDirectories));
        this.policy = policy ?? throw new ArgumentNullException(nameof(policy));
        this.isolation = isolation ?? throw new ArgumentNullException(nameof(isolation));
        this.starter = starter ?? throw new ArgumentNullException(nameof(starter));
        this.time = time ?? throw new ArgumentNullException(nameof(time));
        this.notifier = notifier ?? new ShellIconNotifier();
    }

    public static WindowsIntegrationService CreateDefault(string iconsFolder, string shortcutsWorkFolder, string integrationPath)
    {
        var reader = new NtProcessCommandLineReader();
        return new WindowsIntegrationService(
            ShellFolders.CreateDefault(),
            new ShortcutService(new ShellLinkFile(), shortcutsWorkFolder, TimeProvider.System),
            new IconService(iconsFolder, TimeProvider.System),
            new WindowsIntegrationStore(integrationPath),
            new ChromeWindowLocator(reader),
            reader,
            ChromeLocator.CreateDefault(),
            DataDirectoryResolver.CreateDefault(),
            ChromePolicyGuard.CreateDefault(),
            ProfileIsolationGuard.CreateDefault(),
            new ProcessStarter(),
            TimeProvider.System);
    }

    public static bool IsSupported(BrowserProfile profile) => profile.Id != ProfileIds.Personal;

    /// <summary>
    /// After the managed icon of a profile was rewritten in place (new imported icon, Use generated icon): tells the
    /// shell that the icon file and this profile's own shortcuts changed (desktop, Start menu and the pinned copy in
    /// the taskbar folder), so Windows does not keep showing the cached previous image. The icon path and every
    /// shortcut stay as they are; shortcuts are only read. Returns the shortcuts reported.
    /// </summary>
    public IReadOnlyList<string> NotifyIconChanged(BrowserProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!IsSupported(profile) || !icons.Exists(profile.Id))
        {
            return [];
        }

        var owned = new List<string>();
        if (TryFindChrome() is { } chrome)
        {
            string dataDirectory = dataDirectories.Resolve(profile);
            foreach (string folder in new[] { folders.Desktop, folders.StartMenuPrograms, folders.TaskbarPins })
            {
                owned.AddRange(OwnedIn(folder, chrome, dataDirectory).Select(o => o.Path));
            }
        }

        notifier.IconChanged(icons.PathFor(profile.Id), owned);
        return owned;
    }

    public IntegrationStatus GetStatus(BrowserProfile profile, IReadOnlyList<BrowserProfile> all)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(all);
        if (!IsSupported(profile))
        {
            return new IntegrationStatus(true, EnvironmentState.Ready, IconState.Managed, IdentityState.Verified, null, ShortcutState.None, ShortcutState.None, PinState.NotDetected, null, null);
        }

        string dataDirectory = dataDirectories.Resolve(profile);
        string? chrome = TryFindChrome();
        var integration = store.Load();
        var state = integration.GetValueOrDefault(profile.Id, EnvironmentIntegration.Empty);
        var environment = EnvironmentFor(chrome, dataDirectory);

        string? managedIcon = icons.Exists(profile.Id) ? icons.PathFor(profile.Id) : null;
        var desktop = Evaluate(chrome, folders.Desktop, profile, dataDirectory, state.AppUserModelId, managedIcon);
        var start = Evaluate(chrome, folders.StartMenuPrograms, profile, dataDirectory, state.AppUserModelId, managedIcon);

        IconState icon = managedIcon is not null ? IconState.Managed
            : new[] { desktop.Info, start.Info }.Any(i => i is not null && File.Exists(i.IconPath)) ? IconState.External
            : IconState.Missing;

        var others = integration.Where(p => p.Key != profile.Id && all.Any(a => a.Id == p.Key)).Select(p => p.Value.AppUserModelId).OfType<string>();
        IdentityState identity = state.AppUserModelId is null ? IdentityState.NotVerified
            : AppUserModelIdValidator.Check(state.AppUserModelId, [], others) == IdentityCheck.Accepted ? IdentityState.Verified
            : IdentityState.Conflict;

        var pinned = chrome is null ? null : FindOwned(folders.TaskbarPins, chrome, dataDirectory, preferredName: null);
        PinState pin = PinState.NotDetected;
        if (pinned is not null)
        {
            var evaluation = ShortcutEvaluator.Evaluate(pinned.Value.Info, new ExpectedShortcut(chrome!, dataDirectory, state.AppUserModelId, managedIcon));
            pin = evaluation.Health switch
            {
                ShortcutHealth.CriticalDrift => PinState.CriticalDrift,
                ShortcutHealth.Drift => PinState.Drift,
                _ => state.PinVerifiedUtc is not null && state.PinFingerprint == Fingerprint(pinned.Value.Info) ? PinState.PinnedVerified : PinState.DetectedNotVerified,
            };
        }

        return new IntegrationStatus(
            false,
            environment,
            icon,
            identity,
            state.AppUserModelId,
            desktop.State,
            start.State,
            pin,
            pinned?.Path,
            pin == PinState.PinnedVerified ? state.PinVerifiedUtc : null);
    }

    /// <summary>
    /// Creates or repairs both shortcuts: checks Chrome, policy and isolation, takes over an existing external icon
    /// when there is no managed one, reads the identity from the environment's real window (opening the environment
    /// when it is not running), validates it, then writes both shortcuts with stage, verify, backup and rollback.
    /// The managed icon must exist (the UI generates it first).
    /// </summary>
    public async Task<IntegrationResult> CreateOrRepairAsync(BrowserProfile profile, IReadOnlyList<BrowserProfile> all, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(all);
        if (!IsSupported(profile) || profile.Archived)
        {
            return IntegrationResult.Fail(IntegrationFailure.NotSupportedForProfile);
        }

        string dataDirectory = dataDirectories.Resolve(profile);
        string chrome;
        try
        {
            isolation.EnsureNoLinks(dataDirectories.Root, dataDirectory);
            policy.EnsureUserDataDirNotManaged();
            chrome = chromeLocator.Find();
        }
        catch (ProfileIsolationException)
        {
            return IntegrationResult.Fail(IntegrationFailure.ProfileIsolation);
        }
        catch (ChromePolicyException)
        {
            return IntegrationResult.Fail(IntegrationFailure.ManagedPolicy);
        }
        catch (Exception ex) when (ex is ChromeNotFoundException or ChromeNotTrustedException)
        {
            return IntegrationResult.Fail(IntegrationFailure.ChromeUnavailable);
        }

        AdoptExternalIcon(profile, chrome, dataDirectory);
        if (!icons.Exists(profile.Id))
        {
            return IntegrationResult.Fail(IntegrationFailure.IconMissing);
        }

        var window = locator.Find(chrome, dataDirectory);
        if (window.Status != WindowSearchStatus.Found)
        {
            Launch(chrome, dataDirectory);
            window = await locator.WaitAsync(chrome, dataDirectory, WindowTimeout, cancellation).ConfigureAwait(false);
        }

        if (window.Status == WindowSearchStatus.AmbiguousIdentity)
        {
            return IntegrationResult.Fail(IntegrationFailure.IdentityAmbiguous);
        }

        if (window.Status != WindowSearchStatus.Found || window.AppUserModelId is null)
        {
            return IntegrationResult.Fail(IntegrationFailure.WindowNotConfirmed);
        }

        var others = store.Load().Where(p => p.Key != profile.Id && all.Any(a => a.Id == p.Key)).Select(p => p.Value.AppUserModelId).OfType<string>();
        switch (AppUserModelIdValidator.Check(window.AppUserModelId, PersonalIds(chrome), others))
        {
            case IdentityCheck.SameAsPersonal:
                return IntegrationResult.Fail(IntegrationFailure.IdentitySameAsPersonal);
            case IdentityCheck.UsedByAnotherEnvironment:
                return IntegrationResult.Fail(IntegrationFailure.IdentityUsedByAnotherEnvironment);
            case IdentityCheck.Missing:
                return IntegrationResult.Fail(IntegrationFailure.WindowNotConfirmed);
        }

        var spec = new ShortcutSpec(
            chrome,
            EnvironmentShortcut.Arguments(dataDirectory),
            Path.GetDirectoryName(chrome)!,
            icons.PathFor(profile.Id),
            "Chrome " + profile.Name,
            window.AppUserModelId);

        bool changed = false;
        foreach (string folder in new[] { folders.Desktop, folders.StartMenuPrograms })
        {
            string target = Path.Combine(folder, EnvironmentShortcut.FileName(profile.Name));
            try
            {
                var result = shortcuts.Write(target, spec, info => ShortcutEvaluator.BelongsTo(info, chrome, dataDirectory));
                changed |= result.Change != ShortcutChange.Unchanged;

                // A renamed profile: the shortcut with the old name moves to the backup folder.
                foreach (var old in OwnedIn(folder, chrome, dataDirectory).Where(o => !string.Equals(o.Path, target, StringComparison.OrdinalIgnoreCase)))
                {
                    shortcuts.Retire(old.Path, info => ShortcutEvaluator.BelongsTo(info, chrome, dataDirectory));
                    changed = true;
                }
            }
            catch (ShortcutConflictException)
            {
                return IntegrationResult.Fail(IntegrationFailure.ShortcutConflict, Path.GetFileNameWithoutExtension(target));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                return IntegrationResult.Fail(IntegrationFailure.ShortcutWriteFailed);
            }
        }

        store.Update(profile.Id, e => e with { AppUserModelId = window.AppUserModelId, AppUserModelIdVerifiedUtc = time.GetUtcNow() });
        return new IntegrationResult(IntegrationFailure.None, changed);
    }

    /// <summary>Moves the environment's desktop and Start menu shortcuts to the backup folder (pins are never touched).</summary>
    public int RetireShortcuts(BrowserProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!IsSupported(profile) || TryFindChrome() is not { } chrome)
        {
            return 0;
        }

        string dataDirectory = dataDirectories.Resolve(profile);
        int count = 0;
        foreach (string folder in new[] { folders.Desktop, folders.StartMenuPrograms })
        {
            foreach (var owned in OwnedIn(folder, chrome, dataDirectory))
            {
                shortcuts.Retire(owned.Path, info => ShortcutEvaluator.BelongsTo(info, chrome, dataDirectory));
                count++;
            }
        }

        return count;
    }

    /// <summary>Number of desktop and Start menu shortcuts of the environment.</summary>
    public int CountShortcuts(BrowserProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!IsSupported(profile) || TryFindChrome() is not { } chrome)
        {
            return 0;
        }

        string dataDirectory = dataDirectories.Resolve(profile);
        return OwnedIn(folders.Desktop, chrome, dataDirectory).Count() + OwnedIn(folders.StartMenuPrograms, chrome, dataDirectory).Count();
    }

    /// <summary>
    /// Manual pin verification: the environment must first be closed completely, then started again during the wait
    /// (by the user, from the taskbar icon). A window that was already open never counts. Success needs a new browser
    /// process of exactly this environment whose window identity equals the stored identity and the pinned shortcut's.
    /// </summary>
    public async Task<PinVerificationResult> VerifyPinAsync(BrowserProfile profile, IProgress<PinVerificationStep>? progress, TimeSpan closeTimeout, TimeSpan startTimeout, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(profile);
        string dataDirectory = dataDirectories.Resolve(profile);
        if (!IsSupported(profile) || TryFindChrome() is not { } chrome)
        {
            return PinVerificationResult.NoPinnedShortcut;
        }

        var state = store.Get(profile.Id);
        var pinned = FindOwned(folders.TaskbarPins, chrome, dataDirectory, preferredName: null);
        if (pinned is null)
        {
            return PinVerificationResult.NoPinnedShortcut;
        }

        var evaluation = ShortcutEvaluator.Evaluate(pinned.Value.Info, new ExpectedShortcut(chrome, dataDirectory, state.AppUserModelId, null));
        if (evaluation.Health == ShortcutHealth.CriticalDrift || state.AppUserModelId is null)
        {
            return PinVerificationResult.PinnedShortcutCritical;
        }

        try
        {
            progress?.Report(PinVerificationStep.WaitingForClose);
            var closeDeadline = DateTime.UtcNow + closeTimeout;
            while (locator.Find(chrome, dataDirectory).Status != WindowSearchStatus.NotRunning)
            {
                if (DateTime.UtcNow >= closeDeadline)
                {
                    return PinVerificationResult.TimedOut;
                }

                await Task.Delay(500, cancellation).ConfigureAwait(false);
            }

            DateTime closedAt = DateTime.UtcNow;
            progress?.Report(PinVerificationStep.WaitingForStart);
            var startDeadline = DateTime.UtcNow + startTimeout;
            while (true)
            {
                var found = locator.Find(chrome, dataDirectory);
                if (found.Status == WindowSearchStatus.Found && found.StartTimeUtc >= closedAt.AddSeconds(-1))
                {
                    if (found.AppUserModelId != state.AppUserModelId || pinned.Value.Info.AppUserModelId != state.AppUserModelId)
                    {
                        return PinVerificationResult.IdentityMismatch;
                    }

                    store.Update(profile.Id, e => e with { PinVerifiedUtc = time.GetUtcNow(), PinFingerprint = Fingerprint(pinned.Value.Info) });
                    return PinVerificationResult.Verified;
                }

                if (found.Status == WindowSearchStatus.AmbiguousIdentity)
                {
                    return PinVerificationResult.IdentityMismatch;
                }

                if (DateTime.UtcNow >= startDeadline)
                {
                    return PinVerificationResult.TimedOut;
                }

                await Task.Delay(500, cancellation).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            return PinVerificationResult.Cancelled;
        }
    }

    /// <summary>The shortcut to show in Explorer for pinning: desktop first, then Start menu.</summary>
    public string? PinCandidate(IntegrationStatus status) => status.Desktop.Path ?? status.StartMenu.Path;

    /// <summary>Critical properties of a shortcut; any change resets the pin verification.</summary>
    internal static string Fingerprint(ShortcutInfo info)
    {
        var arguments = ChromeCommandLine.Parse(CommandLineArguments.Split(info.Arguments));
        string text = string.Join(
            "\n",
            ChromeCommandLine.NormalizeDirectory(Path.GetDirectoryName(info.TargetPath)) + "\\" + Path.GetFileName(info.TargetPath).ToUpperInvariant(),
            ChromeCommandLine.NormalizeDirectory(arguments.FirstOrDefault(a => a.SwitchName == "user-data-dir")?.Value)?.ToUpperInvariant(),
            arguments.FirstOrDefault(a => a.SwitchName == "profile-directory")?.Value?.ToUpperInvariant(),
            info.AppUserModelId);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 16);
    }

    private string? TryFindChrome()
    {
        try
        {
            return chromeLocator.Find();
        }
        catch (Exception ex) when (ex is ChromeNotFoundException or ChromeNotTrustedException)
        {
            return null;
        }
    }

    private EnvironmentState EnvironmentFor(string? chrome, string dataDirectory)
    {
        if (chrome is null)
        {
            return EnvironmentState.Blocked;
        }

        try
        {
            isolation.EnsureNoLinks(dataDirectories.Root, dataDirectory);
            policy.EnsureUserDataDirNotManaged();
        }
        catch (Exception ex) when (ex is ProfileIsolationException or ChromePolicyException)
        {
            return EnvironmentState.Blocked;
        }

        return Directory.Exists(dataDirectory) ? EnvironmentState.Ready : EnvironmentState.NotSetUp;
    }

    private (ShortcutState State, ShortcutInfo? Info) Evaluate(string? chrome, string folder, BrowserProfile profile, string dataDirectory, string? identity, string? managedIcon)
    {
        if (chrome is null || FindOwned(folder, chrome, dataDirectory, EnvironmentShortcut.FileName(profile.Name)) is not { } owned)
        {
            return (ShortcutState.None, null);
        }

        var evaluation = ShortcutEvaluator.Evaluate(owned.Info, new ExpectedShortcut(chrome, dataDirectory, identity, managedIcon));
        return (new ShortcutState(owned.Path, evaluation.Health, evaluation.Findings), owned.Info);
    }

    private (string Path, ShortcutInfo Info)? FindOwned(string folder, string chrome, string dataDirectory, string? preferredName)
    {
        var owned = OwnedIn(folder, chrome, dataDirectory).ToArray();
        if (owned.Length == 0)
        {
            return null;
        }

        return owned.FirstOrDefault(o => preferredName is not null && string.Equals(Path.GetFileName(o.Path), preferredName, StringComparison.OrdinalIgnoreCase)) is { Path: not null } preferred
            ? preferred
            : owned[0];
    }

    /// <summary>Top-level .lnk files of a folder that open chrome.exe with this environment's user-data-dir.</summary>
    private IEnumerable<(string Path, ShortcutInfo Info)> OwnedIn(string folder, string chrome, string dataDirectory)
    {
        if (!Directory.Exists(folder))
        {
            yield break;
        }

        foreach (string path in Directory.EnumerateFiles(folder, "*.lnk", SearchOption.TopDirectoryOnly))
        {
            if (shortcuts.Read(path) is { } info && ShortcutEvaluator.BelongsTo(info, chrome, dataDirectory))
            {
                yield return (path, info);
            }
        }
    }

    /// <summary>Earlier setup scripts kept their own .ico; take it over (validated) instead of generating a new one.</summary>
    private void AdoptExternalIcon(BrowserProfile profile, string chrome, string dataDirectory)
    {
        if (icons.Exists(profile.Id))
        {
            return;
        }

        foreach (string folder in new[] { folders.Desktop, folders.StartMenuPrograms, folders.TaskbarPins })
        {
            foreach (var owned in OwnedIn(folder, chrome, dataDirectory))
            {
                if (owned.Info.IconPath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) && File.Exists(owned.Info.IconPath))
                {
                    try
                    {
                        icons.Import(profile.Id, owned.Info.IconPath);
                        store.Update(profile.Id, e => e with { Icon = IconOrigin.Imported });
                        return;
                    }
                    catch (InvalidIconException)
                    {
                        // Not usable; the next candidate or the generated icon is used.
                    }
                }
            }
        }
    }

    /// <summary>Identities of personal Chrome: "Chrome", open personal windows and Chrome's own shortcuts.</summary>
    private HashSet<string> PersonalIds(string chrome)
    {
        var ids = new HashSet<string>(locator.PersonalWindowIds(chrome), StringComparer.OrdinalIgnoreCase) { AppUserModelIdValidator.ChromeDefault };
        foreach (string folder in folders.ChromeShortcutFolders.Where(Directory.Exists))
        {
            foreach (string path in Directory.EnumerateFiles(folder, "*.lnk", SearchOption.TopDirectoryOnly))
            {
                if (shortcuts.Read(path) is { } info && ShortcutSpec.SamePath(info.TargetPath, chrome)
                    && !ChromeCommandLine.Parse(CommandLineArguments.Split(info.Arguments)).Any(a => a.SwitchName == "user-data-dir")
                    && !string.IsNullOrEmpty(info.AppUserModelId))
                {
                    ids.Add(info.AppUserModelId);
                }
            }
        }

        return ids;
    }

    /// <summary>Opens the environment with exactly the shortcut's switches (no URL) to read its window identity.</summary>
    private void Launch(string chrome, string dataDirectory)
    {
        var start = new ProcessStartInfo(chrome) { UseShellExecute = false };
        foreach (string argument in CommandLineArguments.Split(EnvironmentShortcut.Arguments(dataDirectory)))
        {
            start.ArgumentList.Add(argument);
        }

        starter.Start(start);
    }
}

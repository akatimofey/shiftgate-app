using System.Diagnostics;
using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Windows.Chrome;
using ChromeUrlRouter.Windows.Shell;

namespace ChromeUrlRouter.Windows.Tests;

/// <summary>Windows integration orchestration with real .lnk files in temp folders and a scripted window locator.</summary>
public sealed class WindowsIntegrationServiceTests : IDisposable
{
    private const string ClientId = "client-0123456789abcdef0123456789abcdef";
    private const string OtherId = "client-fedcba9876543210fedcba9876543210";
    private const string Identity = "Chrome.client0123456789abcdef0123456789abcdef.Default";

    private static readonly byte[] PngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly TempFolder folder = new();
    private readonly ScriptedLocator windows = new();
    private readonly CapturingStarter starter = new();
    private readonly CapturingNotifier notifier = new();
    private readonly ManualTime time = new(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));

    public WindowsIntegrationServiceTests()
    {
        foreach (string sub in new[] { "Desktop", "Programs", "Pins", "Local" })
        {
            Directory.CreateDirectory(Path.Combine(folder.Path, sub));
        }
    }

    public void Dispose() => folder.Dispose();

    private string Chrome => Path.Combine(Environment.SystemDirectory, "notepad.exe");

    private string Desktop => Path.Combine(folder.Path, "Desktop");

    private string Programs => Path.Combine(folder.Path, "Programs");

    private string Pins => Path.Combine(folder.Path, "Pins");

    private DataDirectoryResolver Resolver => new(Path.Combine(folder.Path, "Local"));

    private string DataDir => Resolver.Resolve(ClientId);

    private static BrowserProfile Client(string name = "Client Alpha", bool archived = false) => new(ClientId, name, "#A6192D", archived);

    private static IReadOnlyList<BrowserProfile> All(BrowserProfile client) =>
        [new("Personal", "Personal", "#375C41", false), new("Work", "Work", "#005C96", false), client, new(OtherId, "Other", "#123456", false)];

    private IconService Icons => new(Path.Combine(folder.Path, "router", "icons"), time);

    private WindowsIntegrationStore Store => new(Path.Combine(folder.Path, "router", WindowsIntegrationStore.FileName));

    private WindowsIntegrationService Service(IChromePolicyGuard? policy = null) => new(
        new ShellFolders(Desktop, Programs, Pins, [Programs]),
        new ShortcutService(new ShellLinkFile(), Path.Combine(folder.Path, "router", "shortcuts"), time),
        Icons,
        Store,
        windows,
        new NtProcessCommandLineReader(),
        new StubLocator(Chrome),
        Resolver,
        policy ?? new AllowPolicy(),
        new ProfileIsolationGuard(_ => null),
        starter,
        time,
        notifier);

    private void GiveIcon() => Icons.SaveGenerated(ClientId, [(16, [.. PngHeader, .. new byte[40]]), (256, [.. PngHeader, .. new byte[40]])]);

    [Fact]
    public void PersonalIsStandardChromeAndNeverManaged()
    {
        var status = Service().GetStatus(new BrowserProfile("Personal", "Personal", "#375C41", false), []);
        Assert.True(status.IsPersonal);
    }

    [Fact]
    public void NewEnvironmentStartsWithNothingDetected()
    {
        var status = Service().GetStatus(Client(), All(Client()));
        Assert.Equal((EnvironmentState.NotSetUp, IconState.Missing, IdentityState.NotVerified, ShortcutHealth.NotDetected, ShortcutHealth.NotDetected, PinState.NotDetected),
            (status.Environment, status.Icon, status.Identity, status.Desktop.Health, status.StartMenu.Health, status.Pin));
        Assert.Equal(0, status.ReadyCount);
    }

    [Fact]
    public async Task CreatesVerifiedShortcutsWithTheRealWindowIdentity()
    {
        GiveIcon();
        Directory.CreateDirectory(DataDir);
        windows.Next(Found(Identity));

        var result = await Service().CreateOrRepairAsync(Client(), All(Client()), TestContext.Current.CancellationToken);
        Assert.Equal(new IntegrationResult(IntegrationFailure.None, true), result);
        Assert.Empty(starter.Started);

        var status = Service().GetStatus(Client(), All(Client()));
        Assert.Equal((EnvironmentState.Ready, IconState.Managed, IdentityState.Verified, ShortcutHealth.Healthy, ShortcutHealth.Healthy), (status.Environment, status.Icon, status.Identity, status.Desktop.Health, status.StartMenu.Health));
        Assert.Equal(5, status.ReadyCount);
        Assert.Equal(Path.Combine(Desktop, "Chrome Client Alpha.lnk"), status.Desktop.Path);
        Assert.Equal(Identity, new ShellLinkFile().Read(status.StartMenu.Path!)!.AppUserModelId);

        windows.Next(Found(Identity));
        Assert.False((await Service().CreateOrRepairAsync(Client(), All(Client()), TestContext.Current.CancellationToken)).Changed);
    }

    [Fact]
    public async Task OpensTheEnvironmentWhenItIsNotRunning()
    {
        GiveIcon();
        windows.Next(NotRunning());
        windows.NextWait(Found(Identity));
        await Service().CreateOrRepairAsync(Client(), All(Client()), TestContext.Current.CancellationToken);

        var start = Assert.Single(starter.Started);
        Assert.Equal(Chrome, start.FileName);
        Assert.Equal(["--user-data-dir=" + DataDir, "--profile-directory=Default"], start.ArgumentList);
    }

    [Theory]
    [InlineData("Chrome", IntegrationFailure.IdentitySameAsPersonal)]
    [InlineData("Chrome.Other.Default", IntegrationFailure.IdentityUsedByAnotherEnvironment)]
    public async Task UnsafeIdentitiesStopBeforeAnyShortcutIsWritten(string identity, IntegrationFailure expected)
    {
        GiveIcon();
        Store.Update(OtherId, e => e with { AppUserModelId = "Chrome.Other.Default" });
        windows.Next(Found(identity));
        Assert.Equal(expected, (await Service().CreateOrRepairAsync(Client(), All(Client()), TestContext.Current.CancellationToken)).Failure);
        Assert.Empty(Directory.GetFiles(Desktop));
        Assert.Empty(Directory.GetFiles(Programs));
    }

    [Fact]
    public async Task WindowThatCannotBeConfirmedStops()
    {
        GiveIcon();
        windows.Next(NotRunning());
        windows.NextWait(new ChromeWindowResult(WindowSearchStatus.NoWindow, 10, DateTime.UtcNow, null));
        Assert.Equal(IntegrationFailure.WindowNotConfirmed, (await Service().CreateOrRepairAsync(Client(), All(Client()), TestContext.Current.CancellationToken)).Failure);
        windows.Next(new ChromeWindowResult(WindowSearchStatus.AmbiguousIdentity, 10, DateTime.UtcNow, null));
        windows.NextWait(new ChromeWindowResult(WindowSearchStatus.AmbiguousIdentity, 10, DateTime.UtcNow, null));
        Assert.Equal(IntegrationFailure.IdentityAmbiguous, (await Service().CreateOrRepairAsync(Client(), All(Client()), TestContext.Current.CancellationToken)).Failure);
    }

    [Fact]
    public async Task MissingIconPolicyArchiveStop()
    {
        Assert.Equal(IntegrationFailure.IconMissing, (await Service().CreateOrRepairAsync(Client(), All(Client()), TestContext.Current.CancellationToken)).Failure);
        GiveIcon();
        Assert.Equal(IntegrationFailure.ManagedPolicy, (await Service(new DenyPolicy()).CreateOrRepairAsync(Client(), All(Client()), TestContext.Current.CancellationToken)).Failure);
        Assert.Equal(IntegrationFailure.NotSupportedForProfile, (await Service().CreateOrRepairAsync(Client(archived: true), All(Client()), TestContext.Current.CancellationToken)).Failure);
    }

    [Fact]
    public async Task ForeignShortcutWithTheSameNameIsNotChanged()
    {
        GiveIcon();
        string foreign = Path.Combine(Desktop, "Chrome Client Alpha.lnk");
        new ShellLinkFile().Write(foreign, new ShortcutSpec(Chrome, "--user-data-dir=\"C:\\Somebody else\"", Environment.SystemDirectory, Chrome, "x", "Chrome.X"));
        byte[] before = File.ReadAllBytes(foreign);
        windows.Next(Found(Identity));

        var result = await Service().CreateOrRepairAsync(Client(), All(Client()), TestContext.Current.CancellationToken);
        Assert.Equal((IntegrationFailure.ShortcutConflict, "Chrome Client Alpha"), (result.Failure, result.ConflictName));
        Assert.Equal(before, File.ReadAllBytes(foreign));
    }

    [Fact]
    public async Task RenamedProfileMovesTheOldShortcutToTheBackup()
    {
        GiveIcon();
        windows.Next(Found(Identity));
        await Service().CreateOrRepairAsync(Client(), All(Client()), TestContext.Current.CancellationToken);

        time.Advance(TimeSpan.FromSeconds(2));
        windows.Next(Found(Identity));
        await Service().CreateOrRepairAsync(Client("Client Beta"), All(Client("Client Beta")), TestContext.Current.CancellationToken);
        Assert.Equal(["Chrome Client Beta.lnk"], Directory.GetFiles(Desktop).Select(Path.GetFileName));
        Assert.Contains(Directory.GetFiles(Path.Combine(folder.Path, "router", "shortcuts", "backup"), "*.lnk", SearchOption.AllDirectories), p => p.EndsWith("Chrome Client Alpha.lnk", StringComparison.Ordinal));
        Assert.Equal(2, Service().CountShortcuts(Client("Client Beta")));
    }

    [Fact]
    public async Task ExistingIconFromEarlierSetupIsTakenOver()
    {
        string external = folder.File("Chrome_Client.ico");
        File.WriteAllBytes(external, IcoFile.Pack([(32, [.. PngHeader, .. new byte[40]])]));
        new ShellLinkFile().Write(Path.Combine(Desktop, "Chrome Client Alpha.lnk"), new ShortcutSpec(Chrome, "--user-data-dir=\"" + DataDir + "\"", Environment.SystemDirectory, external, "old", Identity));
        Assert.Equal(IconState.External, Service().GetStatus(Client(), All(Client())).Icon);

        windows.Next(Found(Identity));
        Assert.Equal(IntegrationFailure.None, (await Service().CreateOrRepairAsync(Client(), All(Client()), TestContext.Current.CancellationToken)).Failure);
        Assert.Equal(File.ReadAllBytes(external), File.ReadAllBytes(Icons.PathFor(ClientId)));
        Assert.Equal(IconOrigin.Imported, Store.Get(ClientId).Icon);
        Assert.Single(Directory.GetFiles(Path.Combine(folder.Path, "router", "shortcuts", "backup"), "*.lnk", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task PinnedCopyIsDiagnosedAndVerifiedOnlyAfterAFreshStart()
    {
        GiveIcon();
        Directory.CreateDirectory(DataDir);
        windows.Next(Found(Identity));
        await Service().CreateOrRepairAsync(Client(), All(Client()), TestContext.Current.CancellationToken);
        string pinned = Path.Combine(Pins, "Chrome Client Alpha.lnk");
        File.Copy(Path.Combine(Desktop, "Chrome Client Alpha.lnk"), pinned);
        Assert.Equal(PinState.DetectedNotVerified, Service().GetStatus(Client(), All(Client())).Pin);

        // Already-open window: never closed, so the check times out instead of passing.
        windows.Always(Found(Identity, DateTime.UtcNow.AddMinutes(-5)));
        Assert.Equal(PinVerificationResult.TimedOut, await Service().VerifyPinAsync(Client(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));

        // Closed, then started again during the wait with the right identity.
        windows.Clear();
        windows.Next(NotRunning());
        windows.Always(Found(Identity, DateTime.UtcNow.AddSeconds(5)));
        Assert.Equal(PinVerificationResult.Verified, await Service().VerifyPinAsync(Client(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        var status = Service().GetStatus(Client(), All(Client()));
        Assert.Equal((PinState.PinnedVerified, 6), (status.Pin, status.ReadyCount));

        // A critical change of the pinned copy resets the verification.
        new ShellLinkFile().Write(pinned, new ShortcutSpec(Chrome, "--user-data-dir=\"" + DataDir + "\" --profile-directory=Default --incognito", Environment.SystemDirectory, Icons.PathFor(ClientId), "x", Identity));
        Assert.Equal(PinState.CriticalDrift, Service().GetStatus(Client(), All(Client())).Pin);
        Assert.Equal(PinVerificationResult.PinnedShortcutCritical, await Service().VerifyPinAsync(Client(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task NoPinnedShortcutMeansNothingToVerify()
    {
        Assert.Equal(PinVerificationResult.NoPinnedShortcut, await Service().VerifyPinAsync(Client(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RetireMovesOnlyDesktopAndStartMenuShortcuts()
    {
        GiveIcon();
        windows.Next(Found(Identity));
        await Service().CreateOrRepairAsync(Client(), All(Client()), TestContext.Current.CancellationToken);
        File.Copy(Path.Combine(Desktop, "Chrome Client Alpha.lnk"), Path.Combine(Pins, "Chrome Client Alpha.lnk"));
        Assert.Equal(2, Service().RetireShortcuts(Client()));
        Assert.Empty(Directory.GetFiles(Desktop));
        Assert.Empty(Directory.GetFiles(Programs));
        Assert.Single(Directory.GetFiles(Pins));
        Assert.True(Directory.Exists(Path.Combine(folder.Path, "Local")));
    }

    [Fact]
    public void ChangedIconIsReportedForTheIconFileAndOnlyThisProfilesShortcuts()
    {
        GiveIcon();
        string own = "--user-data-dir=\"" + DataDir + "\"";
        string desktop = Path.Combine(Desktop, "Chrome Client Alpha.lnk");
        string start = Path.Combine(Programs, "Chrome Client Alpha.lnk");
        string pinned = Path.Combine(Pins, "Chrome Client Alpha.lnk");
        foreach (string link in new[] { desktop, start, pinned })
        {
            new ShellLinkFile().Write(link, new ShortcutSpec(Chrome, own, Environment.SystemDirectory, Icons.PathFor(ClientId), "x", Identity));
        }

        string otherData = Resolver.Resolve(OtherId);
        new ShellLinkFile().Write(Path.Combine(Desktop, "Chrome Other.lnk"), new ShortcutSpec(Chrome, "--user-data-dir=\"" + otherData + "\"", Environment.SystemDirectory, Icons.PathFor(OtherId), "x", "Chrome.Other"));
        var before = Directory.GetFiles(folder.Path, "*.lnk", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);

        var reported = Service().NotifyIconChanged(Client());

        var call = Assert.Single(notifier.Calls);
        Assert.Equal(Icons.PathFor(ClientId), call.Icon);
        Assert.Equal(new[] { desktop, start, pinned }.Order(), call.Shortcuts.Order());
        Assert.Equal(call.Shortcuts, reported);
        Assert.All(before, f => Assert.Equal(f.Value, File.ReadAllBytes(f.Key)));
    }

    [Fact]
    public void NothingIsReportedForPersonalOrWithoutAnIcon()
    {
        Assert.Empty(Service().NotifyIconChanged(new BrowserProfile("Personal", "Personal", "#375C41", false)));
        Assert.Empty(Service().NotifyIconChanged(Client()));
        Assert.Empty(notifier.Calls);
    }

    private sealed class CapturingNotifier : IShellIconNotifier
    {
        public List<(string Icon, IReadOnlyList<string> Shortcuts)> Calls { get; } = [];

        public void IconChanged(string iconPath, IReadOnlyList<string> shortcuts) => Calls.Add((iconPath, shortcuts));
    }

    private static ChromeWindowResult Found(string identity, DateTime? started = null) => new(WindowSearchStatus.Found, 4242, started ?? DateTime.UtcNow, identity);

    private static ChromeWindowResult NotRunning() => new(WindowSearchStatus.NotRunning, 0, default, null);

    private sealed class CapturingStarter : IProcessStarter
    {
        public List<ProcessStartInfo> Started { get; } = [];

        public void Start(ProcessStartInfo startInfo) => Started.Add(startInfo);
    }

    /// <summary>Returns queued results for Find and WaitAsync, then the "always" result.</summary>
    private sealed class ScriptedLocator : IChromeWindowLocator
    {
        private readonly Queue<ChromeWindowResult> finds = new();
        private readonly Queue<ChromeWindowResult> waits = new();
        private ChromeWindowResult always = NotRunning();

        public void Next(ChromeWindowResult result) => finds.Enqueue(result);

        public void NextWait(ChromeWindowResult result) => waits.Enqueue(result);

        public void Always(ChromeWindowResult result) => always = result;

        public void Clear()
        {
            finds.Clear();
            waits.Clear();
            always = NotRunning();
        }

        public ChromeWindowResult Find(string chromePath, string dataDirectory) => finds.Count > 0 ? finds.Dequeue() : always;

        public Task<ChromeWindowResult> WaitAsync(string chromePath, string dataDirectory, TimeSpan timeout, CancellationToken cancellation) =>
            Task.FromResult(waits.Count > 0 ? waits.Dequeue() : Find(chromePath, dataDirectory));

        public IReadOnlyCollection<string> PersonalWindowIds(string chromePath) => [];
    }
}

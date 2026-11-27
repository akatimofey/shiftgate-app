using System.Diagnostics;
using ChromeUrlRouter.Windows.Chrome;
using ChromeUrlRouter.Windows.Shell;

namespace ChromeUrlRouter.Windows.Tests;

public sealed class ProcessCommandLineReaderTests
{
    [Fact]
    public void ReadsTheImageAndCommandLineOfAProcess()
    {
        using var self = Process.GetCurrentProcess();
        var snapshot = new NtProcessCommandLineReader().Read(self.Id);
        Assert.NotNull(snapshot);
        Assert.Equal(Path.GetFullPath(Environment.ProcessPath!), Path.GetFullPath(snapshot.ImagePath), ignoreCase: true);
        Assert.False(string.IsNullOrWhiteSpace(snapshot.CommandLine));
        Assert.Equal(self.StartTime.ToUniversalTime(), snapshot.StartTimeUtc, TimeSpan.FromSeconds(1));
    }

    [Theory(Explicit = true)]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(int.MaxValue)]
    public void UnreadableProcessesGiveNull(int processId)
    {
        Assert.Null(new NtProcessCommandLineReader().Read(processId));
    }
}

public sealed class ChromeWindowLocatorTests
{
    private const string Chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
    private const string Dir = @"C:\Users\Test User\AppData\Local\Google\Chrome-Work";

    private static ProcessSnapshot Snap(string commandLine, string image = Chrome) => new(1234, image, commandLine, DateTime.UtcNow);

    [Theory]
    [InlineData("\"" + Chrome + "\" --user-data-dir=\"" + Dir + "\" --profile-directory=Default", true)]
    [InlineData("\"" + Chrome + "\" \"--user-data-dir=" + Dir + "\\\\\" -- https://x.example/", true)]
    [InlineData("\"" + Chrome + "\" --type=renderer --user-data-dir=\"" + Dir + "\"", false)]
    [InlineData("\"" + Chrome + "\" --user-data-dir=\"" + Dir + "\" --user-data-dir=\"C:\\Other\"", false)]
    [InlineData("\"" + Chrome + "\" --user-data-dir=\"C:\\Users\\Test User\\AppData\\Local\\Google\\Chrome-Work2\"", false)]
    [InlineData("\"" + Chrome + "\"", false)]
    public void BrowserProcessMustHaveExactlyThisDataDirectory(string commandLine, bool expected)
    {
        Assert.Equal(expected, ChromeWindowLocator.IsBrowserOf(Snap(commandLine), Chrome, Dir));
    }

    [Fact]
    public void OtherExecutablesNeverMatch()
    {
        Assert.False(ChromeWindowLocator.IsBrowserOf(Snap("\"C:\\Evil\\chrome.exe\" --user-data-dir=\"" + Dir + "\"", @"C:\Evil\chrome.exe"), Chrome, Dir));
    }

    [Fact]
    public void NothingRunningMeansNotRunning()
    {
        var locator = new ChromeWindowLocator(new NtProcessCommandLineReader(), () => []);
        Assert.Equal(WindowSearchStatus.NotRunning, locator.Find(Chrome, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).Status);
    }

    [Theory]
    [InlineData("Chrome.ChromeWork.Default", IdentityCheck.Accepted)]
    [InlineData("Chrome", IdentityCheck.SameAsPersonal)]
    [InlineData("chrome", IdentityCheck.SameAsPersonal)]
    [InlineData("Chrome.UserLevel", IdentityCheck.SameAsPersonal)]
    [InlineData("Chrome.ChromeTestProfile.Default", IdentityCheck.UsedByAnotherEnvironment)]
    [InlineData("", IdentityCheck.Missing)]
    [InlineData(null, IdentityCheck.Missing)]
    public void IdentityRules(string? candidate, IdentityCheck expected)
    {
        Assert.Equal(expected, AppUserModelIdValidator.Check(candidate, ["Chrome.UserLevel"], ["Chrome.ChromeTestProfile.Default"]));
    }
}

/// <summary>
/// Explicit Windows 11 integration tests that start Chrome in a disposable environment and inspect the host's
/// Chrome process and window inventory. Shortcut writes are kept in the temporary folder.
/// </summary>
public sealed class TemporaryChromeEnvironmentTests : IDisposable
{
    private readonly TempFolder folder = new();

    public void Dispose()
    {
        for (int attempt = 0; attempt < 40; attempt++)
        {
            try
            {
                folder.Dispose();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(250);
            }
        }
    }

    [Fact(Explicit = true)]
    public async Task FindsTheRealWindowReadsItsIdentityAndWritesAVerifiedShortcut()
    {
        string? chrome = ChromeLocator.CreateDefault().TryFind();
        Assert.SkipWhen(chrome is null, "Signed Google Chrome is not installed.");

        string dataDir = Path.Combine(folder.Path, "Chrome-Router-Test");
        var start = new ProcessStartInfo(chrome!) { UseShellExecute = false };
        foreach (string argument in new[] { "--user-data-dir=" + dataDir, "--profile-directory=Default", "--no-first-run", "--no-default-browser-check", "about:blank" })
        {
            start.ArgumentList.Add(argument);
        }

        using (Process.Start(start))
        {
        }

        var locator = ChromeWindowLocator.CreateDefault();
        ChromeWindowResult result = new(WindowSearchStatus.NotRunning, 0, default, null);
        try
        {
            result = await locator.WaitAsync(chrome!, dataDir, TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
            Assert.Equal(WindowSearchStatus.Found, result.Status);
            Assert.NotNull(result.AppUserModelId);
            Assert.StartsWith("Chrome.", result.AppUserModelId, StringComparison.Ordinal);
            Assert.Equal(IdentityCheck.Accepted, AppUserModelIdValidator.Check(result.AppUserModelId, locator.PersonalWindowIds(chrome!), []));

            // The same identity written into a shortcut reads back unchanged and evaluates Healthy.
            string link = folder.File("Chrome Router Test.lnk");
            var spec = new ShortcutSpec(chrome!, EnvironmentShortcut.Arguments(dataDir), Path.GetDirectoryName(chrome)!, chrome!, "Chrome Router Test", result.AppUserModelId!);
            new ShortcutService(new ShellLinkFile(), folder.File("router"), TimeProvider.System).Write(link, spec, info => ShortcutEvaluator.BelongsTo(info, chrome!, dataDir));
            var evaluation = ShortcutEvaluator.Evaluate(new ShellLinkFile().Read(link), new ExpectedShortcut(chrome!, dataDir, result.AppUserModelId, chrome));
            Assert.Equal(ShortcutHealth.Healthy, evaluation.Health);
        }
        finally
        {
            CloseTemporaryEnvironment(locator, chrome!, dataDir, result.ProcessId);
        }

        Assert.Equal(WindowSearchStatus.NotRunning, locator.Find(chrome!, dataDir).Status);
    }

    /// <summary>
    /// End to end on Windows 11: the real service opens a temporary client environment, reads its identity, writes both
    /// shortcuts into temporary desktop and Start menu folders, and a second run changes nothing. Then a pinned copy
    /// in a temporary pins folder is diagnosed. Only temporary folders are written.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task CreateShortcutsEndToEndWithATemporaryEnvironment()
    {
        string? chrome = ChromeLocator.CreateDefault().TryFind();
        Assert.SkipWhen(chrome is null, "Signed Google Chrome is not installed.");

        const string clientId = "client-00000000000000000000000000c0ffee";
        var resolver = new DataDirectoryResolver(Path.Combine(folder.Path, "Local"));
        string dataDir = resolver.Resolve(clientId);
        foreach (string sub in new[] { "Desktop", "Programs", "Pins" })
        {
            Directory.CreateDirectory(folder.File(sub));
        }

        var reader = new NtProcessCommandLineReader();
        var locator = new ChromeWindowLocator(reader);
        var icons = new IconService(folder.File("icons"), TimeProvider.System);
        icons.SaveGenerated(clientId, [(16, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[40]])]);
        var service = new WindowsIntegrationService(
            new ShellFolders(folder.File("Desktop"), folder.File("Programs"), folder.File("Pins"), [folder.File("Programs")]),
            new ShortcutService(new ShellLinkFile(), folder.File("shortcuts"), TimeProvider.System),
            icons,
            new WindowsIntegrationStore(folder.File(WindowsIntegrationStore.FileName)),
            locator,
            reader,
            new StubLocator(chrome!),
            resolver,
            new AllowPolicy(),
            new ProfileIsolationGuard(_ => null),
            new ProcessStarter(),
            TimeProvider.System);
        var profile = new Core.Configuration.BrowserProfile(clientId, "Router Test", "#0E7C86", false);
        IReadOnlyList<Core.Configuration.BrowserProfile> all = [profile];

        try
        {
            var created = await service.CreateOrRepairAsync(profile, all, TestContext.Current.CancellationToken);
            Assert.Equal(new IntegrationResult(IntegrationFailure.None, true), created);
            var status = service.GetStatus(profile, all);
            Assert.Equal((ShortcutHealth.Healthy, ShortcutHealth.Healthy, IdentityState.Verified, IconState.Managed), (status.Desktop.Health, status.StartMenu.Health, status.Identity, status.Icon));
            Assert.StartsWith("Chrome.", status.AppUserModelId, StringComparison.Ordinal);

            Assert.False((await service.CreateOrRepairAsync(profile, all, TestContext.Current.CancellationToken)).Changed);

            File.Copy(status.Desktop.Path!, folder.File(Path.Combine("Pins", "Chrome Router Test.lnk")));
            Assert.Equal(PinState.DetectedNotVerified, service.GetStatus(profile, all).Pin);
        }
        finally
        {
            CloseTemporaryEnvironment(locator, chrome!, dataDir, 0);
        }
    }

    /// <summary>Ends only the browser process confirmed for the temporary data directory (and its children).</summary>
    private static void CloseTemporaryEnvironment(ChromeWindowLocator locator, string chrome, string dataDir, int knownProcessId)
    {
        int processId = knownProcessId > 0 ? knownProcessId : locator.Find(chrome, dataDir).ProcessId;
        if (processId <= 0)
        {
            return;
        }

        try
        {
            using var browser = Process.GetProcessById(processId);
            browser.Kill(entireProcessTree: true);
            browser.WaitForExit(15000);
        }
        catch (ArgumentException)
        {
            // Already gone.
        }

        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (locator.Find(chrome, dataDir).Status != WindowSearchStatus.NotRunning && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(250);
        }
    }
}

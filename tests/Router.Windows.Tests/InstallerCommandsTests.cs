using ChromeUrlRouter.Windows.Chrome;
using ChromeUrlRouter.Windows.Configuration;
using ChromeUrlRouter.Windows.Routing;

namespace ChromeUrlRouter.Windows.Tests;

public sealed class InstallerCommandsTests : IDisposable
{
    private const string Demo = """
        {"schemaVersion":4,"defaultTarget":"Ask","rules":[{"domain":"example.com","target":"Personal","scope":"Exact"}],
         "profiles":[{"id":"Personal","name":"Personal","color":"#375C41"},{"id":"Work","name":"Work","color":"#005C96","dataDirectory":"Chrome-Work"}]}
        """;

    private readonly TempFolder folder = new();

    public void Dispose() => folder.Dispose();

    private ConfigStore Store(string json)
    {
        File.WriteAllText(folder.File("config.json"), json);
        return new ConfigStore(folder.File("config.json"));
    }

    private int SelfTest(string json, IChromeLocator? locator = null, IChromePolicyGuard? policy = null, ProfileIsolationGuard? isolation = null) =>
        InstallerCommands.SelfTest(
            Store(json),
            locator ?? new StubLocator(@"C:\Chrome\chrome.exe"),
            policy ?? new AllowPolicy(),
            new DataDirectoryResolver(@"C:\Local"),
            isolation ?? new ProfileIsolationGuard(_ => null));

    [Fact]
    public void SelfTestPassesForValidSetup()
    {
        Assert.Equal(ExitCodes.Success, SelfTest(Demo));
    }

    [Fact]
    public void SelfTestFailsForInvalidConfiguration()
    {
        Assert.Equal(ExitCodes.CommandFailed, SelfTest("{\"schemaVersion\":4}"));
    }

    [Fact]
    public void SelfTestFailsWithoutTrustedChrome()
    {
        Assert.Equal(ExitCodes.CommandFailed, SelfTest(Demo, locator: new ThrowingLocator(new ChromeNotFoundException())));
        Assert.Equal(ExitCodes.CommandFailed, SelfTest(Demo, locator: new ThrowingLocator(new ChromeNotTrustedException())));
    }

    [Fact]
    public void SelfTestFailsUnderManagedPolicy()
    {
        Assert.Equal(ExitCodes.CommandFailed, SelfTest(Demo, policy: new DenyPolicy()));
    }

    [Fact]
    public void SelfTestFailsWhenAProfileFolderIsALink()
    {
        var linkAtWork = new ProfileIsolationGuard(path => path.EndsWith("Chrome-Work", StringComparison.OrdinalIgnoreCase) ? FileAttributes.Directory | FileAttributes.ReparsePoint : null);
        Assert.Equal(ExitCodes.CommandFailed, SelfTest(Demo, isolation: linkAtWork));
    }

    [Fact]
    public void RoutingSanityCheckPassesInThisBuild()
    {
        InstallerCommands.RoutingSanityCheck();
    }

    [Fact]
    public void PackageSelfTestPassesInThisBuild()
    {
        Assert.Null(InstallerCommands.PackageChecks());
        using var output = new StringWriter();
        Assert.Equal(ExitCodes.Success, InstallerCommands.PackageSelfTest(output));
        Assert.Equal("package-self-test: passed", output.ToString().Trim());
    }

    [Fact]
    public void PackageSelfTestReportsOnlyTheFailedCheckName()
    {
        using var output = new StringWriter();
        Assert.Equal(ExitCodes.CommandFailed, InstallerCommands.PackageSelfTest(output, TimeSpan.FromSeconds(5), () => "routing"));
        Assert.Equal("package-self-test: failed (routing)", output.ToString().Trim());
    }

    [Fact]
    public void PackageSelfTestFailsOnUnexpectedExceptionWithoutDetails()
    {
        using var output = new StringWriter();
        Assert.Equal(ExitCodes.CommandFailed, InstallerCommands.PackageSelfTest(output, TimeSpan.FromSeconds(5), () => throw new InvalidOperationException("secret https://example.com/?token=1")));
        Assert.Equal("package-self-test: failed (unexpected)", output.ToString().Trim());
    }

    [Fact]
    public void PackageSelfTestIsBoundedInTime()
    {
        using var release = new ManualResetEventSlim();
        using var output = new StringWriter();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            Assert.Equal(ExitCodes.CommandFailed, InstallerCommands.PackageSelfTest(output, TimeSpan.FromMilliseconds(200), () =>
            {
                release.Wait(TimeSpan.FromSeconds(30));
                return null;
            }));
        }
        finally
        {
            release.Set();
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));
        Assert.Equal("package-self-test: failed (timeout)", output.ToString().Trim());
    }

    [Fact]
    public void PackageSelfTestTimeoutIsShort()
    {
        Assert.True(InstallerCommands.PackageSelfTestTimeout <= TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void MergeSeedReturnsInstallerExitCodes()
    {
        Assert.Equal(ExitCodes.Success, InstallerCommands.MergeSeed(Store(Demo), folder.File("seed.json")));
        Assert.Equal(ExitCodes.CommandFailed, InstallerCommands.MergeSeed(Store("{\"schemaVersion\":2,\"defaultTarget\":\"Ask\",\"rules\":[]}"), folder.File("seed.json")));
        Assert.Equal(ExitCodes.CommandFailed, InstallerCommands.MergeSeed(Store("{\"schemaVersion\":2,\"rules\":["), folder.File("seed.json")));
    }
}

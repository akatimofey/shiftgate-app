using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Testing;
using ChromeUrlRouter.Windows.Chrome;

namespace ChromeUrlRouter.Windows.Tests;

public sealed class ChromeLauncherTests
{
    private const string Client = "client-0123456789abcdef0123456789abcdef";
    private const string Root = @"C:\Users\Test User\AppData\Local";

    /// <summary>Named profiles (Work, TestProfile) carry their own folder; Personal and clients use the fixed layout.</summary>
    private static BrowserProfile ProfileFor(string id) =>
        new(id, id, "#005C96", Archived: false, DataDirectory: id is "Work" or "TestProfile" ? "Chrome-" + id : null);

    [Fact]
    public void TestRunnerTimesOutWhenAChildKeepsItsOutputOpen()
    {
        using var folder = new TempFolder();
        string ready = folder.File("started");
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "ArgvEcho.exe"))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
        };
        start.ArgumentList.Add("--test-hold-stdout-open");
        start.ArgumentList.Add(ready);

        Assert.Throws<TimeoutException>(() => ProcessTestRunner.Run(start, TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));
        Assert.True(File.Exists(ready));
    }

    private sealed class FixedLocator(string path) : IChromeLocator
    {
        public string Find() => path;
    }

    private sealed class MissingLocator : IChromeLocator
    {
        public string Find() => throw new ChromeNotFoundException();
    }

    private sealed class CapturingStarter : IProcessStarter
    {
        public List<ProcessStartInfo> Started { get; } = [];

        public void Start(ProcessStartInfo startInfo) => Started.Add(startInfo);
    }

    /// <summary>Really starts the process (ArgvEcho) and records the argv it received.</summary>
    private sealed class EchoStarter : IProcessStarter
    {
        public string[]? ReceivedArguments { get; private set; }

        public void Start(ProcessStartInfo startInfo)
        {
            startInfo.RedirectStandardOutput = true;
            startInfo.StandardOutputEncoding = Encoding.UTF8;
            var result = ProcessTestRunner.Run(startInfo, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Assert.Equal(0, result.Code);
            ReceivedArguments = JsonSerializer.Deserialize<string[]>(result.Output);
        }
    }

    private sealed class NoPolicy : IChromePolicyGuard
    {
        public void EnsureUserDataDirNotManaged()
        {
        }
    }

    private sealed class ManagedPolicy : IChromePolicyGuard
    {
        public void EnsureUserDataDirNotManaged() => throw new ChromePolicyException();
    }

    private static readonly ProfileIsolationGuard NoLinks = new(_ => null);

    private static ChromeLauncher Create(
        IProcessStarter starter,
        bool directoryExists = true,
        IChromeLocator? locator = null,
        IChromePolicyGuard? policy = null,
        ProfileIsolationGuard? isolation = null) =>
        new(
            locator ?? new FixedLocator(@"C:\Chrome\chrome.exe"),
            new DataDirectoryResolver(Root),
            starter,
            _ => directoryExists,
            policy ?? new NoPolicy(),
            isolation ?? NoLinks);

    [Fact]
    public void JunctionInProfilePathFailsWithoutStarting()
    {
        var starter = new CapturingStarter();
        var junctionAtChromeWork = new ProfileIsolationGuard(path =>
            path.EndsWith(@"\Google\Chrome-Work", StringComparison.OrdinalIgnoreCase) ? FileAttributes.Directory | FileAttributes.ReparsePoint : FileAttributes.Directory);

        Assert.Throws<ProfileIsolationException>(() => Create(starter, isolation: junctionAtChromeWork).Open(ProfileFor("Work"), "https://example.com/", initialize: false));
        Create(starter, isolation: junctionAtChromeWork).Open("Personal", "https://example.com/", initialize: false);
        Assert.Single(starter.Started);
    }

    [Fact]
    public void ManagedUserDataDirPolicyFailsWithoutStarting()
    {
        var starter = new CapturingStarter();
        Assert.Throws<ChromePolicyException>(() => Create(starter, policy: new ManagedPolicy()).Open("Personal", "https://example.com/", initialize: false));
        Assert.Throws<ChromePolicyException>(() => Create(starter, policy: new ManagedPolicy()).Open(Client, url: null, initialize: true));
        Assert.Empty(starter.Started);
    }

    [Theory]
    [InlineData("Personal", @"C:\Users\Test User\AppData\Local\Google\Chrome\User Data")]
    [InlineData("Work", @"C:\Users\Test User\AppData\Local\Google\Chrome-Work")]
    [InlineData("TestProfile", @"C:\Users\Test User\AppData\Local\Google\Chrome-TestProfile")]
    [InlineData(Client, @"C:\Users\Test User\AppData\Local\Google\Chrome-Clients\" + Client)]
    public void StartsChromeWithExplicitDataDirectoryAndUnchangedUrl(string profile, string dataDirectory)
    {
        var starter = new CapturingStarter();
        const string url = "https://example.com/?a=1&b=%22%20#fragment";

        Create(starter).Open(ProfileFor(profile), url, initialize: false);

        var start = Assert.Single(starter.Started);
        Assert.Equal(@"C:\Chrome\chrome.exe", start.FileName);
        Assert.False(start.UseShellExecute);
        Assert.Equal(string.Empty, start.Arguments);
        Assert.Equal(["--user-data-dir=" + dataDirectory, "--", url], start.ArgumentList);
    }

    [Fact]
    public void RefusesUninitializedProfileWithoutStarting()
    {
        var starter = new CapturingStarter();
        Assert.Throws<ProfileNotInitializedException>(() => Create(starter, directoryExists: false).Open(Client, "https://example.com/", initialize: false));
        Assert.Empty(starter.Started);
    }

    [Fact]
    public void InitializeOpensBlankPageEvenWhenDirectoryIsMissing()
    {
        var starter = new CapturingStarter();
        Create(starter, directoryExists: false).Open(Client, url: null, initialize: true);
        Assert.Equal("about:blank", Assert.Single(starter.Started).ArgumentList[2]);
    }

    [Theory]
    [InlineData("--incognito")]
    [InlineData("file:///C:/x")]
    [InlineData("https://example.com/ --flag")]
    [InlineData("https://user@example.com/")]
    public void RefusesInvalidUrlsWithoutStarting(string url)
    {
        var starter = new CapturingStarter();
        Assert.Throws<ArgumentException>(() => Create(starter).Open("Personal", url, initialize: false));
        Assert.Empty(starter.Started);
    }

    [Theory]
    [InlineData("Ask")]
    [InlineData("..\\..\\Windows")]
    public void RefusesUnknownProfiles(string profile)
    {
        var starter = new CapturingStarter();
        Assert.Throws<ArgumentException>(() => Create(starter).Open(profile, "https://example.com/", initialize: false));
        Assert.Empty(starter.Started);
    }

    [Fact]
    public void MissingChromeFailsWithoutStarting()
    {
        var starter = new CapturingStarter();
        Assert.Throws<ChromeNotFoundException>(() => Create(starter, locator: new MissingLocator()).Open("Personal", "https://example.com/", initialize: false));
        Assert.Empty(starter.Started);
    }

    // Harness A-cases: the argv the child process actually receives through CreateProcess equals the intended list.
    [Theory]
    [InlineData("https://example.com/?a=1&b=%22%20#fragment")]
    [InlineData("https://example.com/^&|<>%PATH%")]
    [InlineData("https://example.com/\u043f\u0443\u0442\u044c?q=\u00e9")]
    [InlineData("https://example.com/'x'")]
    [InlineData("https://example.com/--incognito")]
    public void ChildProcessReceivesExactlyThreeArguments(string url)
    {
        const string root = "C:\\Users\\\u0422\u0435\u0441\u0442 User\\AppData\\Local";
        string echo = Path.Combine(AppContext.BaseDirectory, "ArgvEcho.exe");
        var starter = new EchoStarter();
        var resolver = new DataDirectoryResolver(root);
        var launcher = new ChromeLauncher(new FixedLocator(echo), resolver, starter, _ => true, new NoPolicy(), NoLinks);

        foreach (string profile in new[] { "Personal", "Work", "TestProfile", Client })
        {
            launcher.Open(ProfileFor(profile), url, initialize: false);
            Assert.NotNull(starter.ReceivedArguments);
            Assert.Equal(["--user-data-dir=" + resolver.Resolve(ProfileFor(profile)), "--", url], starter.ReceivedArguments);
        }
    }

    // F11: a link of the maximum accepted length still fits into one Windows command line with a long profile path.
    [Fact]
    public void LongestAcceptedLinkReachesTheChildProcessIntact()
    {
        string root = @"C:\Users\" + new string('u', 64) + @"\AppData\Local";
        string echo = Path.Combine(AppContext.BaseDirectory, "ArgvEcho.exe");
        string prefix = "https://example.com/";
        string url = prefix + new string('a', Core.Routing.UrlPolicy.MaxLength - prefix.Length);
        var starter = new EchoStarter();
        var resolver = new DataDirectoryResolver(root);
        new ChromeLauncher(new FixedLocator(echo), resolver, starter, _ => true, new NoPolicy(), NoLinks).Open(Client, url, initialize: false);
        Assert.NotNull(starter.ReceivedArguments);
        Assert.Equal(["--user-data-dir=" + resolver.Resolve(Client), "--", url], starter.ReceivedArguments);
    }
}

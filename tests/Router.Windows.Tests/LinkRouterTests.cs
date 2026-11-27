using ChromeUrlRouter.Windows.Chrome;
using ChromeUrlRouter.Windows.Configuration;
using ChromeUrlRouter.Windows.History;
using ChromeUrlRouter.Windows.Routing;

namespace ChromeUrlRouter.Windows.Tests;

public sealed class LinkRouterTests : IDisposable
{
    private const string Client = "client-0123456789abcdef0123456789abcdef";
    private const string Archived = "client-fedcba9876543210fedcba9876543210";

    private const string Config = """
        {"schemaVersion":4,"defaultTarget":"Ask",
         "rules":[{"domain":"work.example","target":"Work","scope":"Subdomains"},
                  {"domain":"client.example","target":"client-0123456789abcdef0123456789abcdef","scope":"Exact"},
                  {"domain":"old.example","target":"client-fedcba9876543210fedcba9876543210","scope":"Exact"}],
         "profiles":[{"id":"Personal","name":"Personal","color":"#375C41","archived":false},
                     {"id":"Work","name":"Work","color":"#005C96","dataDirectory":"Chrome-Work","archived":false},
                     {"id":"client-0123456789abcdef0123456789abcdef","name":"Client A","color":"#123456","archived":false},
                     {"id":"client-fedcba9876543210fedcba9876543210","name":"Client B","color":"#654321","archived":true}]}
        """;

    private readonly TempFolder folder = new();
    private readonly RecordingStarter starter = new();

    public void Dispose() => folder.Dispose();

    private LinkRouter Create(IProfileChooser chooser, string? configJson = Config, bool initialized = true, IChromeLocator? locator = null, IChromePolicyGuard? policy = null, ILinkHistory? history = null)
    {
        string configPath = folder.File("config.json");
        if (configJson is not null)
        {
            File.WriteAllText(configPath, configJson);
        }

        var launcher = new ChromeLauncher(
            locator ?? new StubLocator(@"C:\Chrome\chrome.exe"),
            new DataDirectoryResolver(@"C:\Local"),
            starter,
            _ => initialized,
            policy ?? new AllowPolicy(),
            new ProfileIsolationGuard(_ => null));
        return new LinkRouter(new ConfigStore(configPath), launcher, chooser, history);
    }

    [Fact]
    public void KnownHostOpensWithoutAsking()
    {
        var chooser = new FakeChooser(null);
        var result = Create(chooser).Route("https://a.work.example/page?q=1");

        Assert.Equal(RoutingResult.Opened, result);
        Assert.Equal(0, chooser.Calls);
        var start = Assert.Single(starter.Started);
        Assert.Equal([@"--user-data-dir=C:\Local\Google\Chrome-Work", "--", "https://a.work.example/page?q=1"], start.ArgumentList);
    }

    [Fact]
    public void UnknownHostAsksAndOpensTheChosenProfile()
    {
        var chooser = new FakeChooser(Client);
        var result = Create(chooser).Route("https://unknown.example/");

        Assert.Equal(RoutingResult.Opened, result);
        Assert.Equal(1, chooser.Calls);
        Assert.Contains(@"--user-data-dir=C:\Local\Google\Chrome-Clients\" + Client, Assert.Single(starter.Started).ArgumentList);
    }

    [Fact]
    public void ClientWithAReadableFolderOpensExactlyThatFolder()
    {
        const string schema4 = """
            {"schemaVersion":4,"defaultTarget":"Ask",
             "rules":[{"domain":"justtest.example","target":"client-0123456789abcdef0123456789abcdef","scope":"Subdomains"}],
             "profiles":[{"id":"Personal","name":"Personal","color":"#375C41","locked":true},
                         {"id":"client-0123456789abcdef0123456789abcdef","name":"Just Test","color":"#123456","dataDirectory":"Chrome-JustTest"}]}
            """;
        Assert.Equal(RoutingResult.Opened, Create(new FakeChooser(null), schema4).Route("https://a.justtest.example/"));
        Assert.Equal([@"--user-data-dir=C:\Local\Google\Chrome-JustTest", "--", "https://a.justtest.example/"], Assert.Single(starter.Started).ArgumentList);
    }
    [Fact]
    public void SafeLinksOpensTheOriginalLinkInTheProfileOfTheWrappedAddress()
    {
        const string wrapped = "https://eur01.safelinks.protection.outlook.com/?url=https%3A%2F%2Fa.work.example%2Fx&data=1";
        var chooser = new FakeChooser("Personal");
        Assert.Equal(RoutingResult.Opened, Create(chooser).Route(wrapped));
        Assert.Equal(0, chooser.Calls);
        Assert.Equal([@"--user-data-dir=C:\Local\Google\Chrome-Work", "--", wrapped], Assert.Single(starter.Started).ArgumentList);
    }

    [Fact]
    public void AmbiguousSafeLinksAsksAndPassesTheOriginalWrapper()
    {
        const string wrapped = "https://one.safelinks.protection.outlook.com/?url=https%3A%2F%2Fa.work.example&%75rl=https%3A%2F%2Fclient.example";
        var chooser = new FakeChooser("Personal", remember: true);

        Assert.Equal(RoutingResult.Opened, Create(chooser).Route(wrapped));
        Assert.Equal(1, chooser.Calls);
        Assert.Equal([@"--user-data-dir=C:\Local\Google\Chrome\User Data", "--", wrapped], Assert.Single(starter.Started).ArgumentList);
        Assert.DoesNotContain(new ConfigStore(folder.File("config.json")).Load().Configuration.Rules,
            rule => rule.Domain == "a.work.example");
        var model = ChooserModel.Create(new ConfigStore(folder.File("config.json")).Load().Configuration, new Uri(wrapped));
        Assert.Null(model.Destination);
        Assert.Null(model.DestinationAddress);
        Assert.False(model.CanRemember);
    }

    [Fact]
    public void SafeLinksWithoutAReadableAddressAsks()
    {
        var chooser = new FakeChooser("Personal");
        Create(chooser).Route("https://eur01.safelinks.protection.outlook.com/?data=1");
        Assert.Equal(1, chooser.Calls);
    }

    [Fact]
    public void PinningASafeLinksLinkAddsARuleForTheWrappedHost()
    {
        const string wrapped = "https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?url=https%3A%2F%2Fdocs.newsite.example%2Fp&locale=en-us";
        Assert.Equal(RoutingResult.Opened, Create(new FakeChooser(Client, remember: true)).Route(wrapped));
        var config = new ConfigStore(folder.File("config.json")).Load().Configuration;
        Assert.Contains(config.Rules, r => r.Domain == "docs.newsite.example" && r.Target == Client && r.Scope == Core.Configuration.MatchScope.Exact);
        Assert.DoesNotContain(config.Rules, r => r.Domain.Contains("onecdn", StringComparison.Ordinal));
        Assert.Equal(wrapped, starter.Started[0].ArgumentList[2]);
    }

    [Fact]
    public void ArchivedTargetAsks()
    {
        var chooser = new FakeChooser(null);
        Create(chooser).Route("https://old.example/");
        Assert.Equal(1, chooser.Calls);
    }

    [Fact]
    public void CancelOpensNothingAndSucceeds()
    {
        var result = Create(new FakeChooser(null)).Route("https://unknown.example/");
        Assert.Equal(new RoutingResult(ExitCodes.Success, RoutingFailure.None), result);
        Assert.Empty(starter.Started);
    }

    [Theory]
    [InlineData(Archived)]
    [InlineData("Ask")]
    [InlineData("TestProfile")]
    [InlineData("client-00000000000000000000000000000000")]
    public void ChoiceOutsideActiveProfilesFailsClosed(string answer)
    {
        var result = Create(new FakeChooser(answer)).Route("https://unknown.example/");
        Assert.Equal(RoutingResult.Failed(RoutingFailure.InvalidChoice), result);
        Assert.Empty(starter.Started);
    }

    [Fact]
    public void InvalidUrlFailsBeforeReadingConfiguration()
    {
        var result = Create(new FakeChooser(null), configJson: null).Route("--incognito");
        Assert.Equal(RoutingFailure.InvalidArguments, result.Failure);
        Assert.Equal(ExitCodes.RoutingFailed, result.ExitCode);
    }

    [Fact]
    public void OverLongLinkIsRefusedWithItsOwnReason()
    {
        var chooser = new FakeChooser("Personal");
        var result = Create(chooser).Route("https://work.example/" + new string('a', Core.Routing.UrlPolicy.MaxLength));
        Assert.Equal(RoutingResult.Failed(RoutingFailure.UrlTooLong), result);
        Assert.Equal(0, chooser.Calls);
        Assert.Empty(starter.Started);
    }

    [Fact]
    public void InvalidConfigurationFailsClosed()
    {
        var chooser = new FakeChooser("Personal");
        var result = Create(chooser, configJson: "{\"schemaVersion\":4}").Route("https://work.example/");
        Assert.Equal(RoutingFailure.InvalidConfiguration, result.Failure);
        Assert.Equal(0, chooser.Calls);
        Assert.Empty(starter.Started);
    }

    [Fact]
    public void MissingConfigurationIsUnreadable()
    {
        var result = Create(new FakeChooser(null), configJson: null).Route("https://work.example/");
        Assert.Equal(RoutingFailure.ConfigurationUnreadable, result.Failure);
    }

    [Fact]
    public void UninitializedProfileIsRefused()
    {
        var result = Create(new FakeChooser(null), initialized: false).Route("https://work.example/");
        Assert.Equal(RoutingFailure.ProfileNotInitialized, result.Failure);
        Assert.Empty(starter.Started);
    }

    [Fact]
    public void MissingChromeIsReported()
    {
        var result = Create(new FakeChooser(null), locator: new ThrowingLocator(new ChromeNotFoundException())).Route("https://work.example/");
        Assert.Equal(RoutingFailure.ChromeNotFound, result.Failure);
    }

    [Fact]
    public void UntrustedChromeIsReported()
    {
        var result = Create(new FakeChooser(null), locator: new ThrowingLocator(new ChromeNotTrustedException())).Route("https://work.example/");
        Assert.Equal(RoutingFailure.ChromeNotTrusted, result.Failure);
    }

    [Fact]
    public void RememberAddsExactRuleSoTheNextLinkOpensWithoutAsking()
    {
        var first = Create(new FakeChooser(Client, remember: true));
        Assert.Equal(RoutingResult.Opened, first.Route("https://docs.unknown.example/a?token=1"));

        var config = new ConfigStore(folder.File("config.json")).Load().Configuration;
        Assert.Contains(config.Rules, r => r.Domain == "docs.unknown.example" && r.Target == Client && r.Scope == Core.Configuration.MatchScope.Exact);

        var chooser = new FakeChooser(null);
        var second = new LinkRouter(new ConfigStore(folder.File("config.json")), CreateLauncher(), chooser);
        Assert.Equal(RoutingResult.Opened, second.Route("https://docs.unknown.example/other"));
        Assert.Equal(0, chooser.Calls);
        Assert.Equal(2, starter.Started.Count);
    }

    [Theory]
    [InlineData("https://eur01.safelinks.protection.outlook.com/?url=x")]
    [InlineData("https://xn--80ak6aa92e.com/")]
    [InlineData("https://127.0.0.1/")]
    public void RememberIsIgnoredForSafeLinksLookalikesAndIpHosts(string url)
    {
        Assert.Equal(RoutingResult.Opened, Create(new FakeChooser("Personal", remember: true)).Route(url));
        Assert.Equal(Config, File.ReadAllText(folder.File("config.json")));
    }

    [Fact]
    public void FailedRuleSaveStillOpensTheLink()
    {
        Create(new FakeChooser(Client, remember: true)); // writes config.json
        // Simulate a concurrent edit: the file no longer matches what the router loaded.
        var chooserThatEditsConfig = new EditingChooser(folder.File("config.json"), Client);
        var racing = new LinkRouter(new ConfigStore(folder.File("config.json")), CreateLauncher(), chooserThatEditsConfig);

        var result = racing.Route("https://docs.unknown.example/");

        Assert.Equal(new RoutingResult(ExitCodes.Success, RoutingFailure.None, RuleSaveFailed: true), result);
        Assert.Single(starter.Started);
    }

    [Fact]
    public void HistoryRecordsTheOriginalLinkAfterChromeStarted()
    {
        var history = new RecordingHistory(() => starter.Started.Count);
        Assert.Equal(RoutingResult.Opened, Create(new FakeChooser(null), history: history).Route("https://a.work.example/page?q=1#f"));
        Assert.Equal(("Work", "https://a.work.example/page?q=1#f", 1), Assert.Single(history.Records));
    }

    [Fact]
    public void HistoryRecordsTheChosenProfile()
    {
        var history = new RecordingHistory(() => starter.Started.Count);
        Create(new FakeChooser(Client), history: history).Route("https://unknown.example/");
        Assert.Equal(Client, Assert.Single(history.Records).ProfileId);
    }

    [Fact]
    public void NothingIsRecordedWhenTheLinkDidNotOpen()
    {
        var history = new RecordingHistory(() => starter.Started.Count);
        Create(new FakeChooser(null), history: history).Route("https://unknown.example/");
        Create(new FakeChooser(null), initialized: false, history: history).Route("https://work.example/");
        Create(new FakeChooser(null), locator: new ThrowingLocator(new ChromeNotTrustedException()), history: history).Route("https://work.example/");
        Create(new FakeChooser(Archived), history: history).Route("https://unknown.example/");
        Assert.Empty(history.Records);
    }

    [Fact]
    public void HistoryFailureNeverAffectsTheResult()
    {
        var result = Create(new FakeChooser(null), history: new FailingHistory()).Route("https://work.example/");
        Assert.Equal(RoutingResult.Opened, result);
        Assert.Single(starter.Started);
    }

    [Fact]
    public void RealHistoryStoreRecordsThroughTheRouter()
    {
        var store = new HistoryStore(folder.File("history"), HistoryRetention.TwelveMonths, new DpapiProtector(), TimeProvider.System);
        Create(new FakeChooser(null), history: store).Route("https://a.work.example/x?token=1");
        var entry = Assert.Single(store.ReadAll());
        Assert.Equal(("Work", "https://a.work.example/x?token=1"), (entry.ProfileId, entry.Url));
    }

    [Theory]
    [InlineData("https://a.work.example/x?token=SECRET#frag", "https://a.work.example/x", Core.Routing.HistoryEntryKind.Sanitized)]
    [InlineData("https://eur01.safelinks.protection.outlook.com/?url=https%3A%2F%2Fa.work.example%2Fx%3Ftoken%3DSECRET&data=05", "a.work.example", Core.Routing.HistoryEntryKind.SafeLinkMetadata)]
    public void SanitizingHistoryNeverChangesWhatChromeReceivesOrWhichProfileOpens(string link, string saved, Core.Routing.HistoryEntryKind kind)
    {
        Assert.Equal(RoutingResult.Opened, Create(new FakeChooser(null)).Route(link));
        var withoutHistory = Assert.Single(starter.Started);
        starter.Started.Clear();

        var store = new HistoryStore(folder.File("history"), HistoryRetention.TwelveMonths, new DpapiProtector(), TimeProvider.System, () => new HistoryPolicy(Enabled: true, RemoveSensitiveData: true));
        Assert.Equal(RoutingResult.Opened, Create(new FakeChooser(null), history: store).Route(link));

        var withHistory = Assert.Single(starter.Started);
        Assert.Equal(withoutHistory.FileName, withHistory.FileName);
        Assert.Equal(withoutHistory.ArgumentList, withHistory.ArgumentList);
        Assert.Equal(link, withHistory.ArgumentList[^1]);
        Assert.Equal(@"--user-data-dir=C:\Local\Google\Chrome-Work", withHistory.ArgumentList[0]);
        var entry = Assert.Single(store.ReadAll());
        Assert.Equal(("Work", saved, kind), (entry.ProfileId, entry.Url, entry.Kind));
    }

    [Fact]
    public void AnUnsanitizableSafeLinkStillOpensButIsNotSaved()
    {
        const string link = "https://eur01.safelinks.protection.outlook.com/?data=05%7Cabc";
        var store = new HistoryStore(folder.File("history"), HistoryRetention.TwelveMonths, new DpapiProtector(), TimeProvider.System, () => new HistoryPolicy(Enabled: true, RemoveSensitiveData: true));
        var chooser = new FakeChooser("Personal");

        Assert.Equal(RoutingResult.Opened, Create(chooser, history: store).Route(link));
        Assert.Equal(1, chooser.Calls);
        Assert.Equal(link, Assert.Single(starter.Started).ArgumentList[^1]);
        Assert.Empty(store.ReadAll());
    }

    private sealed class RecordingHistory(Func<int> startedCount) : ILinkHistory
    {
        public List<(string ProfileId, string Url, int StartedBefore)> Records { get; } = [];

        public void Record(string profileId, string url) => Records.Add((profileId, url, startedCount()));
    }

    private sealed class FailingHistory : ILinkHistory
    {
        public void Record(string profileId, string url) => throw new IOException("disk full");
    }

    private sealed class EditingChooser(string configPath, string answer) : IProfileChooser
    {
        public ChooserDecision? Choose(Core.Configuration.RouterConfiguration configuration, Uri url)
        {
            File.AppendAllText(configPath, " ");
            return new ChooserDecision(answer, RememberHost: true);
        }
    }

    private ChromeLauncher CreateLauncher() => new(
        new StubLocator(@"C:\Chrome\chrome.exe"),
        new DataDirectoryResolver(@"C:\Local"),
        starter,
        _ => true,
        new AllowPolicy(),
        new ProfileIsolationGuard(_ => null));

    [Fact]
    public void ManagedPolicyIsReported()
    {
        var result = Create(new FakeChooser(null), policy: new DenyPolicy()).Route("https://work.example/");
        Assert.Equal(RoutingFailure.ManagedPolicy, result.Failure);
        Assert.Empty(starter.Started);
    }
}

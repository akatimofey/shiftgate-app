using System.Globalization;
using System.Text.RegularExpressions;
using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Routing;
using ChromeUrlRouter.Windows.Localization;
using ChromeUrlRouter.Windows.Routing;
using ChromeUrlRouter.Windows.Settings;

namespace ChromeUrlRouter.Windows.Tests;

public sealed class ChooserModelTests
{
    private static RouterConfiguration Config(int clients, bool archiveFirstClient = false)
    {
        var profiles = new List<string>
        {
            "{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"}",
            "{\"id\":\"Work\",\"name\":\"Work\",\"color\":\"#005C96\",\"dataDirectory\":\"Chrome-Work\"}",
        };
        for (int i = 0; i < clients; i++)
        {
            string id = "client-" + i.ToString("x32", CultureInfo.InvariantCulture);
            bool archived = archiveFirstClient && i == 0;
            profiles.Add($"{{\"id\":\"{id}\",\"name\":\"Client {i}\",\"color\":\"#123456\",\"archived\":{(archived ? "true" : "false")}}}");
        }

        return ConfigJson.Parse("{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[" + string.Join(',', profiles) + "]}");
    }

    private static ChooserModel Model(string url, RouterConfiguration? config = null)
    {
        Assert.True(UrlPolicy.TryParse(url, out var uri));
        return ChooserModel.Create(config ?? Config(2), uri);
    }

    [Fact]
    public void ActiveProfilesGetNumberKeysInOrder()
    {
        var model = Model("https://docs.example.com/", Config(2, archiveFirstClient: true));
        Assert.Equal(["Personal", "Work", "Client 1"], model.Items.Select(i => i.Name));
        Assert.Equal(["1", "2", "3"], model.Items.Select(i => i.Key));
        Assert.Equal("Client 1", model.ItemForKey(3)?.Name);
        Assert.Null(model.ItemForKey(4));
        Assert.Null(model.ItemForKey(0));
    }

    [Fact]
    public void OnlyNineProfilesGetKeys()
    {
        var model = Model("https://docs.example.com/", Config(10));
        Assert.Equal(12, model.Items.Count);
        Assert.Equal("9", model.Items[8].Key);
        Assert.Equal(string.Empty, model.Items[9].Key);
        Assert.Null(model.ItemForKey(10));
    }

    [Fact]
    public void AddressHidesQueryAndFragment()
    {
        var model = Model("https://Docs.Example.com:8443/reports/q3?token=secret#part");
        Assert.Equal("https://docs.example.com:8443/reports/q3", model.Address);
        Assert.True(model.HasHiddenQuery);
        Assert.DoesNotContain("secret", model.Address, StringComparison.Ordinal);
        Assert.False(Model("https://docs.example.com/plain").HasHiddenQuery);
    }

    [Theory]
    [InlineData("https://docs.example.com/", true)]
    [InlineData("https://eur01.safelinks.protection.outlook.com/?url=x", false)]
    [InlineData("https://xn--80ak6aa92e.com/", false)]
    [InlineData("https://127.0.0.1/", false)]
    [InlineData("https://[::1]/", false)]
    [InlineData("http://пример.рф/", true)]
    public void RememberIsOfferedOnlyForSafeDnsHosts(string url, bool expected)
    {
        Assert.Equal(expected, Model(url).CanRemember);
    }

    [Theory]
    [InlineData("teams.public.onecdn.static.microsoft", 28, "teams.publi…static.microsoft")]
    [InlineData("short.example", 28, "short.example")]
    [InlineData("a-very-long-subdomain-name.login.example.com", 20, "a-very-l…example.com")]
    [InlineData("x.a-really-long-registrable-name.example", 20, "…trable-name.example")]
    public void HostMiddleKeepsTheStartAndTheRealDomain(string host, int max, string expected)
    {
        string shortened = ChooserModel.HostMiddle(host, max);
        Assert.Equal(expected, shortened);
        Assert.True(shortened.Length <= Math.Max(max, host.Length));
    }

    [Fact]
    public void TeamsSafeLinksShowsAndPinsTheWrappedAddress()
    {
        var model = Model("https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?url=https%3A%2F%2Fgithub.example%2Forg%2Frepo&locale=en-us");
        Assert.True(model.Safety.IsSafeLinks);
        Assert.True(model.CanRemember);
        Assert.Equal("github.example", model.RememberHost);
        Assert.Equal("github.example", model.DisplayHost);
        Assert.Equal("https://github.example/org/repo", model.DestinationAddress);
        Assert.False(model.HasHiddenQuery);
    }

    [Fact]
    public void LookalikeInsideSafeLinksIsFlagged()
    {
        var model = Model("https://eur01.safelinks.protection.outlook.com/?url=https%3A%2F%2Fxn--80ak6aa92e.com%2Flogin&data=1");
        Assert.True(model.IsLookalike);
        Assert.False(model.CanRemember);
        Assert.Equal("xn--80ak6aa92e.com", model.DisplayHost);
    }
    [Theory]
    [InlineData("docs.example.com", 40, "docs.example.com")]
    [InlineData("eur01.safelinks.protection.outlook.com", 28, "…inks.protection.outlook.com")]
    [InlineData("login.example.com.evil.io", 12, "…com.evil.io")]
    public void HostTailKeepsTheEndOfTheDomain(string host, int max, string expected)
    {
        Assert.Equal(expected, ChooserModel.HostTail(host, max));
        Assert.True(ChooserModel.HostTail(host, max).Length <= Math.Max(max, host.Length));
    }

    [Fact]
    public void InitialsComeFromTheFirstLetter()
    {
        var config = ConfigJson.Parse("""
            {"schemaVersion":4,"defaultTarget":"Ask","rules":[],"profiles":[
              {"id":"Personal","name":"Personal","color":"#375C41"},
              {"id":"Work","name":"Work","color":"#005C96","dataDirectory":"Chrome-Work"},
              {"id":"client-0123456789abcdef0123456789abcdef","name":"клієнт","color":"#123456"}]}
            """);
        Assert.True(UrlPolicy.TryParse("https://x.example/", out var url));
        Assert.Equal("К", ChooserModel.Create(config, url).Items[2].Initial);
    }
}

public sealed class AppSettingsStoreTests : IDisposable
{
    private readonly TempFolder folder = new();

    public void Dispose() => folder.Dispose();

    [Fact]
    public void MissingFileMeansDefaults()
    {
        Assert.Equal(AppSettings.Default, new AppSettingsStore(folder.File("settings.json")).Load());
    }

    [Fact]
    public void RoundTripsAllValues()
    {
        var store = new AppSettingsStore(folder.File("settings.json"));
        var settings = new AppSettings(AppSettings.Ukrainian, AppSettings.Dark, AppSettings.Minimal, ShowNames: false);
        store.Save(settings);
        Assert.Equal(settings, store.Load());
        Assert.Empty(Directory.GetFiles(folder.Path, "*.tmp"));
    }

    [Fact]
    public void UpdatingLegacySettingsPreservesConsentAndFullLinkMode()
    {
        var store = new AppSettingsStore(folder.File("settings.json"));
        File.WriteAllText(store.SettingsPath, "{\"historyEnabled\":true}");

        var saved = store.Update(settings => settings with { Theme = AppSettings.Dark });

        Assert.Equal((true, false, AppSettings.Dark), (saved.HistoryEnabled, saved.RemoveSensitiveUrlData, saved.Theme));
        Assert.Equal(saved, store.Load());
    }

    [Fact]
    public void UpdatingUnreadableSettingsLeavesTheExistingFileUntouched()
    {
        var store = new AppSettingsStore(folder.File("settings.json"));
        const string invalid = "{\"historyEnabled\":true,";
        File.WriteAllText(store.SettingsPath, invalid);

        Assert.Throws<IOException>(() => store.Update(settings => settings with { Theme = AppSettings.Dark }));
        Assert.Equal(invalid, File.ReadAllText(store.SettingsPath));
        Assert.Empty(Directory.GetFiles(folder.Path, "*.tmp"));
    }

    [Fact]
    public void SettingsLockTimeoutLeavesThePersistedPolicyUntouched()
    {
        var store = new AppSettingsStore(folder.File("settings.json"));
        store.Save(AppSettings.Default with { HistoryEnabled = true });
        byte[] before = File.ReadAllBytes(store.SettingsPath);

        using var held = NamedLock.Acquire("Settings", store.SettingsPath, TimeSpan.FromSeconds(1));
        Exception? error = null;
        var writer = new Thread(() => error = Record.Exception(() =>
            new AppSettingsStore(store.SettingsPath).Update(settings => settings with { HistoryEnabled = false })));
        writer.Start();
        Assert.True(writer.Join(TimeSpan.FromSeconds(10)));

        Assert.IsType<LockTimeoutException>(error);
        Assert.Equal(before, File.ReadAllBytes(store.SettingsPath));
        Assert.True(store.Load().HistoryEnabled);
    }

    [Fact]
    public void UpdatingMissingSettingsCreatesTheFileWithDefaultsForUneditedFields()
    {
        var store = new AppSettingsStore(folder.File("settings.json"));
        var expected = AppSettings.Default with { Theme = AppSettings.Dark };

        Assert.Equal(expected, store.Update(settings => settings with { Theme = AppSettings.Dark }));
        Assert.Equal(expected, store.Load());
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"language\":5}")]
    public void UnreadableFileMeansDefaultsAndIsNotOverwritten(string content)
    {
        File.WriteAllText(folder.File("settings.json"), content);
        Assert.Equal(AppSettings.Default, new AppSettingsStore(folder.File("settings.json")).Load());
        Assert.Equal(content, File.ReadAllText(folder.File("settings.json")));
    }

    [Fact]
    public void LinkHistoryIsOffByDefaultWithTwelveMonths()
    {
        var settings = new AppSettingsStore(folder.File("settings.json")).Load();
        Assert.False(settings.HistoryEnabled);
        Assert.Equal(AppSettings.TwelveMonths, settings.HistoryRetention);
        Assert.Equal(ChromeUrlRouter.Windows.History.HistoryRetention.TwelveMonths, settings.Retention);
    }

    [Theory]
    [InlineData("{\"historyEnabled\":true,\"historyRetention\":\"profile\"}", true, AppSettings.UntilProfileRemoved)]
    [InlineData("{\"historyEnabled\":true,\"historyRetention\":\"forever\"}", true, AppSettings.TwelveMonths)]
    [InlineData("{\"historyEnabled\":\"yes\"}", false, AppSettings.TwelveMonths)]
    public void HistorySettingsAreReadStrictly(string json, bool enabled, string retention)
    {
        File.WriteAllText(folder.File("settings.json"), json);
        var settings = new AppSettingsStore(folder.File("settings.json")).Load();
        Assert.Equal((enabled, retention), (settings.HistoryEnabled, settings.HistoryRetention));
    }

    [Fact]
    public void SafeLinksNoteIsShownByDefaultAndCanBeTurnedOff()
    {
        var store = new AppSettingsStore(folder.File("settings.json"));
        Assert.True(store.Load().ShowSafeLinksNote);
        store.Save(AppSettings.Default with { ShowSafeLinksNote = false });
        Assert.False(store.Load().ShowSafeLinksNote);
        Assert.Contains("\"showSafeLinksNote\": false", File.ReadAllText(folder.File("settings.json")), StringComparison.Ordinal);
    }
    [Fact]
    public void HistorySettingsRoundTrip()
    {
        var store = new AppSettingsStore(folder.File("settings.json"));
        var settings = AppSettings.Default with { HistoryEnabled = true, HistoryRetention = AppSettings.UntilProfileRemoved };
        store.Save(settings);
        Assert.Equal(settings, store.Load());
    }

    [Fact]
    public void UnknownValuesFallBackPerField()
    {
        File.WriteAllText(folder.File("settings.json"), "{\"language\":\"de\",\"theme\":\"DARK\",\"chooserStyle\":\"tiny\",\"showNames\":false}");
        Assert.Equal(new AppSettings(AppSettings.System, AppSettings.Dark, AppSettings.Standard, ShowNames: false), new AppSettingsStore(folder.File("settings.json")).Load());
    }
}

public sealed class UiStringsTests
{
    [Theory]
    [InlineData(true, UiKey.ToastCopied)]
    [InlineData(false, UiKey.ToastCopyFailed)]
    public void ClipboardFeedbackReflectsTheNativeResult(bool copied, UiKey expected)
    {
        Assert.Equal(expected, UiStrings.HistoryCopyFeedback(copied));
    }

    [Fact]
    public void OpenAgainDistinguishesHistoryLockTimeoutFromChromeFailure()
    {
        var historyFeedback = UiStrings.HistoryOpenFailure(new LockTimeoutException());
        Assert.Equal(UiKey.FailHistoryAccess, historyFeedback);
        Assert.Contains("Link history", UiStrings.English[historyFeedback], StringComparison.Ordinal);
        Assert.Contains("історії посилань", UiStrings.Ukrainian[historyFeedback], StringComparison.Ordinal);
        Assert.Equal(UiKey.FailLaunchFailed, UiStrings.HistoryOpenFailure(new IOException()));
        Assert.Equal(UiKey.FailManagedPolicy, UiStrings.HistoryOpenFailure(new Chrome.ChromePolicyException()));
    }

    [Theory]
    [InlineData(UiKey.ClearAllConfirm)]
    [InlineData(UiKey.ClearProfileConfirm)]
    [InlineData(UiKey.TurnOffText)]
    public void UkrainianHistoryPromptsDescribeFilesThatCouldNotBeRead(UiKey key)
    {
        Assert.Contains("включно з файлами, які не вдалося прочитати", UiStrings.Ukrainian[key], StringComparison.Ordinal);
        Assert.Contains("{count}", UiStrings.Ukrainian[key], StringComparison.Ordinal);
        Assert.Contains("including unreadable files", UiStrings.English[key], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(UiKey.ClearAllConfirm)]
    [InlineData(UiKey.ClearProfileConfirm)]
    [InlineData(UiKey.TurnOffText)]
    public void UkrainianReadableLinkCountUsesNaturalWording(UiKey key)
    {
        Assert.Contains("Прочитаних посилань: {count}", UiStrings.Ukrainian[key], StringComparison.Ordinal);
        Assert.DoesNotContain("Читабельних", UiStrings.Ukrainian[key], StringComparison.Ordinal);
        Assert.Contains("Readable links: {count}", UiStrings.English[key], StringComparison.Ordinal);
    }

    public static TheoryData<bool, bool, int, int, int, bool, UiKey> SanitizeFeedbackCases => new()
    {
        { false, false, 0, 0, 0, false, UiKey.ToastSanitizeOff },
        { true, true, 0, 3, 0, true, UiKey.ToastSanitizeScanIncomplete },
        { true, true, 5, 3, 1, false, UiKey.ToastSanitizePartial },
        { true, true, 5, 0, 2, false, UiKey.ToastSanitizePartial },
        { true, true, 5, 3, 0, false, UiKey.ToastSanitizeDone },
        { true, false, 5, 0, 0, false, UiKey.ToastSanitizeFuture },
        { true, false, 0, 0, 0, false, UiKey.ToastSettingsSaved },
    };

    [Theory]
    [MemberData(nameof(SanitizeFeedbackCases))]
    public void SanitizationIsReportedAsCompleteOnlyWhenNoFileWasSkipped(
        bool removeSensitiveData, bool sanitizeExisting, int unsanitized, int processed, int skipped, bool incomplete, UiKey expected)
    {
        var report = new History.HistorySanitizeReport(processed, skipped) { ScanIncomplete = incomplete };
        Assert.Equal(expected, UiStrings.SanitizeFeedback(removeSensitiveData, sanitizeExisting, unsanitized, report));
    }

    [Theory]
    [InlineData(UiKey.ToastSanitizePartial)]
    [InlineData(UiKey.ToastSanitizeScanIncomplete)]
    [InlineData(UiKey.HistoryHealthUnprocessed)]
    public void IncompleteHistoryProcessingNamesTheRemainingRiskAndTheExistingRemedy(UiKey key)
    {
        Assert.Contains("full links", UiStrings.English[key], StringComparison.Ordinal);
        Assert.Contains("Clear history", UiStrings.English[key], StringComparison.Ordinal);
        Assert.Contains("повні посилання", UiStrings.Ukrainian[key], StringComparison.Ordinal);
        Assert.Contains("«Очистити історію»", UiStrings.Ukrainian[key], StringComparison.Ordinal);
        Assert.Equal("Clear history", UiStrings.English[UiKey.ClearAll]);
        Assert.Equal("Очистити історію", UiStrings.Ukrainian[UiKey.ClearAll]);
    }

    // PH3-1-UI-01: the 12-month retention applies to readable files only; damaged files stay until an explicit clear.
    [Fact]
    public void TwelveMonthFooterPromisesRetentionOnlyForReadableLinks()
    {
        Assert.StartsWith("Readable links kept for 12 months", UiStrings.English[UiKey.HistFooter12], StringComparison.Ordinal);
        Assert.StartsWith("Прочитані посилання зберігаються 12 місяців", UiStrings.Ukrainian[UiKey.HistFooter12], StringComparison.Ordinal);
        // Same term as the clear and turn-off dialogs.
        Assert.Contains("Readable links: {count}", UiStrings.English[UiKey.ClearAllConfirm], StringComparison.Ordinal);
        Assert.Contains("Прочитаних посилань: {count}", UiStrings.Ukrainian[UiKey.ClearAllConfirm], StringComparison.Ordinal);
    }

    public static TheoryData<string> Languages => new() { "en", "uk" };

    [Fact]
    public void BothLanguagesDefineEveryKey()
    {
        foreach (var key in Enum.GetValues<UiKey>())
        {
            Assert.True(UiStrings.English.ContainsKey(key), "en missing " + key);
            Assert.True(UiStrings.Ukrainian.ContainsKey(key), "uk missing " + key);
        }
    }

    [Fact]
    public void PlaceholdersMatchBetweenLanguages()
    {
        var placeholder = new Regex(@"\{[a-z]+\}", RegexOptions.CultureInvariant);
        foreach (var key in Enum.GetValues<UiKey>())
        {
            var en = placeholder.Matches(UiStrings.English[key]).Select(m => m.Value).Order();
            var uk = placeholder.Matches(UiStrings.Ukrainian[key]).Select(m => m.Value).Order();
            Assert.True(en.SequenceEqual(uk), "placeholders differ for " + key);
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void NoLongDashesInUiText(string language)
    {
        var table = language == "uk" ? UiStrings.Ukrainian : UiStrings.English;
        foreach (var (key, text) in table)
        {
            Assert.False(text.Contains('—', StringComparison.Ordinal) || text.Contains('–', StringComparison.Ordinal), language + " " + key);
        }
    }

    [Fact]
    public void FailureMessagesNeverHaveUrlPlaceholders()
    {
        // Failure messages may name a profile ({item}) or a shortcut ({name}); never a link, host or domain.
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "{item}", "{name}" };
        foreach (var table in new[] { UiStrings.English, UiStrings.Ukrainian })
        {
            foreach (var (key, text) in table.Where(e => e.Key.ToString().StartsWith("Fail", StringComparison.Ordinal)))
            {
                foreach (System.Text.RegularExpressions.Match placeholder in System.Text.RegularExpressions.Regex.Matches(text, @"\{[a-z]+\}"))
                {
                    Assert.True(allowed.Contains(placeholder.Value), key + " uses " + placeholder.Value);
                }
            }
        }
    }

    [Theory]
    [InlineData("en", "uk-UA", "en")]
    [InlineData("uk", "en-US", "uk")]
    [InlineData("system", "uk-UA", "uk")]
    [InlineData("system", "en-GB", "en")]
    [InlineData("system", "de-DE", "en")]
    public void LanguageResolution(string setting, string culture, string expected)
    {
        Assert.Equal(expected, UiStrings.ResolveLanguage(setting, CultureInfo.GetCultureInfo(culture)));
    }

    [Fact]
    public void PlaceholdersAreFilled()
    {
        Assert.Equal("Press 1-4 to choose · Esc to cancel", UiStrings.Get("en", UiKey.Footer, ("count", "4")));
        Assert.Equal("Натисніть 1-4 для вибору · Esc для скасування", UiStrings.Get("uk", UiKey.Footer, ("count", "4")));
    }
}

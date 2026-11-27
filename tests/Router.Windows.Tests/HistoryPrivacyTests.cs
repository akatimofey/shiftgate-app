using System.Text;
using ChromeUrlRouter.Core.Routing;
using ChromeUrlRouter.Windows.History;
using ChromeUrlRouter.Windows.Localization;
using ChromeUrlRouter.Windows.Settings;

namespace ChromeUrlRouter.Windows.Tests;

/// <summary>Link History "Remove sensitive URL data". Synthetic URLs only; every test uses its own temp folder.</summary>
public sealed class HistoryPrivacyTests : IDisposable
{
    private const string Client = "client-0123456789abcdef0123456789abcdef";
    private const string Removed = "client-00000000000000000000000000000001";
    private const string Secret = "https://login.example/callback?token=SECRET-12345#frag";
    private const string Outlook = "https://eur01.safelinks.protection.outlook.com/?url=https%3A%2F%2Fdocs.example.com%2Fa%3Ftoken%3DSECRET-OUTLOOK&data=05%7Cabc";
    private const string Teams = "https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?url=https%3A%2F%2Fgithub.example%2Forg%3Ftab%3DSECRET-TEAMS";

    private static readonly HistoryPolicy Full = new(Enabled: true, RemoveSensitiveData: false);
    private static readonly HistoryPolicy Sanitize = new(Enabled: true, RemoveSensitiveData: true);

    private readonly TempFolder folder = new();
    private readonly ManualTime time = new(new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero));
    private HistoryPolicy current = Full;

    public void Dispose() => folder.Dispose();

    private string HistoryDir => Path.Combine(folder.Path, HistoryStore.FolderName);

    private HistoryStore Store(HistoryRetention retention = HistoryRetention.UntilProfileRemoved, IDataProtector? protector = null, Func<HistoryPolicy>? policy = null) =>
        new(HistoryDir, retention, protector ?? new HistoryStoreTests.MarkerProtector(), time, policy ?? (() => current));

    /// <summary>Decrypted JSON of every history file (test protector), to look for what is really on disk.</summary>
    private string AllPlaintext()
    {
        var protector = new HistoryStoreTests.MarkerProtector();
        var text = new StringBuilder();
        foreach (string file in Directory.EnumerateFiles(HistoryDir, "*", SearchOption.AllDirectories))
        {
            try
            {
                text.Append(Encoding.UTF8.GetString(protector.Unprotect(File.ReadAllBytes(file))));
            }
            catch (CryptographicDataException)
            {
                text.Append(Encoding.UTF8.GetString(File.ReadAllBytes(file)));
            }
        }

        return text.ToString();
    }

    private void WriteRawFile(string profileId, string month, string json) =>
        WriteRawBytes(profileId, month, new HistoryStoreTests.MarkerProtector().Protect(Encoding.UTF8.GetBytes(json)));

    private void WriteRawBytes(string profileId, string month, byte[] bytes)
    {
        string dir = Path.Combine(HistoryDir, profileId);
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, month + ".dat"), bytes);
    }

    [Fact]
    public void HistoryOffWritesNothingEvenThroughAnExistingStore()
    {
        current = new HistoryPolicy(Enabled: false, RemoveSensitiveData: true);
        Store().Record("Personal", Secret);
        current = new HistoryPolicy(Enabled: false, RemoveSensitiveData: false);
        Store().Record("Personal", Secret);
        Assert.False(Directory.Exists(HistoryDir));
    }

    [Fact]
    public void FilterOffStoresTheLinkUnchanged()
    {
        var store = Store();
        store.Record("Personal", Secret);
        store.Record("Personal", Outlook);

        Assert.Equal(
            [new HistoryEntry("Personal", time.GetUtcNow(), Secret), new HistoryEntry("Personal", time.GetUtcNow(), Outlook)],
            store.ReadAll().OrderBy(e => e.Url, StringComparer.Ordinal).Reverse());
        Assert.DoesNotContain("\"k\"", AllPlaintext(), StringComparison.Ordinal);
    }

    [Fact]
    public void FilterOnStoresOnlyTheSanitizedLink()
    {
        current = Sanitize;
        var store = Store();
        store.Record(Client, Secret);
        store.Record(Client, "https://docs.example.com/plain");

        var entries = store.ReadAll().OrderBy(e => e.Url, StringComparer.Ordinal).ToArray();
        Assert.Equal(new HistoryEntry(Client, time.GetUtcNow(), "https://docs.example.com/plain", HistoryEntryKind.Full), entries[0]);
        Assert.Equal(new HistoryEntry(Client, time.GetUtcNow(), "https://login.example/callback", HistoryEntryKind.Sanitized), entries[1]);

        string plain = AllPlaintext();
        Assert.DoesNotContain("SECRET", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("frag", plain, StringComparison.Ordinal);
        Assert.Contains("\"k\":\"s\"", plain, StringComparison.Ordinal);
    }

    [Fact]
    public void SafeLinksBecomeMetadataWithoutWrapperOrWrappedAddress()
    {
        current = Sanitize;
        var store = Store();
        store.Record("Work", Outlook);
        store.Record("Work", Teams);
        store.Record("Work", "https://eur01.safelinks.protection.outlook.com/?url=javascript%3Aalert(1)");
        store.Record("Work", "https://eur01.safelinks.protection.outlook.com/?url=https%3A%2F%2Fnam02.safelinks.protection.outlook.com%2F%3Furl%3Dhttps%253A%252F%252Fa.example");

        var entries = store.ReadAll().OrderBy(e => e.Url, StringComparer.Ordinal).ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Equal(("docs.example.com", HistoryEntryKind.SafeLinkMetadata), (entries[0].Url, entries[0].Kind));
        Assert.Equal(("github.example", HistoryEntryKind.SafeLinkMetadata), (entries[1].Url, entries[1].Kind));

        // Nothing on disk can be opened: no wrapper, no wrapped address, no URL at all.
        string plain = AllPlaintext();
        Assert.DoesNotContain("SECRET", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("safelinks", plain, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("://", plain, StringComparison.Ordinal);
        Assert.All(entries, e => Assert.False(UrlPolicy.TryParse(e.Url, out _)));
    }

    [Fact]
    public void OldFilesWithoutKindReadAsFullLinks()
    {
        long t = time.GetUtcNow().ToUnixTimeMilliseconds();
        WriteRawFile("Personal", "2026-11", "{\"v\":1,\"profile\":\"Personal\",\"entries\":[{\"t\":" + t + ",\"u\":\"https://a.example/x?y=1\"}]}");

        var entry = Assert.Single(Store().ReadAll());
        Assert.Equal(new HistoryEntry("Personal", time.GetUtcNow(), "https://a.example/x?y=1", HistoryEntryKind.Full), entry);
    }

    [Fact]
    public void UnknownKindsAreNotShown()
    {
        long t = time.GetUtcNow().ToUnixTimeMilliseconds();
        WriteRawFile("Personal", "2026-11", "{\"v\":1,\"profile\":\"Personal\",\"entries\":[{\"t\":" + t + ",\"u\":\"https://a.example/\",\"k\":\"zz\"},{\"t\":" + t + ",\"u\":\"https://b.example/\",\"k\":\"s\"}]}");

        var entry = Assert.Single(Store().ReadAll());
        Assert.Equal(("https://b.example/", HistoryEntryKind.Sanitized), (entry.Url, entry.Kind));
    }

    [Fact]
    public void RealDpapiStillEncryptsSanitizedAndMetadataEntries()
    {
        current = Sanitize;
        var store = Store(protector: new DpapiProtector());
        store.Record(Client, Secret);
        store.Record(Client, Outlook);

        byte[] raw = File.ReadAllBytes(Path.Combine(HistoryDir, Client, "2026-11.dat"));
        foreach (string text in new[] { Encoding.UTF8.GetString(raw), Encoding.Unicode.GetString(raw) })
        {
            Assert.DoesNotContain("login.example", text, StringComparison.Ordinal);
            Assert.DoesNotContain("docs.example.com", text, StringComparison.Ordinal);
        }

        Assert.Equal(2, Store(protector: new DpapiProtector()).ReadAll().Count);
    }

    [Fact]
    public void FutureOnlyKeepsOldFullLinksAndSanitizesNewOnes()
    {
        Store().Record("Personal", Secret);
        var report = Store().ChangePrivacy(() => current = Sanitize, sanitizeExisting: false);
        Store().Record("Personal", "https://login.example/next?token=NEW#x");

        Assert.Equal(new HistorySanitizeReport(0, 0), report);
        var entries = Store().ReadAll();
        Assert.Contains(entries, e => e.Url == Secret && e.Kind == HistoryEntryKind.Full);
        Assert.Contains(entries, e => e.Url == "https://login.example/next" && e.Kind == HistoryEntryKind.Sanitized);
        Assert.Equal(1, Store().CountUnsanitized());
    }

    [Fact]
    public void RetroSanitizingCoversEveryProfileFolderAndKeepsTimestamps()
    {
        var store = Store();
        store.Record("Personal", Secret);
        time.Advance(TimeSpan.FromDays(40));
        store.Record(Client, "https://app.example/#/inbox/SECRET-SPA");
        store.Record(Removed, Outlook);
        store.Record(Removed, "https://docs.example.com/clean");
        var before = store.ReadAll();
        Assert.Equal(3, store.CountUnsanitized());

        var report = store.ChangePrivacy(() => current = Sanitize, sanitizeExisting: true);

        Assert.Equal(new HistorySanitizeReport(3, 0), report);
        var after = Store().ReadAll();
        static IEnumerable<(string, DateTimeOffset)> Stamps(IEnumerable<HistoryEntry> list) =>
            list.Select(e => (e.ProfileId, e.OpenedAt)).OrderBy(e => e.ProfileId, StringComparer.Ordinal).ThenBy(e => e.OpenedAt);
        Assert.Equal(Stamps(before), Stamps(after));
        (string, string, HistoryEntryKind)[] expected =
        [
            ("Personal", "https://login.example/callback", HistoryEntryKind.Sanitized),
            (Client, "https://app.example/", HistoryEntryKind.Sanitized),
            (Removed, "docs.example.com", HistoryEntryKind.SafeLinkMetadata),
            (Removed, "https://docs.example.com/clean", HistoryEntryKind.Full),
        ];
        Assert.Equal(
            expected.OrderBy(e => e.Item1, StringComparer.Ordinal).ThenBy(e => e.Item2, StringComparer.Ordinal),
            after.Select(e => (e.ProfileId, e.Url, e.Kind)).OrderBy(e => e.ProfileId, StringComparer.Ordinal).ThenBy(e => e.Url, StringComparer.Ordinal));
        Assert.Equal(0, Store().CountUnsanitized());
        Assert.DoesNotContain("SECRET", AllPlaintext(), StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(HistoryDir, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void RetroSanitizingDropsEntriesThatCannotBeSanitizedAndRemovesEmptyFiles()
    {
        long t = time.GetUtcNow().ToUnixTimeMilliseconds();
        WriteRawFile("Personal", "2026-11", "{\"v\":1,\"profile\":\"Personal\",\"entries\":[{\"t\":" + t + ",\"u\":\"https://eur01.safelinks.protection.outlook.com/?data=SECRET\"},{\"t\":" + t + ",\"u\":\"not a url SECRET\"}]}");

        var report = Store().ChangePrivacy(() => current = Sanitize, sanitizeExisting: true);

        Assert.Equal(new HistorySanitizeReport(1, 0), report);
        Assert.Empty(Store().ReadAll());
        Assert.False(Directory.Exists(Path.Combine(HistoryDir, "Personal")));
    }

    [Fact]
    public void InvalidHistoryRowsCannotSurfaceOrOverwriteValidData()
    {
        long t = time.GetUtcNow().ToUnixTimeMilliseconds();
        string entries = "[null,{\"t\":9223372036854775807,\"u\":\"https://overflow.example/\"},"
            + "{\"u\":\"https://missing-time.example/\"},"
            + "{\"t\":" + t + ",\"u\":\"javascript:alert(1)\"},"
            + "{\"t\":" + t + ",\"u\":\"host.example/path\",\"k\":\"m\"},"
            + "{\"t\":" + t + ",\"u\":\"https://private.example/?q=1\",\"k\":\"s\"},"
            + "{\"t\":" + t + ",\"u\":\"https://valid.example/\"}]";
        WriteRawFile("Personal", "2026-11", "{\"v\":1,\"profile\":\"Personal\",\"entries\":" + entries + "}");
        string file = Path.Combine(HistoryDir, "Personal", "2026-11.dat");
        byte[] before = File.ReadAllBytes(file);
        var store = Store();

        Assert.Equal("https://valid.example/", Assert.Single(store.ReadAll()).Url);
        var invalid = new HistoryEntry("Personal", time.GetUtcNow(), "javascript:alert(1)");
        Assert.False(store.TryUseSavedEntry(invalid, _ => throw new InvalidOperationException()));
        Assert.ThrowsAny<IOException>(() => store.Record("Personal", "https://next.example/"));
        Assert.Equal(new HistorySanitizeReport(0, 1), store.ChangePrivacy(() => current = Sanitize, sanitizeExisting: true));
        Assert.Equal(before, File.ReadAllBytes(file));
    }

    [Theory]
    [InlineData("{\"t\":\"not a number\",\"u\":\"https://invalid.example/\"}")]
    [InlineData("{\"t\":1795737600000,\"u\":\"https://invalid.example/\",\"k\":1}")]
    [InlineData("{\"t\":1795737600000,\"u\":{}}")]
    [InlineData("2")]
    public void InvalidRowTypesDoNotHideSiblingEntriesOrMoveTheFile(string malformedRow)
    {
        long t = time.GetUtcNow().ToUnixTimeMilliseconds();
        WriteRawFile("Personal", "2026-11", "{\"v\":1,\"profile\":\"Personal\",\"entries\":[" + malformedRow
            + ",{\"t\":" + t + ",\"u\":\"https://valid.example/\"}]}");
        string file = Path.Combine(HistoryDir, "Personal", "2026-11.dat");
        byte[] original = File.ReadAllBytes(file);
        var store = Store();

        Assert.Equal("https://valid.example/", Assert.Single(store.ReadAll()).Url);
        Assert.Equal(HistoryReadFailure.InvalidEntry,
            Assert.Throws<HistoryReadException>(() => store.Record("Personal", "https://next.example/")).Failure);
        Assert.Equal(original, File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(file)!));
    }

    private Dictionary<string, byte[]> SnapshotHistoryFiles() =>
        Directory.EnumerateFiles(HistoryDir, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);

    private static void AssertSameFiles(Dictionary<string, byte[]> expected, Dictionary<string, byte[]> actual)
    {
        Assert.Equal(expected.Keys.Order(StringComparer.OrdinalIgnoreCase), actual.Keys.Order(StringComparer.OrdinalIgnoreCase));
        Assert.All(expected, pair => Assert.Equal(pair.Value, actual[pair.Key]));
    }

    private string ValidDocument(string profileId, params string[] urls) =>
        "{\"v\":1,\"profile\":\"" + profileId + "\",\"entries\":["
        + string.Join(",", urls.Select(u => "{\"t\":" + time.GetUtcNow().ToUnixTimeMilliseconds() + ",\"u\":\"" + u + "\"}")) + "]}";

    private string DocumentWithInvalidRow(string profileId, string validUrl) =>
        "{\"v\":1,\"profile\":\"" + profileId + "\",\"entries\":[null,{\"t\":" + time.GetUtcNow().ToUnixTimeMilliseconds()
        + ",\"u\":\"" + validUrl + "\"}]}";

    private sealed class CountingProtector : IDataProtector
    {
        private readonly HistoryStoreTests.MarkerProtector inner = new();

        public int Unprotects { get; set; }

        public byte[] Protect(byte[] plaintext) => inner.Protect(plaintext);

        public byte[] Unprotect(byte[] protectedData)
        {
            Unprotects++;
            return inner.Unprotect(protectedData);
        }
    }

    private void AssertSinglePassMatchesSeparateReads(int expectedDecrypts)
    {
        var protector = new CountingProtector();
        var store = Store(HistoryRetention.TwelveMonths, protector);
        var entries = store.ReadAll();
        var health = store.CheckHealth();
        var before = SnapshotHistoryFiles();
        protector.Unprotects = 0;

        var snapshot = store.ReadAllWithHealth();

        Assert.Equal(expectedDecrypts, protector.Unprotects);
        Assert.Equal(entries, snapshot.Entries);
        Assert.Equal(health.UnprocessedFiles, snapshot.Health.UnprocessedFiles);
        Assert.Equal(health.RecordingBlockedProfiles, snapshot.Health.RecordingBlockedProfiles);
        AssertSameFiles(before, SnapshotHistoryFiles());
    }

    [Fact]
    public void SinglePassReadMatchesSeparateReadsAndDecryptsEachFileOnce()
    {
        WriteRawFile("Personal", "2026-11", ValidDocument("Personal", Secret, "https://docs.example.com/"));
        WriteRawFile("Personal", "2026-10", ValidDocument("Personal", "https://october.example/"));
        WriteRawFile(Client, "2026-11", ValidDocument(Client, "https://client.example/"));

        AssertSinglePassMatchesSeparateReads(expectedDecrypts: 3);
        Assert.Same(HistoryHealth.Clean, Store().ReadAllWithHealth().Health);
    }

    [Fact]
    public void SinglePassReadKeepsEveryDiagnosticCategory()
    {
        WriteRawFile("Personal", "2026-11", DocumentWithInvalidRow("Personal", "https://valid.example/"));
        WriteRawFile("Personal", "2026-10", "{\"v\":2,\"profile\":\"Personal\",\"entries\":[]}");
        WriteRawBytes(Client, "2026-11", [1, 2, 3, 4]);
        File.WriteAllBytes(Path.Combine(HistoryDir, Client, "2026-09.dat.unreadable-1764000000000"), [5, 6]);
        WriteRawFile(Client, "2026-08", ValidDocument(Client, "https://docs.example.com/"));

        // Four month files are read once each; the set-aside copy is counted by name, never decrypted.
        AssertSinglePassMatchesSeparateReads(expectedDecrypts: 4);
        var snapshot = Store(HistoryRetention.TwelveMonths).ReadAllWithHealth();
        Assert.Equal(4, snapshot.Health.UnprocessedFiles);
        Assert.Equal(["Personal"], snapshot.Health.RecordingBlockedProfiles);
        Assert.Equal(["https://docs.example.com/", "https://valid.example/"], snapshot.Entries.Select(e => e.Url).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void SinglePassReadOfEmptyHistoryIsClean()
    {
        var snapshot = Store().ReadAllWithHealth();
        Assert.Empty(snapshot.Entries);
        Assert.Same(HistoryHealth.Clean, snapshot.Health);
    }

    [Fact]
    public void HealthIsCleanForReadableHistory()
    {
        var store = Store();
        Assert.False(store.CheckHealth().HasIssues);
        store.Record("Personal", Secret);
        store.Record(Client, "https://docs.example.com/");

        Assert.Same(HistoryHealth.Clean, store.CheckHealth());
    }

    [Fact]
    public void HealthReportsEveryFileTheAutomaticProcessingLeavesAloneWithoutChangingThem()
    {
        WriteRawFile("Personal", "2026-11", DocumentWithInvalidRow("Personal", "https://valid.example/"));
        WriteRawFile("Personal", "2026-10", "{\"v\":2,\"profile\":\"Personal\",\"entries\":[]}");
        WriteRawBytes(Client, "2026-11", [1, 2, 3, 4]);
        File.WriteAllBytes(Path.Combine(HistoryDir, Client, "2026-09.dat.unreadable-1764000000000"), [5, 6]);
        WriteRawFile(Client, "2026-08", ValidDocument(Client, "https://docs.example.com/"));
        var before = SnapshotHistoryFiles();
        var store = Store(HistoryRetention.TwelveMonths);

        var health = store.CheckHealth();

        // Invalid row, unsupported version, damaged encryption, set-aside copy; the readable August file is fine.
        Assert.Equal(4, health.UnprocessedFiles);
        // Only the current month file with data that Record must not rewrite blocks recording. A damaged current month
        // file does not: Record sets it aside and starts a new one.
        Assert.Equal(["Personal"], health.RecordingBlockedProfiles);
        AssertSameFiles(before, SnapshotHistoryFiles());
    }

    [Fact]
    public void HealthAgreesWithRecordingForAnUnsupportedCurrentMonth()
    {
        WriteRawFile("Personal", "2026-11", "{\"v\":2,\"profile\":\"Personal\",\"entries\":[{\"future\":true}]}");
        var store = Store();
        var before = SnapshotHistoryFiles();

        Assert.Equal(["Personal"], store.CheckHealth().RecordingBlockedProfiles);
        Assert.ThrowsAny<IOException>(() => store.Record("Personal", "https://next.example/"));
        AssertSameFiles(before, SnapshotHistoryFiles());
    }

    [Fact]
    public void ExplicitClearOfTheProfileRemovesWhatHealthReportsAndRecordingResumes()
    {
        WriteRawFile("Personal", "2026-11", DocumentWithInvalidRow("Personal", "https://valid.example/"));
        WriteRawFile(Client, "2026-11", ValidDocument(Client, "https://docs.example.com/"));
        var store = Store();
        Assert.Equal(["Personal"], store.CheckHealth().RecordingBlockedProfiles);

        store.DeleteProfile("Personal");
        store.Record("Personal", "https://next.example/");

        Assert.Same(HistoryHealth.Clean, store.CheckHealth());
        Assert.Equal(["https://next.example/", "https://docs.example.com/"], store.ReadAll().Select(e => e.Url).Order(StringComparer.Ordinal).Reverse());
    }

    [Fact]
    public void RetroSanitizationReportsPartialSuccessAndLeavesSkippedFilesForExplicitClear()
    {
        WriteRawFile("Personal", "2026-11", ValidDocument("Personal", Secret));
        WriteRawFile(Client, "2026-11", DocumentWithInvalidRow(Client, Secret));
        string setAside = Path.Combine(HistoryDir, Client, "2026-10.dat.unreadable-1764000000000");
        File.WriteAllBytes(setAside, new HistoryStoreTests.MarkerProtector().Protect(Encoding.UTF8.GetBytes(ValidDocument(Client, Secret))));
        string skippedFile = Path.Combine(HistoryDir, Client, "2026-11.dat");
        byte[] skippedBefore = File.ReadAllBytes(skippedFile), setAsideBefore = File.ReadAllBytes(setAside);
        var store = Store();
        int unsanitized = store.CountUnsanitized();

        var report = store.ChangePrivacy(() => current = Sanitize, sanitizeExisting: true);

        // The policy is saved for new links even though two files were skipped.
        Assert.Equal(Sanitize, current);
        Assert.Equal(new HistorySanitizeReport(1, 2), report);
        Assert.Equal(UiKey.ToastSanitizePartial, UiStrings.SanitizeFeedback(true, sanitizeExisting: true, unsanitized, report));
        Assert.All(store.ReadAll().Where(e => e.ProfileId == "Personal"), e => Assert.Equal(HistoryEntryKind.Sanitized, e.Kind));
        Assert.Equal(skippedBefore, File.ReadAllBytes(skippedFile));
        Assert.Equal(setAsideBefore, File.ReadAllBytes(setAside));
        Assert.Contains("SECRET", AllPlaintext(), StringComparison.Ordinal);

        // The existing explicit Clear removes the skipped files within its ownership rules.
        store.Clear();
        Assert.DoesNotContain("SECRET", AllPlaintext(), StringComparison.Ordinal);
        Assert.Same(HistoryHealth.Clean, store.CheckHealth());
    }

    [Fact]
    public void RetroSanitizationThatProcessesNoFileIsNeverReportedAsComplete()
    {
        WriteRawBytes("Personal", "2026-11", [1, 2, 3, 4]);
        WriteRawFile(Client, "2026-10", "{\"v\":2,\"profile\":\"" + Client + "\",\"entries\":[]}");
        var before = SnapshotHistoryFiles();
        var store = Store();

        var report = store.ChangePrivacy(() => current = Sanitize, sanitizeExisting: true);

        Assert.Equal(Sanitize, current);
        Assert.Equal(new HistorySanitizeReport(0, 2), report);
        Assert.Equal(UiKey.ToastSanitizePartial, UiStrings.SanitizeFeedback(true, sanitizeExisting: true, 0, report));
        AssertSameFiles(before, SnapshotHistoryFiles());
    }

    [Fact]
    public void UnsupportedHistoryRemainsInPlaceWhenRecording()
    {
        WriteRawFile("Personal", "2026-11", "{\"v\":2,\"profile\":\"Personal\",\"entries\":[{\"future\":true}]}");
        string file = Path.Combine(HistoryDir, "Personal", "2026-11.dat");
        byte[] before = File.ReadAllBytes(file);
        var store = Store();

        Assert.Empty(store.ReadAll());
        Assert.ThrowsAny<IOException>(() => store.Record("Personal", "https://next.example/"));
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(file)!));
    }

    [Fact]
    public void ExpirationDoesNotDeleteUnvalidatedDocuments()
    {
        WriteRawBytes("Personal", "2026-10", [1, 2, 3, 4]);
        WriteRawFile(Client, "2026-10", "{\"v\":2,\"profile\":\"" + Client + "\",\"entries\":[]}");
        string corrupt = Path.Combine(HistoryDir, "Personal", "2026-10.dat");
        string unsupported = Path.Combine(HistoryDir, Client, "2026-10.dat");
        byte[] before = File.ReadAllBytes(unsupported);
        time.Advance(TimeSpan.FromDays(400));

        Store(HistoryRetention.TwelveMonths).Prune();

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(corrupt));
        Assert.Equal(before, File.ReadAllBytes(unsupported));
    }

    [Fact]
    public void EntryCountUsesTheExistingWriterLimit()
    {
        long t = time.GetUtcNow().ToUnixTimeMilliseconds();
        string entry = "{\"t\":" + t + ",\"u\":\"https://limit.example/\"}";
        string exactEntries = string.Join(",", Enumerable.Repeat(entry, HistoryStore.MaxEntriesPerMonth));
        string Document(string entries) => "{\"v\":1,\"profile\":\"Personal\",\"entries\":[" + entries + "]}";
        var store = Store();

        WriteRawFile("Personal", "2026-11", Document(exactEntries));
        Assert.Equal(HistoryStore.MaxEntriesPerMonth, store.Count("Personal"));

        WriteRawFile("Personal", "2026-11", Document(exactEntries + "," + entry));
        string file = Path.Combine(HistoryDir, "Personal", "2026-11.dat");
        byte[] before = File.ReadAllBytes(file);
        Assert.Empty(store.ReadAll());
        Assert.ThrowsAny<IOException>(() => store.Record("Personal", "https://next.example/"));
        Assert.Equal(before, File.ReadAllBytes(file));
    }

    private sealed class ReportedLengthStream(byte[] bytes, long reportedLength) : MemoryStream(bytes)
    {
        public override long Length => reportedLength;
    }

    [Fact]
    public void SnapshotReadRejectsImpossibleSizeBeforeReadingOrAllocating()
    {
        using var input = new ReportedLengthStream([1], (long)Array.MaxLength + 1);
        var error = Assert.Throws<HistoryReadException>(() => HistoryDocumentReader.ReadCiphertext(input));
        Assert.Equal(HistoryReadFailure.Oversized, error.Failure);
        Assert.Equal(0, input.Position);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void SnapshotSizeMismatchIsAnIoFailure(int reportedLength)
    {
        using var input = new ReportedLengthStream([1, 2], reportedLength);
        var error = Record.Exception(() => HistoryDocumentReader.ReadCiphertext(input));
        Assert.IsAssignableFrom<IOException>(error);
        Assert.IsNotType<HistoryReadException>(error);
    }

    [Fact]
    public void CorruptFilesAreLeftUnchangedAndCounted()
    {
        Store().Record("Personal", Secret);
        byte[] damaged = [1, 2, 3, 4];
        WriteRawBytes(Client, "2026-10", damaged);

        var report = Store().ChangePrivacy(() => current = Sanitize, sanitizeExisting: true);

        Assert.Equal(new HistorySanitizeReport(1, 1), report);
        Assert.Equal(damaged, File.ReadAllBytes(Path.Combine(HistoryDir, Client, "2026-10.dat")));
        Assert.Equal(HistoryEntryKind.Sanitized, Assert.Single(Store().ReadAll()).Kind);
    }

    [Fact]
    public void AWriteFailureKeepsThePreviousFileAndIsCounted()
    {
        Store().Record("Personal", Secret);
        Store().Record(Client, Secret);
        string clientFile = Path.Combine(HistoryDir, Client, "2026-11.dat");
        byte[] original = File.ReadAllBytes(clientFile);
        var failing = new FailingProtector { FailFor = Client };

        var report = Store(protector: failing).ChangePrivacy(() => current = Sanitize, sanitizeExisting: true);

        Assert.Equal(new HistorySanitizeReport(1, 1), report);
        Assert.Equal(original, File.ReadAllBytes(clientFile));
        Assert.Empty(Directory.EnumerateFiles(HistoryDir, "*.tmp", SearchOption.AllDirectories));
        Assert.Equal(1, Store().CountUnsanitized());
    }

    [Fact]
    public void AFailedSettingsSaveChangesNothing()
    {
        Store().Record("Personal", Secret);
        Assert.Throws<IOException>(() => Store().ChangePrivacy(() => throw new IOException("disk full"), sanitizeExisting: true));
        Assert.Equal(Secret, Assert.Single(Store().ReadAll()).Url);
    }

    [Fact]
    public void ExplicitClearCanDeleteUnreadableOwnedHistoryAndPreservesUnrelatedFiles()
    {
        var profile = Directory.CreateDirectory(Path.Combine(HistoryDir, Client)).FullName;
        // Not a profile ID (named IDs are letters and digits only), so not owned by the history.
        var unknown = Directory.CreateDirectory(Path.Combine(HistoryDir, "unrelated-files")).FullName;
        var nested = Directory.CreateDirectory(Path.Combine(profile, "nested")).FullName;
        string[] owned = ["2026-11.dat", "2026-10.dat.unreadable-123", "2026-09.dat.000000000000000000000000000000ff.tmp"];
        foreach (string name in owned)
        {
            File.WriteAllText(Path.Combine(profile, name), "synthetic unreadable content");
        }

        string[] unrelated = [Path.Combine(profile, "notes.txt"), Path.Combine(profile, "2026-10.dat.unreadable-not-a-timestamp"),
            Path.Combine(unknown, "2026-10.dat"), Path.Combine(nested, "2026-10.dat")];
        foreach (string file in unrelated)
        {
            File.WriteAllText(file, "synthetic unrelated content");
        }

        var history = Store();
        Assert.Empty(history.ReadAll());
        Assert.Equal(Client, Assert.Single(history.ProfilesWithArtifacts()));
        history.Clear();

        Assert.Empty(history.ProfilesWithArtifacts());
        Assert.All(owned, name => Assert.False(File.Exists(Path.Combine(profile, name))));
        Assert.All(unrelated, file => Assert.True(File.Exists(file)));
    }

    [Fact]
    public void ExplicitClearLeavesAJunctionAndItsTargetUntouched()
    {
        string target = Directory.CreateDirectory(folder.File("outside-history")).FullName;
        string outside = Path.Combine(target, "2026-11.dat");
        File.WriteAllText(outside, "synthetic unrelated content");
        Directory.CreateDirectory(HistoryDir);
        string junction = Path.Combine(HistoryDir, Client);
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        foreach (string argument in new[] { "/d", "/c", "mklink", "/J", junction, target })
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            var result = ChromeUrlRouter.Testing.ProcessTestRunner.Run(start, TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
            Assert.Equal(0, result.Code);
            var history = Store();
            Assert.Empty(history.ProfilesWithArtifacts());
            history.Clear();
            Assert.True(Directory.Exists(junction));
            Assert.Equal("synthetic unrelated content", File.ReadAllText(outside));
        }
        finally
        {
            if (Directory.Exists(junction))
            {
                Directory.Delete(junction);
            }
        }
    }

    [Fact]
    public void SavedEntryHandoffRejectsStaleAndMetadataEntriesAndHoldsTheWriterLock()
    {
        var history = Store();
        history.Record("Personal", Secret);
        history.Record(Client, Outlook);
        var full = Assert.Single(history.ReadAll(), entry => entry.ProfileId == "Personal");
        Store().ChangePrivacy(() => current = Sanitize, sanitizeExisting: true);
        var currentEntry = Assert.Single(history.ReadAll(), entry => entry.Kind == HistoryEntryKind.Sanitized);
        var metadata = Assert.Single(history.ReadAll(), entry => entry.Kind == HistoryEntryKind.SafeLinkMetadata);

        var handedOff = new List<string>();
        Assert.False(history.TryUseSavedEntry(full, handedOff.Add));
        Assert.False(history.TryUseSavedEntry(metadata, handedOff.Add));
        bool available = true;
        Assert.True(history.TryUseSavedEntry(currentEntry, url =>
        {
            var probe = new Thread(() =>
            {
                using var mutex = new Mutex(false, NamedLock.Name(HistoryStore.LockScope, HistoryDir));
                available = mutex.WaitOne(TimeSpan.Zero);
                if (available)
                {
                    mutex.ReleaseMutex();
                }
            });
            probe.Start();
            Assert.True(probe.Join(TimeSpan.FromSeconds(5)));
            handedOff.Add(url);
        }));
        Assert.False(available);
        Assert.Equal(currentEntry.Url, Assert.Single(handedOff));
    }

    [Fact]
    public void FailedSanitizationScanReportsTheAlreadyCommittedPolicy()
    {
        var settings = new AppSettingsStore(folder.File(AppSettingsStore.FileName));
        settings.Save(AppSettings.Default with { HistoryEnabled = true, RemoveSensitiveUrlData = false });
        File.WriteAllText(HistoryDir, "synthetic path obstruction");

        var result = Store().ChangePrivacy(
            () => settings.Update(current => current with { RemoveSensitiveUrlData = true }), sanitizeExisting: true);

        Assert.True(settings.Load().RemoveSensitiveUrlData);
        Assert.True(result.ScanIncomplete);
        Assert.True(File.Exists(HistoryDir));
    }

    [Fact]
    public void RetentionStillAppliesAfterSanitizing()
    {
        var store = Store(HistoryRetention.TwelveMonths);
        store.Record("Personal", "https://old.example/a?x=1");
        time.Advance(TimeSpan.FromDays(200));
        store.Record("Personal", "https://middle.example/a?x=1");
        store.ChangePrivacy(() => current = Sanitize, sanitizeExisting: true);

        time.Advance(TimeSpan.FromDays(200));
        store.Prune();
        var entry = Assert.Single(Store(HistoryRetention.TwelveMonths).ReadAll());
        Assert.Equal(("https://middle.example/a", HistoryEntryKind.Sanitized), (entry.Url, entry.Kind));
    }

    [Fact]
    public void StaleHistoryStoreUsesThePersistedRetentionInBothDirections()
    {
        var settings = new AppSettingsStore(folder.File(AppSettingsStore.FileName));
        settings.Save(AppSettings.Default with { HistoryEnabled = true });
        var marker = new HistoryStoreTests.MarkerProtector();
        var stale = new HistoryStore(HistoryDir, HistoryRetention.TwelveMonths, marker, time,
            () => settings.Load().HistoryPolicy, settings.LoadCurrentRetention, profileExists: null);
        var editor = new HistoryStore(HistoryDir, HistoryRetention.TwelveMonths, marker, time,
            () => settings.Load().HistoryPolicy, settings.LoadCurrentRetention, profileExists: null);
        stale.Record("Personal", Secret);
        time.Advance(TimeSpan.FromDays(400));

        Assert.True(editor.ChangeRetention(() => settings.Update(current => current with { HistoryRetention = AppSettings.UntilProfileRemoved })));
        stale.Record("Personal", "https://next.example/link");
        stale.Prune();
        Assert.Equal(2, editor.ReadAll().Count);

        Assert.True(editor.ChangeRetention(() => settings.Update(current => current with { HistoryRetention = AppSettings.TwelveMonths })));
        Assert.Single(stale.ReadAll());
    }

    [Fact]
    public void UnreadableRetentionAndFailedSaveDoNotPrune()
    {
        var settings = new AppSettingsStore(folder.File(AppSettingsStore.FileName));
        settings.Save(AppSettings.Default with { HistoryEnabled = true, HistoryRetention = AppSettings.UntilProfileRemoved });
        var history = new HistoryStore(HistoryDir, HistoryRetention.TwelveMonths, new HistoryStoreTests.MarkerProtector(), time,
            () => settings.Load().HistoryPolicy, settings.LoadCurrentRetention, profileExists: null);
        history.Record("Personal", Secret);
        time.Advance(TimeSpan.FromDays(400));
        string file = Assert.Single(Directory.GetFiles(HistoryDir, "*.dat", SearchOption.AllDirectories));
        byte[] before = File.ReadAllBytes(file);

        Assert.Throws<IOException>(() => history.ChangeRetention(() => throw new IOException("Synthetic save failure.")));
        Assert.Equal(HistoryRetention.UntilProfileRemoved, settings.LoadCurrentRetention());
        File.WriteAllText(settings.SettingsPath, "{");
        Assert.Throws<IOException>(history.Prune);
        Assert.Equal(before, File.ReadAllBytes(file));
    }

    [Theory]
    [InlineData(HistoryRetention.UntilProfileRemoved, false, false)]
    [InlineData(HistoryRetention.TwelveMonths, false, true)]
    [InlineData(HistoryRetention.TwelveMonths, true, false)]
    public void ProfileRemovalRespectsCurrentPolicyAndPreventsStaleRecording(HistoryRetention retention, bool explicitDelete, bool kept)
    {
        bool registered = true;
        var marker = new HistoryStoreTests.MarkerProtector();
        var writer = new HistoryStore(HistoryDir, HistoryRetention.UntilProfileRemoved, marker, time,
            () => Full, () => retention, _ => registered);
        var remover = new HistoryStore(HistoryDir, HistoryRetention.UntilProfileRemoved, marker, time,
            () => Full, () => retention, _ => registered);
        writer.Record(Client, Secret);

        // A still-registered profile must not be swept by the removal-only API.
        remover.DeleteProfileAfterRemoval(Client, explicitlySelected: true);
        Assert.Single(remover.ReadAll());
        registered = false;
        remover.DeleteProfileAfterRemoval(Client, explicitDelete);
        writer.Record(Client, "https://next.example/link");

        Assert.Equal(kept ? 1 : 0, remover.ReadAll().Count);
    }

    [Fact]
    public void ARouterWithStaleSettingsCannotAddAFullLinkAfterSanitizing()
    {
        var settingsStore = new AppSettingsStore(folder.File(AppSettingsStore.FileName));
        settingsStore.Save(AppSettings.Default with { HistoryEnabled = true, RemoveSensitiveUrlData = false });
        Func<HistoryPolicy> fromFile = () => settingsStore.Load().HistoryPolicy;

        // A router process started (and created its store) while full links were allowed.
        var staleRouter = Store(policy: fromFile);
        staleRouter.Record("Personal", Secret);

        var settingsWindow = Store(policy: fromFile);
        settingsWindow.ChangePrivacy(() => settingsStore.Save(settingsStore.Load() with { RemoveSensitiveUrlData = true }), sanitizeExisting: true);

        staleRouter.Record("Personal", "https://login.example/again?token=SECRET-LATE");
        Assert.All(Store().ReadAll(), e => Assert.Equal(HistoryEntryKind.Sanitized, e.Kind));
        Assert.DoesNotContain("SECRET", AllPlaintext(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, true, 1)]
    public void AStaleSettingsWindowCannotUndoRecordingPrivacy(bool enabled, bool sanitize, int expectedEntries)
    {
        string path = folder.File(AppSettingsStore.FileName);
        var privacyWindow = new AppSettingsStore(path);
        var appearanceWindow = new AppSettingsStore(path);
        privacyWindow.Save(AppSettings.Default with { HistoryEnabled = true, RemoveSensitiveUrlData = false });
        var stale = appearanceWindow.Load();
        var history = Store(policy: () => privacyWindow.Load().HistoryPolicy);

        history.ChangePrivacy(() => privacyWindow.Update(settings => settings with
        {
            HistoryEnabled = enabled,
            RemoveSensitiveUrlData = sanitize,
        }), sanitizeExisting: false);
        var saved = appearanceWindow.Update(settings => settings with { ShowNames = !stale.ShowNames });
        history.Record("Personal", Secret);

        Assert.Equal((enabled, sanitize, false), (saved.HistoryEnabled, saved.RemoveSensitiveUrlData, saved.ShowNames));
        Assert.Equal(saved, privacyWindow.Load());
        var entries = history.ReadAll();
        Assert.Equal(expectedEntries, entries.Count);
        Assert.All(entries, entry => Assert.Equal(HistoryEntryKind.Sanitized, entry.Kind));
    }

    [Fact]
    public async Task DisableAndDeleteKeepsWritersOutUntilConsentAndDeletionComplete()
    {
        var settingsStore = new AppSettingsStore(folder.File(AppSettingsStore.FileName));
        settingsStore.Save(AppSettings.Default with { HistoryEnabled = true });
        var history = Store(policy: () => settingsStore.Load().HistoryPolicy);
        var writer = Store(policy: () => settingsStore.Load().HistoryPolicy);
        history.Record("Personal", Secret);
        string savedFile = Assert.Single(Directory.GetFiles(HistoryDir, "*.dat", SearchOption.AllDirectories));

        var saving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resumeSave = new ManualResetEventSlim();
        TimeSpan timeout = TimeSpan.FromSeconds(10);
        var cancellation = TestContext.Current.CancellationToken;
        var change = Task.Run(() => history.ChangeRecording(() =>
        {
            saving.SetResult();
            if (!resumeSave.Wait(timeout, cancellation))
            {
                throw new TimeoutException();
            }

            settingsStore.Update(settings => settings with { HistoryEnabled = false });
        }, deleteExisting: true), cancellation);

        Task recording = Task.CompletedTask;
        try
        {
            await saving.Task.WaitAsync(timeout, cancellation);
            Assert.True(settingsStore.Load().HistoryEnabled);
            Assert.True(File.Exists(savedFile));
            // Verify the real writer mutex before allowing the save to finish.
            using (var mutex = new Mutex(false, NamedLock.Name(HistoryStore.LockScope, HistoryDir)))
            {
                bool acquired = mutex.WaitOne(TimeSpan.Zero);
                if (acquired)
                {
                    mutex.ReleaseMutex();
                }

                Assert.False(acquired);
            }

            recording = Task.Run(() =>
            {
                writerStarted.SetResult();
                writer.Record("Personal", "https://next.example/link");
            }, cancellation);
            await writerStarted.Task.WaitAsync(timeout, cancellation);
        }
        finally
        {
            resumeSave.Set();
            await Task.WhenAll(change, recording).WaitAsync(timeout, cancellation);
        }

        Assert.True(await change);
        Assert.False(settingsStore.Load().HistoryEnabled);
        Assert.Empty(history.ReadAll());
        Assert.False(File.Exists(savedFile));
    }

    [Fact]
    public void DisableAndKeepPreservesSavedEntriesAndStopsRecording()
    {
        var settingsStore = new AppSettingsStore(folder.File(AppSettingsStore.FileName));
        settingsStore.Save(AppSettings.Default with { HistoryEnabled = true, RemoveSensitiveUrlData = false });
        var history = Store(policy: () => settingsStore.Load().HistoryPolicy);
        history.Record("Personal", Secret);

        Assert.True(history.ChangeRecording(() => settingsStore.Update(settings => settings with { HistoryEnabled = false }), deleteExisting: false));
        history.Record("Personal", "https://next.example/link");

        Assert.False(settingsStore.Load().HistoryEnabled);
        Assert.Equal(Secret, Assert.Single(history.ReadAll()).Url);
    }

    [Fact]
    public void FailedDisableSaveLeavesHistoryBytesUntouched()
    {
        var settingsStore = new AppSettingsStore(folder.File(AppSettingsStore.FileName));
        settingsStore.Save(AppSettings.Default with { HistoryEnabled = true });
        var history = Store(policy: () => settingsStore.Load().HistoryPolicy);
        history.Record("Personal", Secret);
        string savedFile = Assert.Single(Directory.GetFiles(HistoryDir, "*.dat", SearchOption.AllDirectories));
        byte[] before = File.ReadAllBytes(savedFile);

        using (File.Open(settingsStore.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = Record.Exception(() => history.ChangeRecording(
                () => settingsStore.Update(settings => settings with { HistoryEnabled = false }), deleteExisting: true));
            Assert.True(error is IOException or UnauthorizedAccessException);
        }

        Assert.True(settingsStore.Load().HistoryEnabled);
        Assert.Equal(before, File.ReadAllBytes(savedFile));
    }

    [Fact]
    public void FailedDeletionLeavesRecordingDisabledAndCanBeRetried()
    {
        var settingsStore = new AppSettingsStore(folder.File(AppSettingsStore.FileName));
        settingsStore.Save(AppSettings.Default with { HistoryEnabled = true });
        var history = Store(policy: () => settingsStore.Load().HistoryPolicy);
        history.Record("Personal", Secret);
        string savedFile = Assert.Single(Directory.GetFiles(HistoryDir, "*.dat", SearchOption.AllDirectories));

        void Disable() => settingsStore.Update(settings => settings with { HistoryEnabled = false });
        using (File.Open(savedFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False(history.ChangeRecording(Disable, deleteExisting: true));
            Assert.True(File.Exists(savedFile));
        }

        Assert.False(settingsStore.Load().HistoryEnabled);
        history.Record("Personal", "https://next.example/link");
        Assert.Single(history.ReadAll());
        history.Clear();
        Assert.Empty(history.ReadAll());
        Assert.False(settingsStore.Load().HistoryEnabled);
    }

    [Fact]
    public async Task ConcurrentWritersWhilePrivacyChangesLeaveNoFullLink()
    {
        var gate = new object();
        HistoryPolicy Shared()
        {
            lock (gate)
            {
                return current;
            }
        }

        var writers = Task.Run(() => Parallel.For(0, 40, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            Store(policy: Shared).Record("Personal", "https://a.example/" + i + "?token=SECRET-" + i)), TestContext.Current.CancellationToken);
        var change = Task.Run(() =>
        {
            Thread.Sleep(5);
            Store(policy: Shared).ChangePrivacy(() => { lock (gate) { current = Sanitize; } }, sanitizeExisting: true);
        }, TestContext.Current.CancellationToken);
        await Task.WhenAll(writers, change);

        var entries = Store().ReadAll();
        Assert.Equal(40, entries.Count);
        Assert.All(entries, e => Assert.Equal(HistoryEntryKind.Sanitized, e.Kind));
        Assert.DoesNotContain("SECRET", AllPlaintext(), StringComparison.Ordinal);
    }

    [Fact]
    public void AWriterWaitingForTheLockGivesUpWithoutWriting()
    {
        Exception? writerError = null;
        Store().ChangePrivacy(
            () =>
            {
                var writer = new Thread(() =>
                {
                    try
                    {
                        Store(policy: () => Full).Record("Personal", Secret);
                    }
                    catch (Exception ex)
                    {
                        writerError = ex;
                    }
                });
                writer.Start();
                writer.Join();
                current = Sanitize;
            },
            sanitizeExisting: true);

        Assert.IsType<LockTimeoutException>(writerError);
        Assert.False(Directory.Exists(HistoryDir) && Directory.EnumerateFiles(HistoryDir, "*", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public void NewInstallationsSanitizeAndExistingFullHistoryIsNotChangedSilently()
    {
        string path = folder.File(AppSettingsStore.FileName);
        var store = new AppSettingsStore(path);
        Assert.True(store.Load().RemoveSensitiveUrlData);
        Assert.False(store.Load().HistoryEnabled);

        File.WriteAllText(path, "{\"schemaVersion\":1,\"historyEnabled\":true}");
        Assert.False(store.Load().RemoveSensitiveUrlData);

        File.WriteAllText(path, "{\"schemaVersion\":1,\"historyEnabled\":false}");
        Assert.True(store.Load().RemoveSensitiveUrlData);

        File.WriteAllText(path, "{\"schemaVersion\":1,\"historyEnabled\":true,\"removeSensitiveUrlData\":true}");
        Assert.True(store.Load().RemoveSensitiveUrlData);

        store.Save(store.Load() with { RemoveSensitiveUrlData = false });
        Assert.Contains("\"removeSensitiveUrlData\": false", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.False(store.Load().RemoveSensitiveUrlData);
        Assert.Equal(new HistoryPolicy(true, false), store.Load().HistoryPolicy);
    }

    [Fact]
    public void SettingsFileNeverContainsLinks()
    {
        current = Sanitize;
        var settingsStore = new AppSettingsStore(folder.File(AppSettingsStore.FileName));
        Store().ChangePrivacy(() => settingsStore.Save(AppSettings.Default with { HistoryEnabled = true }), sanitizeExisting: false);
        Store().Record("Personal", Secret);
        Assert.DoesNotContain("example", File.ReadAllText(settingsStore.SettingsPath), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{\"historyEnabled\":true,\"removeSensitiveUrlData\":")]
    [InlineData("not json at all")]
    [InlineData("{\"historyEnabled\":true,\"removeSensitiveUrlData\":\"yes\"}")]
    [InlineData("{\"historyEnabled\":\"true\",\"removeSensitiveUrlData\":false}")]
    [InlineData("")]
    public void UnreadablePrivacySettingsNeverFallBackToFullLinks(string content)
    {
        var settingsStore = new AppSettingsStore(folder.File(AppSettingsStore.FileName));
        File.WriteAllText(settingsStore.SettingsPath, content);

        Store(policy: () => settingsStore.Load().HistoryPolicy).Record("Personal", Secret);

        Assert.False(Directory.Exists(HistoryDir));
    }

    [Fact]
    public void MissingOrOversizedSettingsNeverFallBackToFullLinks()
    {
        var settingsStore = new AppSettingsStore(folder.File(AppSettingsStore.FileName));
        Store(policy: () => settingsStore.Load().HistoryPolicy).Record("Personal", Secret);

        File.WriteAllText(settingsStore.SettingsPath, "{\"historyEnabled\":true,\"removeSensitiveUrlData\":false," + new string(' ', 70_000) + "}");
        Store(policy: () => settingsStore.Load().HistoryPolicy).Record("Personal", Secret);

        Assert.False(Directory.Exists(HistoryDir));
    }

    [Fact]
    public void SettingsLockedByAConcurrentUpdateNeverFallBackToFullLinks()
    {
        var settingsStore = new AppSettingsStore(folder.File(AppSettingsStore.FileName));
        settingsStore.Save(AppSettings.Default with { HistoryEnabled = true, RemoveSensitiveUrlData = false });

        // Another process holds the file exclusively (for example while replacing it): Load fails, history skips.
        using (new FileStream(settingsStore.SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Store(policy: () => settingsStore.Load().HistoryPolicy).Record("Personal", Secret);
        }

        Assert.False(Directory.Exists(HistoryDir));
    }

    [Fact]
    public void AListReadBeforeSanitizingCannotHandOutTheOldFullLink()
    {
        Store().Record("Personal", Secret);
        var shownBefore = Assert.Single(Store().ReadAll());
        Assert.True(Store().IsStillSaved(shownBefore));

        // Another Settings window (or this one) sanitizes while the list above is still on screen.
        Store().ChangePrivacy(() => current = Sanitize, sanitizeExisting: true);

        Assert.False(Store().IsStillSaved(shownBefore));
        var shownAfter = Assert.Single(Store().ReadAll());
        Assert.Equal(HistoryEntryKind.Sanitized, shownAfter.Kind);
        Assert.True(Store().IsStillSaved(shownAfter));
    }

    [Fact]
    public void FutureOnlyKeepsOldFullLinksUsable()
    {
        Store().Record("Personal", Secret);
        var shown = Assert.Single(Store().ReadAll());
        Store().ChangePrivacy(() => current = Sanitize, sanitizeExisting: false);
        Assert.True(Store().IsStillSaved(shown));
    }

    [Fact]
    public void EntriesThatAreGoneOrUnreadableAreNotStillSaved()
    {
        var store = Store(HistoryRetention.TwelveMonths);
        store.Record("Personal", Secret);
        var shown = Assert.Single(store.ReadAll());

        Assert.False(store.IsStillSaved(shown with { Kind = HistoryEntryKind.Sanitized }));
        Assert.False(store.IsStillSaved(shown with { OpenedAt = shown.OpenedAt.AddMilliseconds(1) }));
        Assert.False(store.IsStillSaved(shown with { ProfileId = "..\\Personal" }));

        File.WriteAllBytes(Path.Combine(HistoryDir, "Personal", "2026-11.dat"), [1, 2, 3]);
        Assert.False(store.IsStillSaved(shown));

        store.Clear();
        store.Record("Personal", Secret);
        shown = Assert.Single(store.ReadAll());
        time.Advance(TimeSpan.FromDays(400));
        Assert.False(store.IsStillSaved(shown));
    }

    /// <summary>Test protector that fails to encrypt one profile's file, as DPAPI or the disk might.</summary>
    private sealed class FailingProtector : IDataProtector
    {
        private readonly HistoryStoreTests.MarkerProtector inner = new();

        public string? FailFor { get; init; }

        public byte[] Protect(byte[] plaintext) =>
            FailFor is not null && Encoding.UTF8.GetString(plaintext).Contains("\"profile\":\"" + FailFor + "\"", StringComparison.Ordinal)
                ? throw new IOException("The history could not be encrypted.")
                : inner.Protect(plaintext);

        public byte[] Unprotect(byte[] protectedData) => inner.Unprotect(protectedData);
    }
}

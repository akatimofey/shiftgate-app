using System.Text;
using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;
using ChromeUrlRouter.Windows.Configuration;

namespace ChromeUrlRouter.Windows.Tests;

public sealed class ConfigStoreTests : IDisposable
{
    private const string Valid = """
        {"schemaVersion":4,"defaultTarget":"Ask",
         "rules":[{"domain":"example.com","target":"Personal","scope":"Exact"}],
         "profiles":[{"id":"Personal","name":"Personal","color":"#375C41","archived":false},
                     {"id":"Work","name":"Work","color":"#005C96","dataDirectory":"Chrome-Work","archived":false},
                     {"id":"TestProfile","name":"Demo client","color":"#A6192D","dataDirectory":"Chrome-TestProfile","archived":false}]}
        """;

    private readonly TempFolder folder = new();

    public void Dispose() => folder.Dispose();

    private ConfigStore StoreWith(string json, bool bom = false)
    {
        File.WriteAllText(folder.File("config.json"), json, new UTF8Encoding(bom));
        return new ConfigStore(folder.File("config.json"));
    }

    private string[] Leftovers() => Directory.GetFiles(folder.Path, "*.tmp");

    [Fact]
    public void LoadsValidConfiguration()
    {
        var snapshot = StoreWith(Valid).Load();
        Assert.Equal("example.com", Assert.Single(snapshot.Configuration.Rules).Domain);
        Assert.Equal(Valid, snapshot.OriginalText);
    }

    [Fact]
    public void LoadsFileWithUtf8Bom()
    {
        Assert.Single(StoreWith(Valid, bom: true).Load().Configuration.Rules);
    }

    [Fact]
    public void InvalidOrMissingFileFails()
    {
        Assert.Throws<ConfigException>(() => StoreWith("{\"schemaVersion\":4}").Load());
        Assert.Throws<FileNotFoundException>(() => new ConfigStore(folder.File("missing.json")).Load());
    }

    [Fact]
    public void ConcurrentWritersFromTheSameOriginalNeverBothSucceed()
    {
        // F6: without the lock two writers could both pass the "unchanged" check and the last one would silently win.
        var store = StoreWith(Valid);
        var original = store.Load();
        int saved = 0, conflicts = 0;
        Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            var rule = new RoutingRule("writer" + i + ".example", ProfileIds.Personal, MatchScope.Exact);
            try
            {
                new ConfigStore(folder.File("config.json")).Save(original.Configuration with { Rules = [rule] }, original.OriginalText);
                Interlocked.Increment(ref saved);
            }
            catch (ConfigConflictException)
            {
                Interlocked.Increment(ref conflicts);
            }
        });

        Assert.Equal((1, 15), (saved, conflicts));
        Assert.StartsWith("writer", Assert.Single(store.Load().Configuration.Rules).Domain, StringComparison.Ordinal);
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void SaveWaitsForTheLockAndFailsClosedOnTimeout()
    {
        var store = StoreWith(Valid);
        var snapshot = store.Load();
        using var held = new HeldLock(ConfigStore.LockScope, folder.File("config.json"));

        var waiting = new ConfigStore(folder.File("config.json"), TimeSpan.FromMilliseconds(200));
        Assert.Throws<LockTimeoutException>(() => waiting.Save(snapshot.Configuration with { Rules = [] }, snapshot.OriginalText));
        Assert.Equal(Valid, File.ReadAllText(folder.File("config.json")));
        Assert.Empty(Leftovers());
    }

    [Fact]
    public async Task LockIsReleasedAfterAFailedSave()
    {
        var store = StoreWith(Valid);
        var snapshot = store.Load();
        Assert.Throws<ConfigConflictException>(() => store.Save(snapshot.Configuration, "something else"));

        // Another thread must be able to take the lock now (a mutex is re-entrant only on the owning thread).
        await Task.Run(
            () => new ConfigStore(folder.File("config.json"), TimeSpan.FromMilliseconds(500)).Save(snapshot.Configuration with { Rules = [] }, snapshot.OriginalText),
            TestContext.Current.CancellationToken);
        Assert.Empty(store.Load().Configuration.Rules);
    }

    [Fact]
    public void LockNamesHidePathsAndDifferPerFile()
    {
        string a = NamedLock.Name(ConfigStore.LockScope, folder.File("config.json"));
        string b = NamedLock.Name(ConfigStore.LockScope, folder.File("other.json"));
        Assert.StartsWith(@"Local\ChromeURLRouter.Config.", a, StringComparison.Ordinal);
        Assert.DoesNotContain("ChromeUrlRouter.Tests", a, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(a, b);
        Assert.Equal(a, NamedLock.Name(ConfigStore.LockScope, folder.File("CONFIG.JSON")));
    }

    /// <summary>Holds the router's named lock on a separate thread, as another process would.</summary>
    private sealed class HeldLock : IDisposable
    {
        private readonly ManualResetEventSlim taken = new();
        private readonly ManualResetEventSlim release = new();
        private readonly Thread thread;

        public HeldLock(string scope, string path)
        {
            thread = new Thread(() =>
            {
                using var mutex = new Mutex(initiallyOwned: false, NamedLock.Name(scope, path));
                mutex.WaitOne();
                taken.Set();
                release.Wait();
                mutex.ReleaseMutex();
            });
            thread.Start();
            taken.Wait();
        }

        public void Dispose()
        {
            release.Set();
            thread.Join();
            taken.Dispose();
            release.Dispose();
        }
    }

    [Fact]
    public void RejectsRelativePath()
    {
        Assert.Throws<ArgumentException>(() => new ConfigStore("config.json"));
    }

    [Fact]
    public void SaveWritesUtf8WithoutBomAndReloads()
    {
        var store = StoreWith(Valid);
        var snapshot = store.Load();
        var changed = ProfileLifecycle.Edit(snapshot.Configuration, "TestProfile", "Клиент", "#010203");

        store.Save(changed, snapshot.OriginalText);

        byte[] bytes = File.ReadAllBytes(store.ConfigPath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        Assert.Equal("Клиент", store.Load().Configuration.FindProfile("TestProfile")!.Name);
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void SaveRefusesWhenFileChangedSinceLoad()
    {
        var store = StoreWith(Valid);
        var snapshot = store.Load();
        string concurrent = Valid.Replace("example.com", "other.example", StringComparison.Ordinal);
        File.WriteAllText(store.ConfigPath, concurrent);

        Assert.Throws<ConfigConflictException>(() => store.Save(snapshot.Configuration, snapshot.OriginalText));
        Assert.Equal(concurrent, File.ReadAllText(store.ConfigPath));
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void UndoWithCommittedVersionCannotUndoAnotherEditorsSave()
    {
        var first = StoreWith(Valid);
        var second = new ConfigStore(first.ConfigPath);
        var original = first.Load();
        var committed = first.SaveCommitted(original.Configuration with { DefaultTarget = ProfileIds.Personal }, original.OriginalText);
        Assert.Equal(committed.OriginalText, File.ReadAllText(first.ConfigPath));

        var concurrent = second.SaveCommitted(committed.Configuration with { DefaultTarget = "Work" }, committed.OriginalText);

        Assert.Throws<ConfigConflictException>(() => first.SaveCommitted(original.Configuration, committed.OriginalText));
        Assert.Equal(concurrent.OriginalText, File.ReadAllText(first.ConfigPath));
    }

    [Fact]
    public void CommittedSnapshotRemainsUsableAfterAReadFails()
    {
        var store = StoreWith(Valid);
        var original = store.Load();
        var committed = store.SaveCommitted(original.Configuration with { DefaultTarget = ProfileIds.Personal }, original.OriginalText);

        using (File.Open(store.ConfigPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => store.Load());
            Assert.Equal(ProfileIds.Personal, committed.Configuration.DefaultTarget);
        }

        var undone = store.SaveCommitted(original.Configuration, committed.OriginalText);
        Assert.Equal(ProfileIds.Ask, undone.Configuration.DefaultTarget);
    }

    [Fact]
    public void SaveRefusesInvalidConfigurationAndKeepsFile()
    {
        var store = StoreWith(Valid);
        var snapshot = store.Load();
        var invalid = snapshot.Configuration with { DefaultTarget = "Nobody" };

        Assert.Throws<ConfigException>(() => store.Save(invalid, snapshot.OriginalText));
        Assert.Equal(Valid, File.ReadAllText(store.ConfigPath));
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void SavesExactlyAtTheReaderLimitAndRejectsOneMoreCharacterBeforeBackup()
    {
        var store = StoreWith(Valid);
        var original = store.Load();
        RoutingRule Rule(int i, int padding = 0) => new(new string('x', padding) + $"r{i:D5}.example", ProfileIds.Personal, MatchScope.Exact);
        int Length(params RoutingRule[] rules) => ConfigJson.Serialize(original.Configuration with { Rules = rules }).Length;
        int first = Length(Rule(0));
        int perRule = Length(Rule(0), Rule(1)) - first;
        int count = 1 + (ConfigJson.MaxLength - first) / perRule;
        int padding = (ConfigJson.MaxLength - first) % perRule;
        var rules = Enumerable.Range(0, count).Select(i => Rule(i, Math.Clamp(padding - i * 50, 0, 50))).ToArray();
        var exact = original.Configuration with { Rules = rules };
        var tooLarge = exact with { Rules = [.. rules[..^1], Rule(count - 1, 1)] };

        Assert.Equal(ConfigErrorKind.TooLarge, Assert.Throws<ConfigException>(() => store.Save(tooLarge, original.OriginalText)).Kind);
        Assert.Equal(Valid, File.ReadAllText(store.ConfigPath));
        Assert.Empty(Directory.GetFiles(folder.Path, "*backup*"));
        Assert.Empty(Leftovers());

        store.Save(exact, original.OriginalText);
        var reopened = store.Load();
        Assert.Equal(ConfigJson.MaxLength, reopened.OriginalText.Length);
        Assert.Equal(count, reopened.Configuration.Rules.Count);
        Assert.Empty(Directory.GetFiles(folder.Path, "*backup*"));
    }

    [Fact]
    public void MergeSeedLeavesSchema4AsItIsWithoutReadingSeed()
    {
        var store = StoreWith(Valid);
        byte[] before = File.ReadAllBytes(store.ConfigPath);
        Assert.False(store.MergeSeed(folder.File("does-not-exist.json")));
        Assert.Equal(before, File.ReadAllBytes(store.ConfigPath));
        Assert.Empty(Leftovers());
    }

    [Theory]
    [InlineData("{\"defaultTarget\":\"Ask\",\"rules\":[{\"domain\":\"own.example\",\"target\":\"Personal\"}]}")]
    [InlineData("{\"schemaVersion\":2,\"defaultTarget\":\"Ask\",\"rules\":[]}")]
    [InlineData("{\"schemaVersion\":3,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"}]}")]
    public void EarlierSchemasFailClosedOnLoadAndMergeSeed(string json)
    {
        File.WriteAllText(folder.File("seed.json"), Valid);
        var store = StoreWith(json);
        Assert.Throws<ConfigException>(() => store.Load());
        Assert.Throws<ConfigException>(() => store.MergeSeed(folder.File("seed.json")));
        Assert.Equal(json, File.ReadAllText(store.ConfigPath));
        Assert.Empty(Directory.GetFiles(folder.Path, "*backup*"));
    }

    [Fact]
    public void WriteOverAnEarlierSchemaFileKeepsItAsABackup()
    {
        const string schema3 = "{\"schemaVersion\":3,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"}]}";
        var store = StoreWith(schema3);
        store.Save(ConfigJson.Parse(Valid), schema3);
        Assert.Equal(4, ConfigJson.ReadSchemaVersion(File.ReadAllText(store.ConfigPath)));
        string backup = Assert.Single(Directory.GetFiles(folder.Path, "config.schema3-backup-*.json"));
        Assert.Equal(schema3, File.ReadAllText(backup));

        var snapshot = store.Load();
        store.Save(snapshot.Configuration with { Rules = [] }, snapshot.OriginalText);
        Assert.Single(Directory.GetFiles(folder.Path, "config.schema3-backup-*.json"));
    }

    [Theory]
    [InlineData("{\"schemaVersion\":2,\"rules\":[")]
    [InlineData("{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[]}")]
    public void MergeSeedFailsClosedAndKeepsFile(string json)
    {
        var store = StoreWith(json);
        Assert.Throws<ConfigException>(() => store.MergeSeed(folder.File("does-not-exist.json")));
        Assert.Equal(json, File.ReadAllText(store.ConfigPath));
    }
}

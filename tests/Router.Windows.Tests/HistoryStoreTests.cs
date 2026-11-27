using System.Text;
using ChromeUrlRouter.Windows.History;

namespace ChromeUrlRouter.Windows.Tests;

/// <summary>Link History (FR-19). Synthetic URLs only; every test uses its own temp folder.</summary>
public sealed class HistoryStoreTests : IDisposable
{
    private const string Client = "client-0123456789abcdef0123456789abcdef";
    private const string Secret = "https://login.example/callback?token=SECRET-12345#frag";

    private readonly TempFolder folder = new();
    private readonly ManualTime time = new(new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero));

    public void Dispose() => folder.Dispose();

    private string HistoryDir => Path.Combine(folder.Path, HistoryStore.FolderName);

    private HistoryStore Store(HistoryRetention retention = HistoryRetention.TwelveMonths, IDataProtector? protector = null) =>
        new(HistoryDir, retention, protector ?? new MarkerProtector(), time);

    [Fact]
    public void RecordsTheExactUrlPerProfileNewestFirst()
    {
        var store = Store();
        store.Record("Personal", "https://a.example/1");
        time.Advance(TimeSpan.FromMinutes(1));
        store.Record(Client, Secret);

        var all = store.ReadAll();
        Assert.Equal(2, all.Count);
        Assert.Equal(new HistoryEntry(Client, time.GetUtcNow(), Secret), all[0]);
        Assert.Equal("Personal", all[1].ProfileId);
        Assert.Equal(1, store.Count(Client));
        Assert.True(File.Exists(Path.Combine(HistoryDir, Client, "2026-11.dat")));
    }

    [Fact]
    public void EachMonthGetsItsOwnFile()
    {
        var store = Store();
        store.Record("Personal", "https://a.example/");
        time.Advance(TimeSpan.FromDays(10));
        store.Record("Personal", "https://b.example/");

        Assert.Equal(["2026-11.dat", "2026-12.dat"], Directory.GetFiles(Path.Combine(HistoryDir, "Personal")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(2, store.ReadAll().Count);
    }

    [Theory]
    [InlineData("Ask")]
    [InlineData("..\\outside")]
    [InlineData("client-XYZ")]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("personal")]
    [InlineData("Work-1")]
    [InlineData("")]
    public void UnknownProfileIdsAreNeverWritten(string profileId)
    {
        Store().Record(profileId, "https://a.example/");
        Assert.False(Directory.Exists(HistoryDir) && Directory.EnumerateFileSystemEntries(HistoryDir).Any());
    }

    [Fact]
    public void NamedProfileHistoryIsKeptInItsOwnFolder()
    {
        var store = Store();
        store.Record("Work", "https://a.example/");
        store.Record("TestProfile", "https://b.example/");

        Assert.Equal(["TestProfile", "Work"], Directory.GetDirectories(HistoryDir).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(["TestProfile", "Work"], store.ReadAll().Select(e => e.ProfileId).Order(StringComparer.Ordinal));
        store.DeleteProfile("Work");
        Assert.Equal("TestProfile", Assert.Single(store.ReadAll()).ProfileId);
    }

    [Fact]
    public void OverLongUrlsAreNotRecorded()
    {
        var store = Store();
        store.Record("Personal", "https://a.example/" + new string('a', HistoryStore.MaxUrlLength));
        Assert.Empty(store.ReadAll());
    }

    [Fact]
    public void TwelveMonthsHidesAndDeletesOlderEntries()
    {
        var old = Store();
        old.Record("Personal", "https://old.example/");
        time.Advance(TimeSpan.FromDays(200));
        old.Record("Personal", "https://middle.example/");

        time.Advance(TimeSpan.FromDays(200));
        var store = Store();
        Assert.Equal(["https://middle.example/"], store.ReadAll().Select(e => e.Url));
        Assert.Equal(1, store.CountOlderThan(time.GetUtcNow().AddMonths(-12)));

        store.Prune();
        Assert.False(File.Exists(Path.Combine(HistoryDir, "Personal", "2026-11.dat")));
        Assert.Equal(0, store.CountOlderThan(time.GetUtcNow().AddMonths(-12)));
        Assert.Single(store.ReadAll());
    }

    [Fact]
    public void BoundaryMonthIsTrimmedNotDropped()
    {
        var store = Store();
        store.Record("Personal", "https://early.example/");
        time.Advance(TimeSpan.FromDays(3));
        store.Record("Personal", "https://late.example/");

        // One year after the first entry, but before the second.
        time.Advance(TimeSpan.FromDays(363));
        store.Prune();

        Assert.Equal(["https://late.example/"], Store().ReadAll().Select(e => e.Url));
        Assert.True(File.Exists(Path.Combine(HistoryDir, "Personal", "2026-11.dat")));
    }

    [Fact]
    public void UntilProfileRemovedKeepsOldEntries()
    {
        var store = Store(HistoryRetention.UntilProfileRemoved);
        store.Record("Personal", "https://old.example/");
        time.Advance(TimeSpan.FromDays(800));
        store.Record("Personal", "https://new.example/");

        Assert.Null(store.Cutoff);
        Assert.Equal(2, store.ReadAll().Count);
        store.Prune();
        Assert.Equal(2, store.ReadAll().Count);
    }

    [Fact]
    public void DeleteProfileAndClear()
    {
        var store = Store();
        store.Record("Personal", "https://a.example/");
        store.Record("Work", "https://b.example/");
        store.Record(Client, "https://c.example/");

        store.DeleteProfile(Client);
        Assert.False(Directory.Exists(Path.Combine(HistoryDir, Client)));
        Assert.Equal(2, store.ReadAll().Count);

        store.Clear();
        Assert.Empty(store.ReadAll());
        Assert.Empty(Directory.GetDirectories(HistoryDir));
    }

    [Fact]
    public void ClearKeepsUnrelatedFolderContents()
    {
        var store = Store();
        store.Record("Personal", "https://a.example/");
        string unrelated = Path.Combine(HistoryDir, "not-a-profile");
        Directory.CreateDirectory(unrelated);

        store.Clear();
        Assert.True(Directory.Exists(unrelated));
    }

    [Fact]
    public void AFileCopiedToAnotherProfileIsIgnored()
    {
        var store = Store();
        store.Record(Client, "https://client.example/");
        Directory.CreateDirectory(Path.Combine(HistoryDir, "Personal"));
        File.Copy(Path.Combine(HistoryDir, Client, "2026-11.dat"), Path.Combine(HistoryDir, "Personal", "2026-11.dat"));

        Assert.Equal([Client], store.ReadAll().Select(e => e.ProfileId));
    }

    [Fact]
    public void DamagedFilesAreSkippedAndSetAsideNotDeleted()
    {
        var store = Store();
        store.Record("Personal", "https://a.example/");
        string file = Path.Combine(HistoryDir, "Personal", "2026-11.dat");
        File.WriteAllBytes(file, [1, 2, 3]);

        Assert.Empty(store.ReadAll());

        store.Record("Personal", "https://b.example/");
        Assert.Equal(["https://b.example/"], store.ReadAll().Select(e => e.Url));
        Assert.Single(Directory.GetFiles(Path.Combine(HistoryDir, "Personal"), "2026-11.dat.unreadable-*"));
    }

    [Fact]
    public void ConcurrentWritersLoseNothing()
    {
        var store = Store();
        Parallel.For(0, 24, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => Store().Record("Personal", "https://a.example/" + i));
        Assert.Equal(24, store.ReadAll().Count);
    }

    [Fact]
    public void RealDpapiEncryptsTheFile()
    {
        var store = Store(protector: new DpapiProtector());
        store.Record(Client, Secret);

        byte[] raw = File.ReadAllBytes(Path.Combine(HistoryDir, Client, "2026-11.dat"));
        Assert.DoesNotContain("SECRET-12345", Encoding.UTF8.GetString(raw), StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET-12345", Encoding.Unicode.GetString(raw), StringComparison.Ordinal);
        Assert.DoesNotContain("login.example", Encoding.UTF8.GetString(raw), StringComparison.Ordinal);
        Assert.Equal(Secret, Assert.Single(store.ReadAll()).Url);
    }

    [Fact]
    public void DpapiRejectsForeignDataWithoutRevealingIt()
    {
        var protector = new DpapiProtector();
        var error = Assert.Throws<CryptographicDataException>(() => protector.Unprotect(Encoding.UTF8.GetBytes(Secret)));
        Assert.DoesNotContain("SECRET", error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Reversible test protector with a header, so tests can tell protected from plain bytes.</summary>
    internal sealed class MarkerProtector : IDataProtector
    {
        private static readonly byte[] Header = "TEST1"u8.ToArray();

        public byte[] Protect(byte[] plaintext) => [.. Header, .. plaintext.Select(b => (byte)(b ^ 0x5A))];

        public byte[] Unprotect(byte[] protectedData)
        {
            if (protectedData.Length < Header.Length || !protectedData.AsSpan(0, Header.Length).SequenceEqual(Header))
            {
                throw new CryptographicDataException();
            }

            return protectedData.Skip(Header.Length).Select(b => (byte)(b ^ 0x5A)).ToArray();
        }
    }
}

internal sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset now = start;

    public override DateTimeOffset GetUtcNow() => now;

    public void Advance(TimeSpan by) => now += by;
}

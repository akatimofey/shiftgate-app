using ChromeUrlRouter.Windows.History;
using ChromeUrlRouter.Windows.Settings;

namespace ChromeUrlRouter.Windows.Tests;

/// <summary>
/// Ownership boundaries of the explicit Clear operations with named profile IDs (OD-2), on synthetic files only.
/// The rule is unchanged: a history subfolder belongs to the router when its name has a valid profile ID format
/// (as client-&lt;hex&gt; folders of removed clients always did), and inside it only history file names are owned.
/// </summary>
public sealed class HistoryClearBoundaryTests : IDisposable
{
    private const string Client = "client-0123456789abcdef0123456789abcdef";
    private static readonly string[] OwnedNames = ["2026-11.dat", "2026-10.dat.unreadable-123", "2026-09.dat.000000000000000000000000000000ff.tmp"];
    private static readonly string[] NotProfileFolders = ["Work-1", "Work.backup", "Work Profile", "1Work", "client-XYZ", "_Work"];

    private readonly TempFolder folder = new();
    private readonly ManualTime time = new(new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero));

    public void Dispose() => folder.Dispose();

    private string HistoryDir => Path.Combine(folder.Path, HistoryStore.FolderName);

    private HistoryStore Store(Func<string, bool>? profileExists = null) =>
        new(HistoryDir, HistoryRetention.UntilProfileRemoved, new HistoryStoreTests.MarkerProtector(), time,
            () => new HistoryPolicy(Enabled: true, RemoveSensitiveData: false), () => HistoryRetention.UntilProfileRemoved, profileExists ?? (_ => true));

    /// <summary>Owned files plus unrelated content next to them in a profile folder.</summary>
    private (string[] Owned, string[] Unrelated) Populate(string name)
    {
        string dir = Directory.CreateDirectory(Path.Combine(HistoryDir, name)).FullName;
        string nested = Directory.CreateDirectory(Path.Combine(dir, "nested")).FullName;
        var owned = OwnedNames.Select(n => Path.Combine(dir, n)).ToArray();
        var unrelated = new[] { Path.Combine(dir, "notes.txt"), Path.Combine(dir, "2026-10.dat.unreadable-not-a-timestamp"), Path.Combine(dir, "2026-10.json"), Path.Combine(nested, "2026-10.dat") };
        foreach (string file in owned)
        {
            File.WriteAllText(file, "synthetic history");
        }

        foreach (string file in unrelated)
        {
            File.WriteAllText(file, "synthetic unrelated content");
        }

        return (owned, unrelated);
    }

    [Fact]
    public void ClearAllRemovesOnlyOwnedFilesOfProfileFoldersAndNothingElse()
    {
        var profiles = new[] { "Personal", Client, "Work", "TestProfile" }.Select(Populate).ToArray();
        var others = NotProfileFolders.Select(Populate).ToArray();
        string rootFile = Path.Combine(HistoryDir, "2026-11.dat");
        File.WriteAllText(rootFile, "synthetic file directly in the history root");
        string sibling = Directory.CreateDirectory(folder.File("icons")).FullName;
        string siblingFile = Path.Combine(sibling, "2026-11.dat");
        File.WriteAllText(siblingFile, "synthetic file outside the history root");

        var history = Store();
        Assert.Equal(["Personal", "TestProfile", "Work", Client], history.ProfilesWithArtifacts().Order(StringComparer.Ordinal));
        history.Clear();

        Assert.All(profiles.SelectMany(p => p.Owned), file => Assert.False(File.Exists(file), file));
        Assert.All(profiles.SelectMany(p => p.Unrelated), file => Assert.True(File.Exists(file), file));
        Assert.All(others.SelectMany(o => o.Owned.Concat(o.Unrelated)), file => Assert.True(File.Exists(file), file));
        Assert.True(File.Exists(rootFile));
        Assert.True(File.Exists(siblingFile));
        Assert.Empty(history.ProfilesWithArtifacts());
    }

    [Theory]
    [InlineData("Work")]
    [InlineData("TestProfile")]
    public void ClearingOneNamedProfileLeavesEveryOtherProfileAlone(string cleared)
    {
        var all = new[] { "Personal", Client, "Work", "TestProfile" }.ToDictionary(id => id, Populate);

        Store().DeleteProfile(cleared);

        foreach (var (id, files) in all)
        {
            Assert.All(files.Owned, file => Assert.Equal(id != cleared, File.Exists(file)));
            Assert.All(files.Unrelated, file => Assert.True(File.Exists(file), file));
        }
    }

    [Theory]
    [InlineData("Work-1")]
    [InlineData("..\\Work")]
    [InlineData("Work\\..\\TestProfile")]
    [InlineData("CON")]
    [InlineData("ask")]
    [InlineData("personal")]
    [InlineData("")]
    public void ClearingAnInvalidIdTouchesNothing(string id)
    {
        var all = new[] { "Personal", "Work", "TestProfile", "Work-1" }.Select(Populate).ToArray();

        Store().DeleteProfile(id);
        Store().DeleteProfileAfterRemoval(id, explicitlySelected: true);

        Assert.All(all.SelectMany(p => p.Owned.Concat(p.Unrelated)), file => Assert.True(File.Exists(file), file));
    }

    [Fact]
    public void RemovalOnlyApiNeverClearsANamedProfileThatIsStillConfigured()
    {
        var work = Populate("Work");
        var history = Store(profileExists: id => id == "Work");

        history.DeleteProfileAfterRemoval("Work", explicitlySelected: true);
        Assert.All(work.Owned, file => Assert.True(File.Exists(file), file));

        Store(profileExists: _ => false).DeleteProfileAfterRemoval("Work", explicitlySelected: true);
        Assert.All(work.Owned, file => Assert.False(File.Exists(file), file));
        Assert.All(work.Unrelated, file => Assert.True(File.Exists(file), file));
    }

    [Fact]
    public void ClearNeverFollowsAJunctionNamedLikeANamedProfile()
    {
        string target = Directory.CreateDirectory(folder.File("outside-history")).FullName;
        string outside = Path.Combine(target, "2026-11.dat");
        File.WriteAllText(outside, "synthetic unrelated content");
        Directory.CreateDirectory(HistoryDir);
        string junction = Path.Combine(HistoryDir, "Work");
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (string argument in new[] { "/d", "/c", "mklink", "/J", junction, target })
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            Assert.Equal(0, ChromeUrlRouter.Testing.ProcessTestRunner.Run(start, TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken).Code);
            var history = Store();
            Assert.Empty(history.ProfilesWithArtifacts());
            history.DeleteProfile("Work");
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
}

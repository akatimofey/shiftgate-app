using ChromeUrlRouter.Windows.Shell;

namespace ChromeUrlRouter.Windows.Tests;

public sealed class IconTests : IDisposable
{
    private const string Client = "client-0123456789abcdef0123456789abcdef";
    private static readonly byte[] PngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly TempFolder folder = new();
    private readonly ManualTime time = new(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => folder.Dispose();

    private static byte[] FakePng(byte fill) => [.. PngHeader, .. Enumerable.Repeat(fill, 48)];

    private static IReadOnlyList<(int Size, byte[] Png)> Frames(byte fill = 1) =>
        IcoFile.StandardSizes.Select(size => (size, FakePng(fill))).ToArray();

    private IconService Service() => new(Path.Combine(folder.Path, "icons"), time);

    [Fact]
    public void PackedIconValidatesWithEveryStandardSize()
    {
        byte[] ico = IcoFile.Pack(Frames());
        Assert.Equal(IcoFile.StandardSizes, IcoFile.Validate(ico));
    }

    [Fact]
    public void RealWindowsIconsValidate()
    {
        string appIcon = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Router.Desktop", "Assets", "AppIcon.ico");
        Assert.SkipWhen(!File.Exists(appIcon), "AppIcon.ico not found");
        Assert.Contains(256, IcoFile.Validate(File.ReadAllBytes(appIcon)));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0, 0, 2, 0, 1, 0 })]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 })]
    public void BrokenFilesAreRejected(byte[] data)
    {
        Assert.Throws<InvalidIconException>(() => IcoFile.Validate(data));
    }

    [Fact]
    public void EntryPointingOutsideTheFileIsRejected()
    {
        byte[] ico = IcoFile.Pack(Frames());
        BitConverter.GetBytes(int.MaxValue).CopyTo(ico, 6 + 12);
        Assert.Throws<InvalidIconException>(() => IcoFile.Validate(ico));
    }

    [Fact]
    public void GeneratedIconIsStoredOnceAndReplacedWithABackup()
    {
        var service = Service();
        string path = service.SaveGenerated(Client, Frames(1));
        Assert.Equal(Path.Combine(folder.Path, "icons", Client + ".ico"), path);
        service.SaveGenerated(Client, Frames(1));
        Assert.False(Directory.Exists(Path.Combine(folder.Path, "icons", "backup")));

        time.Advance(TimeSpan.FromSeconds(1));
        service.SaveGenerated(Client, Frames(2));
        Assert.Single(Directory.GetFiles(Path.Combine(folder.Path, "icons", "backup")));
        Assert.Empty(Directory.GetFiles(Path.Combine(folder.Path, "icons"), "*.tmp"));
    }

    [Fact]
    public void ImportValidatesBeforeCopying()
    {
        var service = Service();
        File.WriteAllText(folder.File("fake.ico"), "not an icon");
        Assert.Throws<InvalidIconException>(() => service.Import(Client, folder.File("fake.ico")));
        Assert.False(service.Exists(Client));

        File.WriteAllBytes(folder.File("good.ico"), IcoFile.Pack(Frames()));
        service.Import(Client, folder.File("good.ico"));
        Assert.True(service.Exists(Client));
    }

    [Fact]
    public void OversizedImportIsRejected()
    {
        File.WriteAllBytes(folder.File("big.ico"), new byte[IcoFile.MaxBytes + 1]);
        Assert.Throws<InvalidIconException>(() => Service().Import(Client, folder.File("big.ico")));
    }

    [Theory]
    [InlineData("..\\evil")]
    [InlineData("Ask")]
    [InlineData("AUX")]
    [InlineData("lpt1")]
    [InlineData("Work-1")]
    public void UnknownProfileIdsGetNoIconPath(string id)
    {
        Assert.Throws<ArgumentException>(() => Service().PathFor(id));
    }

    [Theory]
    [InlineData("Test Profile", "TP")]
    [InlineData("Work", "W")]
    [InlineData("client-alpha beta gamma", "CA")]
    [InlineData("  ", "?")]
    [InlineData("Клієнт Альфа", "КА")]
    public void DefaultInitials(string name, string expected)
    {
        Assert.Equal(expected, ProfileInitials.Default(name));
    }

    [Theory]
    [InlineData(" tf ", "TF")]
    [InlineData("a.b-c!d", "ABC")]
    [InlineData(null, "")]
    public void InitialsInputIsCleaned(string? input, string expected)
    {
        Assert.Equal(expected, ProfileInitials.Clean(input));
    }
}

public sealed class WindowsIntegrationStoreTests : IDisposable
{
    private const string Client = "client-0123456789abcdef0123456789abcdef";
    private readonly TempFolder folder = new();

    public void Dispose() => folder.Dispose();

    [Fact]
    public void MissingFileMeansNothingKnown()
    {
        Assert.Equal(EnvironmentIntegration.Empty, new WindowsIntegrationStore(folder.File(WindowsIntegrationStore.FileName)).Get(Client));
    }

    [Fact]
    public void UpdatesRoundTripPerEnvironment()
    {
        var store = new WindowsIntegrationStore(folder.File(WindowsIntegrationStore.FileName));
        var when = new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero);
        store.Update(Client, e => e with { Initials = "CA", Icon = IconOrigin.Imported, AppUserModelId = "Chrome.X.Default", AppUserModelIdVerifiedUtc = when });
        store.Update("Work", e => e with { Initials = "MT" });

        var reloaded = new WindowsIntegrationStore(folder.File(WindowsIntegrationStore.FileName));
        Assert.Equal(new EnvironmentIntegration("CA", IconOrigin.Imported, "Chrome.X.Default", when, null, null), reloaded.Get(Client));
        Assert.Equal("MT", reloaded.Get("Work").Initials);
        Assert.DoesNotContain("http", File.ReadAllText(folder.File(WindowsIntegrationStore.FileName)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{\"environments\":{\"..\\\\x\":{\"initials\":\"A\"}}}")]
    public void UnreadableOrForeignEntriesAreIgnored(string json)
    {
        File.WriteAllText(folder.File(WindowsIntegrationStore.FileName), json);
        var store = new WindowsIntegrationStore(folder.File(WindowsIntegrationStore.FileName));
        Assert.Empty(store.Load());
        Assert.Throws<IOException>(() => store.Update(Client, value => value with { Initials = "SG" }));
        Assert.Equal(json, File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void TemporaryReadFailureLeavesExistingStateUntouched()
    {
        var store = new WindowsIntegrationStore(folder.File(WindowsIntegrationStore.FileName));
        store.Update(Client, value => value with { Initials = "CA" });
        byte[] before = File.ReadAllBytes(store.FilePath);

        using (File.Open(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var error = Record.Exception(() => store.Update("Work", value => value with { Initials = "MT" }));
            Assert.True(error is IOException or UnauthorizedAccessException);
        }

        Assert.Equal(before, File.ReadAllBytes(store.FilePath));
    }

    [Fact]
    public async Task IndependentWritersPreserveBothProfiles()
    {
        string path = folder.File(WindowsIntegrationStore.FileName);
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Update(string id, string initials)
        {
            await go.Task;
            new WindowsIntegrationStore(path).Update(id, value => value with { Initials = initials });
        }

        var first = Update(Client, "CA");
        var second = Update("Work", "MT");
        go.SetResult();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        var saved = new WindowsIntegrationStore(path).Load();
        Assert.Equal("CA", saved[Client].Initials);
        Assert.Equal("MT", saved["Work"].Initials);
    }
}

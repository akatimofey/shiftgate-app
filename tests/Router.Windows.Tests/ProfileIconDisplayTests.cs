using System.Buffers.Binary;
using ChromeUrlRouter.Windows.Shell;

namespace ChromeUrlRouter.Windows.Tests;

/// <summary>
/// Custom profile icons inside ShiftGate: the frame chosen for display (WinUI shows only the 16 px frame of an .ico
/// with PNG-encoded frames), which profiles show their imported icon, the Chrome icon for Personal, and when a decoded
/// icon may be reused.
/// </summary>
public sealed class ProfileIconDisplayTests : IDisposable
{
    private const string Client = "client-0123456789abcdef0123456789abcdef";
    private const string Other = "client-fedcba9876543210fedcba9876543210";
    private static readonly byte[] PngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly int[] Sizes = [16, 24, 32, 48, 64, 128, 256];

    private readonly TempFolder folder = new();
    private readonly ManualTime time = new(new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => folder.Dispose();

    /// <summary>A PNG-like frame whose bytes name its size, so the chosen frame can be identified.</summary>
    private static byte[] Png(int size) => [.. PngHeader, .. BitConverter.GetBytes(size), .. new byte[44]];

    /// <summary>A 32-bit BMP (DIB) frame: BITMAPINFOHEADER, pixels and mask; the first pixel byte names its size.</summary>
    private static byte[] Bmp(int size)
    {
        var data = new byte[40 + (size * size * 4) + (((size + 31) / 32) * 4 * size)];
        BinaryPrimitives.WriteInt32LittleEndian(data, 40);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), size);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), size * 2);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(14), 32);
        data[40] = (byte)(size & 0xFF);
        return data;
    }

    /// <summary>An .ico with the given frames in the given order (bit count 32), like a third-party icon editor writes.</summary>
    private static byte[] Ico(params (int Size, byte[] Data)[] frames)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)frames.Length);
        int offset = 6 + (16 * frames.Length);
        foreach (var (size, data) in frames)
        {
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write((uint)data.Length);
            writer.Write((uint)offset);
            offset += data.Length;
        }

        foreach (var (_, data) in frames)
        {
            writer.Write(data);
        }

        writer.Flush();
        return stream.ToArray();
    }

    private static byte[] PngIco(IEnumerable<int> sizes) => Ico(sizes.Select(s => (s, Png(s))).ToArray());

    /// <summary>The single frame of a one-frame .ico: its size and image bytes.</summary>
    private static (int Size, byte[] Data) Single(byte[] ico)
    {
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(4)));
        int length = BinaryPrimitives.ReadInt32LittleEndian(ico.AsSpan(6 + 8));
        int offset = BinaryPrimitives.ReadInt32LittleEndian(ico.AsSpan(6 + 12));
        Assert.Equal(22, offset);
        Assert.Equal(22 + length, ico.Length);
        return (Assert.Single(IcoFile.Validate(ico)), ico[offset..]);
    }

    [Theory]
    [InlineData(64, 64)]
    [InlineData(65, 128)]
    [InlineData(96, 128)]
    [InlineData(1, 16)]
    [InlineData(200, 256)]
    [InlineData(512, 256)]
    public void SmallestFrameAtLeastTheDisplaySizeIsChosenInAnyOrder(int pixels, int expected)
    {
        foreach (var order in new[] { Sizes, Sizes.Reverse().ToArray(), [128, 16, 256, 32, 64, 24, 48] })
        {
            var (size, data) = Single(IcoFile.SelectFrame(PngIco(order), pixels));
            Assert.Equal(expected, size);
            Assert.Equal(Png(expected), data);
        }
    }

    [Fact]
    public void BmpFramesAreChosenTheSameWay()
    {
        byte[] ico = Ico([.. new[] { 16, 32, 48, 128 }.Select(s => (s, Bmp(s)))]);
        var (size, data) = Single(IcoFile.SelectFrame(ico, 64));
        Assert.Equal(128, size);
        Assert.Equal(Bmp(128), data);
    }

    [Fact]
    public void SingleResolutionIconsUseTheirOnlyFrame()
    {
        Assert.Equal(48, Single(IcoFile.SelectFrame(Ico((48, Bmp(48))), 128)).Size);
        Assert.Equal(256, Single(IcoFile.SelectFrame(PngIco([256]), 16)).Size);
    }

    [Fact]
    public void MixedEncodingsAndTheHigherColourDepthAtEqualSize()
    {
        byte[] ico = Ico((32, Bmp(32)), (256, Png(256)), (64, Bmp(64)));
        Assert.Equal(Png(256), Single(IcoFile.SelectFrame(ico, 100)).Data);
        Assert.Equal(Bmp(64), Single(IcoFile.SelectFrame(ico, 40)).Data);

        byte[] depths = Ico((32, Png(32)), (32, Png(33)));
        BinaryPrimitives.WriteUInt16LittleEndian(depths.AsSpan(6 + 6), 8);
        Assert.Equal(Png(33), Single(IcoFile.SelectFrame(depths, 32)).Data);
    }

    [Fact]
    public void SelectingAFrameNeverChangesTheSource()
    {
        byte[] ico = PngIco(Sizes);
        byte[] copy = [.. ico];
        _ = IcoFile.SelectFrame(ico, 64);
        Assert.Equal(copy, ico);
    }

    [Fact]
    public void BrokenIconsAreRejected()
    {
        byte[] ico = PngIco(Sizes);
        BitConverter.GetBytes(int.MaxValue).CopyTo(ico, 6 + 12);
        Assert.Throws<InvalidIconException>(() => IcoFile.SelectFrame(ico, 64));
        Assert.Throws<InvalidIconException>(() => IcoFile.SelectFrame([0, 0, 1, 0], 64));
    }

    private ImportedIconSource Source(Func<string?>? chromePath = null) => new(folder.File("icons"), folder.File(WindowsIntegrationStore.FileName), chromePath);

    private string Import(string id, IconOrigin origin, byte[]? data = null)
    {
        string path = Path.Combine(folder.File("icons"), id + ".ico");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data ?? PngIco(Sizes));
        new WindowsIntegrationStore(folder.File(WindowsIntegrationStore.FileName)).Update(id, e => e with { Icon = origin });
        return path;
    }

    [Fact]
    public void ImportedIconIsShownWithTheFrameForTheElement()
    {
        string path = Import(Client, IconOrigin.Imported);
        var frame = Source().Load(Client, 48);
        Assert.NotNull(frame);
        Assert.Equal(path, frame.Path);
        var (size, data) = Single(frame.Ico);
        Assert.Equal(48, size);
        Assert.Equal(Png(48), data);
        Assert.Equal(IconStamp.Of(path), frame.Stamp);
    }

    [Fact]
    public void GeneratedMissingOrBrokenIconsKeepTheColourSquare()
    {
        Import(Client, IconOrigin.Generated);
        Assert.Null(Source().Load(Client, 32));

        Import(Other, IconOrigin.Imported, [1, 2, 3]);
        Assert.Null(Source().Load(Other, 32));

        File.Delete(Path.Combine(folder.File("icons"), Other + ".ico"));
        Assert.Null(Source().Load(Other, 32));
    }

    [Fact]
    public void PersonalAndUnknownIdsNeverShowAnImportedIcon()
    {
        Assert.Null(Source().ManagedPath("Personal"));
        Assert.Null(Source().ManagedPath("..\\outside"));
        Assert.Null(Source().Load("Personal", 32));
        Assert.False(Source().MayShow("Personal"));
        Assert.False(Source().MayShow("..\\outside"));
        Assert.False(Source(() => Cmd).MayShow("..\\outside"));
        Assert.Null(Source(() => Cmd).Load("..\\outside", 32));
    }

    private static string Cmd => Path.Combine(Environment.SystemDirectory, "cmd.exe");

    private static string Msiexec => Path.Combine(Environment.SystemDirectory, "msiexec.exe");

    /// <summary>An icon group resource (GRPICONDIR) whose entries name the RT_ICON resource IDs.</summary>
    private static byte[] Group(params (int Size, int BitCount, int Id)[] entries)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)entries.Length);
        foreach (var (size, bitCount, id) in entries)
        {
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)bitCount);
            writer.Write(12345u); // bytes in resource: replaced by the real image length
            writer.Write((ushort)id);
        }

        writer.Flush();
        return stream.ToArray();
    }

    [Fact]
    public void AnExecutableIconGroupBecomesAnIco()
    {
        var images = new Dictionary<int, byte[]> { [1] = Bmp(16), [2] = Bmp(16), [3] = Bmp(48), [4] = Png(256) };
        images[1][41] = 8; // tell the two 16 px frames apart
        byte[] ico = IcoFile.FromGroupIcon(Group((16, 8, 1), (16, 32, 2), (48, 32, 3), (256, 32, 4)), id => images.GetValueOrDefault(id));

        Assert.Equal([16, 16, 48, 256], IcoFile.Validate(ico));
        Assert.Equal(images[4], Single(IcoFile.SelectFrame(ico, 64)).Data);
        Assert.Equal(images[3], Single(IcoFile.SelectFrame(ico, 40)).Data);
        byte[] small = IcoFile.SelectFrame(ico, 16);
        Assert.Equal(32, BinaryPrimitives.ReadUInt16LittleEndian(small.AsSpan(6 + 6)));
        Assert.Equal(images[2], Single(small).Data);
    }

    [Fact]
    public void MissingFramesAreLeftOutAndBrokenGroupsRejected()
    {
        byte[] ico = IcoFile.FromGroupIcon(Group((16, 32, 1), (48, 32, 2)), id => id == 2 ? Bmp(48) : null);
        Assert.Equal([48], IcoFile.Validate(ico));

        Assert.Throws<InvalidIconException>(() => IcoFile.FromGroupIcon(Group((16, 32, 1)), _ => null));
        Assert.Throws<InvalidIconException>(() => IcoFile.FromGroupIcon(Group((16, 32, 1)), _ => [1, 2, 3]));
        Assert.Throws<InvalidIconException>(() => IcoFile.FromGroupIcon(Group(), _ => Bmp(16)));
        Assert.Throws<InvalidIconException>(() => IcoFile.FromGroupIcon(Group((16, 32, 1))[..10], _ => Bmp(16)));
        byte[] cursor = Group((16, 32, 1));
        cursor[2] = 2;
        Assert.Throws<InvalidIconException>(() => IcoFile.FromGroupIcon(cursor, _ => Bmp(16)));
        Assert.Throws<InvalidIconException>(() => IcoFile.FromGroupIcon(Group((16, 32, 1)), _ => new byte[IcoFile.MaxBytes]));
    }

    [Fact]
    public void TheIconOfAnExecutableIsItsFirstIconGroup()
    {
        // cmd.exe names its icon group (IDI_APPICON), msiexec.exe numbers it; both keep the icons in the file itself.
        var frame = ExeIcon.Load(Cmd, 20);
        Assert.NotNull(frame);
        Assert.Equal(Cmd, frame.Path);
        Assert.Equal(IconStamp.Of(Cmd), frame.Stamp);
        Assert.Equal(32, Single(frame.Ico).Size);

        Assert.Equal(256, Single(ExeIcon.Load(Msiexec, 200)!.Ico).Size);
        Assert.Equal(48, Single(ExeIcon.Load(Msiexec, 48)!.Ico).Size);
    }

    [Fact]
    public void ReadingTheIconReleasesTheExecutable()
    {
        string copy = folder.File("copy.exe");
        File.Copy(Cmd, copy);
        for (int i = 0; i < 50; i++)
        {
            Assert.NotNull(ExeIcon.Load(copy, 32));
        }

        // A file still mapped by LoadLibraryEx cannot be deleted; this proves FreeLibrary ran every time.
        File.Delete(copy);
        Assert.False(File.Exists(copy));
    }

    [Fact]
    public void FilesWithoutAnIconGiveNoFrame()
    {
        string text = folder.File("not-an-exe.exe");
        File.WriteAllText(text, "not a program");
        Assert.Null(ExeIcon.Load(text, 32));
        Assert.Null(ExeIcon.Load(folder.File("missing.exe"), 32));
        Assert.Null(ExeIcon.Load(string.Empty, 32));

        // A managed assembly carries a version resource but no icon group.
        Assert.Null(ExeIcon.Load(typeof(ExeIcon).Assembly.Location, 32));
    }

    [Fact]
    public void PersonalShowsTheIconOfTheTrustedChrome()
    {
        int lookups = 0;
        var source = Source(() =>
        {
            lookups++;
            return Cmd;
        });
        Assert.True(source.MayShow("Personal"));
        Assert.Equal(0, lookups);

        var frame = source.Load("Personal", 32);
        Assert.NotNull(frame);
        Assert.Equal(Cmd, frame.Path);
        Assert.Equal(32, Single(frame.Ico).Size);
        Assert.NotNull(source.Load("Personal", 48));
        Assert.Equal(1, lookups);
    }

    [Fact]
    public void PersonalNeverUsesAnImportedIcon()
    {
        Import("Personal", IconOrigin.Imported);
        Assert.Equal(Cmd, Source(() => Cmd).Load("Personal", 32)!.Path);
        Assert.Null(Source().Load("Personal", 32));
    }

    [Fact]
    public void WithoutChromePersonalKeepsTheColourSquare()
    {
        Assert.Null(Source(() => null).Load("Personal", 32));
        Assert.Null(Source(() => throw new InvalidOperationException()).Load("Personal", 32));
        Assert.Null(Source(() => folder.File("missing.exe")).Load("Personal", 32));
        string text = folder.File("chrome.exe");
        File.WriteAllText(text, "not a program");
        Assert.Null(Source(() => text).Load("Personal", 32));
    }

    [Fact]
    public void ImportedIconsAreUnchangedWhenChromeIsKnown()
    {
        string path = Import(Client, IconOrigin.Imported);
        var source = Source(() => Cmd);
        Assert.True(source.MayShow(Client));
        Assert.Equal(path, source.Load(Client, 48)!.Path);
        Assert.Equal(Png(48), Single(source.Load(Client, 48)!.Ico).Data);
        Import(Other, IconOrigin.Generated);
        Assert.Null(source.Load(Other, 32));
    }

    [Fact]
    public void ChoosingUseGeneratedIconStopsShowingTheImportedOne()
    {
        Import(Client, IconOrigin.Imported);
        Assert.NotNull(Source().Load(Client, 32));
        new WindowsIntegrationStore(folder.File(WindowsIntegrationStore.FileName)).Update(Client, e => e with { Icon = IconOrigin.Generated });
        Assert.Null(Source().Load(Client, 32));
    }

    [Fact]
    public void ThePreviewLoadsAnyValidFile()
    {
        string file = folder.File("picked.ico");
        File.WriteAllBytes(file, Ico((16, Bmp(16)), (128, Bmp(128))));
        Assert.Equal(128, Single(ImportedIconSource.LoadFile(file, 64)!.Ico).Size);
        File.WriteAllBytes(file, [1, 2, 3]);
        Assert.Null(ImportedIconSource.LoadFile(file, 64));
        Assert.Null(ImportedIconSource.LoadFile(folder.File("missing.ico"), 64));
    }

    [Fact]
    public void CachedIconIsReusedOnlyWhileCurrent()
    {
        var cache = new ProfileIconCache<string>();
        var stamp = new IconStamp(100, time.GetUtcNow().UtcDateTime);
        IconStamp? current = stamp;
        cache.Put(Client, 32, "a.ico", stamp, cache.Generation(Client), "first");
        cache.Put(Other, 32, "b.ico", stamp, cache.Generation(Other), "other");
        Assert.Equal("first", cache.Get(Client, 32, _ => current));
        Assert.Null(cache.Get(Client, 48, _ => current));

        // Save: a new icon with the same size and time stamp is still loaded again.
        cache.Invalidate(Client);
        Assert.Null(cache.Get(Client, 32, _ => current));
        Assert.Equal("other", cache.Get(Other, 32, _ => current));

        // A file changed outside ShiftGate, or deleted.
        cache.Put(Client, 32, "a.ico", stamp, cache.Generation(Client), "second");
        current = stamp with { LastWriteUtc = stamp.LastWriteUtc.AddSeconds(1) };
        Assert.Null(cache.Get(Client, 32, _ => current));
        current = null;
        cache.Put(Client, 32, "a.ico", stamp, cache.Generation(Client), "third");
        Assert.Null(cache.Get(Client, 32, _ => current));
    }

    [Fact]
    public void ALoadStartedBeforeSaveIsNotCached()
    {
        var cache = new ProfileIconCache<string>();
        var stamp = new IconStamp(100, time.GetUtcNow().UtcDateTime);
        int started = cache.Generation(Client);
        cache.Invalidate(Client);
        cache.Put(Client, 32, "a.ico", stamp, started, "stale");
        Assert.Null(cache.Get(Client, 32, _ => stamp));
    }
}

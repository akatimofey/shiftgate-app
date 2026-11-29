using System.Buffers.Binary;
using System.Globalization;
using ChromeUrlRouter.Core.Profiles;

namespace ChromeUrlRouter.Windows.Shell;

/// <summary>The file is not an icon the router accepts. Carries no file content.</summary>
public sealed class InvalidIconException : IOException
{
    public InvalidIconException()
        : base("The file is not a valid Windows icon (.ico).")
    {
    }

    public InvalidIconException(string message)
        : base(message)
    {
    }

    public InvalidIconException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Windows .ico container: validation of imported files and packing of PNG frames.</summary>
public static class IcoFile
{
    public const int MaxBytes = 1024 * 1024;
    public static readonly int[] StandardSizes = [16, 24, 32, 48, 64, 128, 256];

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Checks the header and every directory entry; returns the frame sizes (256 for the 0 marker).</summary>
    /// <exception cref="InvalidIconException">Not a well-formed .ico within the size limit.</exception>
    public static IReadOnlyList<int> Validate(ReadOnlySpan<byte> data) => ReadEntries(data).Select(e => e.Width).ToArray();

    /// <summary>
    /// A one-frame .ico with the frame that suits <paramref name="pixels"/>: the smallest frame at least that large,
    /// otherwise the largest one (equal sizes: the higher colour depth). For display only; the stored file is never
    /// changed. WinUI decodes only the 16 px frame of an .ico with PNG-encoded frames and scales it up, but decodes a
    /// one-frame .ico at its own size for PNG and BMP frames alike.
    /// </summary>
    /// <exception cref="InvalidIconException">Not a well-formed .ico within the size limit.</exception>
    public static byte[] SelectFrame(ReadOnlySpan<byte> data, int pixels)
    {
        var entries = ReadEntries(data);
        var best = entries
            .OrderBy(e => e.Width >= pixels ? 0 : 1)
            .ThenBy(e => e.Width >= pixels ? e.Width : -e.Width)
            .ThenByDescending(e => e.BitCount)
            .First();

        var result = new byte[6 + 16 + best.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(4), 1);
        data.Slice(best.EntryOffset, 12).CopyTo(result.AsSpan(6));
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(6 + 12), 6 + 16);
        data.Slice(best.Offset, best.Length).CopyTo(result.AsSpan(6 + 16));
        return result;
    }

    /// <summary>
    /// Builds an .ico from an icon group resource of an executable (GRPICONDIR: the .ico directory with a 2-byte
    /// resource ID in place of each file offset) and its RT_ICON images, which <paramref name="image"/> returns by
    /// resource ID. A frame whose image is missing is left out.
    /// </summary>
    /// <exception cref="InvalidIconException">Not a well-formed group, no frame left, or larger than the size limit.</exception>
    public static byte[] FromGroupIcon(ReadOnlySpan<byte> group, Func<int, byte[]?> image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (group.Length < 6
            || BinaryPrimitives.ReadUInt16LittleEndian(group) != 0
            || BinaryPrimitives.ReadUInt16LittleEndian(group[2..]) != 1)
        {
            throw new InvalidIconException();
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(group[4..]);
        if (count is < 1 or > 64 || group.Length < 6 + (14 * count))
        {
            throw new InvalidIconException();
        }

        var frames = new List<(int Entry, byte[] Data)>();
        long total = 6;
        for (int i = 0; i < count; i++)
        {
            int entry = 6 + (14 * i);
            if (image(BinaryPrimitives.ReadUInt16LittleEndian(group[(entry + 12)..])) is not { Length: > 0 } data)
            {
                continue;
            }

            total += 16 + data.Length;
            if (total > MaxBytes)
            {
                throw new InvalidIconException();
            }

            frames.Add((entry, data));
        }

        if (frames.Count == 0)
        {
            throw new InvalidIconException();
        }

        var result = new byte[total];
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(4), (ushort)frames.Count);
        int offset = 6 + (16 * frames.Count);
        for (int i = 0; i < frames.Count; i++)
        {
            var target = result.AsSpan(6 + (16 * i), 16);
            group.Slice(frames[i].Entry, 8).CopyTo(target);
            BinaryPrimitives.WriteUInt32LittleEndian(target[8..], (uint)frames[i].Data.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(target[12..], (uint)offset);
            frames[i].Data.CopyTo(result.AsSpan(offset));
            offset += frames[i].Data.Length;
        }

        ReadEntries(result);
        return result;
    }

    private static List<IconEntry> ReadEntries(ReadOnlySpan<byte> data)
    {
        if (data.Length < 6 + 16 || data.Length > MaxBytes
            || BinaryPrimitives.ReadUInt16LittleEndian(data) != 0
            || BinaryPrimitives.ReadUInt16LittleEndian(data[2..]) != 1)
        {
            throw new InvalidIconException();
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        if (count is < 1 or > 64 || data.Length < 6 + (16 * count))
        {
            throw new InvalidIconException();
        }

        var entries = new List<IconEntry>();
        for (int i = 0; i < count; i++)
        {
            int entryOffset = 6 + (16 * i);
            var entry = data.Slice(entryOffset, 16);
            int width = entry[0] == 0 ? 256 : entry[0];
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            if (length < 40 || offset < 6 + (16 * count) || (ulong)offset + length > (ulong)data.Length)
            {
                throw new InvalidIconException();
            }

            var image = data.Slice((int)offset, (int)length);
            bool png = image.StartsWith(PngSignature);
            bool bitmap = BinaryPrimitives.ReadUInt32LittleEndian(image) == 40;
            if (!png && !bitmap)
            {
                throw new InvalidIconException();
            }

            entries.Add(new IconEntry(width, BinaryPrimitives.ReadUInt16LittleEndian(entry[6..]), entryOffset, (int)offset, (int)length));
        }

        return entries;
    }

    private readonly record struct IconEntry(int Width, int BitCount, int EntryOffset, int Offset, int Length);

    /// <summary>Packs PNG frames (one per size) into an .ico (PNG-compressed entries, Windows Vista and later).</summary>
    public static byte[] Pack(IReadOnlyList<(int Size, byte[] Png)> frames)
    {
        ArgumentNullException.ThrowIfNull(frames);
        if (frames.Count is 0 or > 64 || frames.Any(f => f.Size is < 1 or > 256 || f.Png is null || !f.Png.AsSpan().StartsWith(PngSignature)))
        {
            throw new ArgumentException("Expected 1 to 64 PNG frames of 1 to 256 pixels.", nameof(frames));
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)frames.Count);
        int offset = 6 + (16 * frames.Count);
        foreach (var (size, png) in frames)
        {
            byte dimension = size >= 256 ? (byte)0 : (byte)size;
            writer.Write(dimension);
            writer.Write(dimension);
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write((uint)png.Length);
            writer.Write((uint)offset);
            offset += png.Length;
        }

        foreach (var (_, png) in frames)
        {
            writer.Write(png);
        }

        writer.Flush();
        return stream.ToArray();
    }
}

/// <summary>Default icon initials: first letters of up to two words ("Contoso Labs" gives "CL").</summary>
public static class ProfileInitials
{
    public const int MaxLength = 3;

    public static string Default(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var letters = name.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.EnumerateRunes().FirstOrDefault(System.Text.Rune.IsLetterOrDigit))
            .Where(rune => rune.Value != 0)
            .Take(2)
            .Select(rune => rune.ToString().ToUpper(CultureInfo.CurrentCulture));
        string result = string.Concat(letters);
        return result.Length == 0 ? "?" : result;
    }

    /// <summary>Trims and limits user input; letters and digits only. Empty means "use the default".</summary>
    public static string Clean(string? input) =>
        new string((input ?? string.Empty).Trim().Where(char.IsLetterOrDigit).Take(MaxLength).ToArray()).ToUpper(CultureInfo.CurrentCulture);
}

public interface IIconService
{
    /// <summary>Where the managed icon of a profile is stored (it may not exist yet).</summary>
    string PathFor(string profileId);

    bool Exists(string profileId);

    /// <summary>Validates and copies a user .ico; the previous managed icon is backed up.</summary>
    string Import(string profileId, string sourcePath);

    /// <summary>Saves a generated icon from PNG frames; the previous managed icon is backed up.</summary>
    string SaveGenerated(string profileId, IReadOnlyList<(int Size, byte[] Png)> frames);
}

/// <summary>
/// Icons in <c>%LOCALAPPDATA%\ChromeURLRouter\icons\&lt;profile id&gt;.ico</c>: outside the versioned app folder, so
/// they survive updates. Writes are atomic; replaced icons go to <c>icons\backup</c>. Icons are never deleted.
/// </summary>
public sealed class IconService : IIconService
{
    private readonly string folder;
    private readonly TimeProvider time;

    public IconService(string folder, TimeProvider time)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        this.folder = Path.GetFullPath(folder);
        this.time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public string PathFor(string profileId)
    {
        if (!ProfileIds.IsKnownFormat(profileId))
        {
            throw new ArgumentException("Unknown profile ID.", nameof(profileId));
        }

        return Path.Combine(folder, profileId + ".ico");
    }

    public bool Exists(string profileId) => File.Exists(PathFor(profileId));

    public string Import(string profileId, string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var info = new FileInfo(sourcePath);
        if (!info.Exists || info.Length > IcoFile.MaxBytes)
        {
            throw new InvalidIconException();
        }

        byte[] data = File.ReadAllBytes(sourcePath);
        IcoFile.Validate(data);
        return Store(profileId, data);
    }

    public string SaveGenerated(string profileId, IReadOnlyList<(int Size, byte[] Png)> frames)
    {
        byte[] data = IcoFile.Pack(frames);
        IcoFile.Validate(data);
        return Store(profileId, data);
    }

    private string Store(string profileId, byte[] data)
    {
        string target = PathFor(profileId);
        Directory.CreateDirectory(folder);
        if (File.Exists(target))
        {
            if (File.ReadAllBytes(target).AsSpan().SequenceEqual(data))
            {
                return target;
            }

            string backupFolder = Path.Combine(folder, "backup");
            Directory.CreateDirectory(backupFolder);
            File.Copy(target, Path.Combine(backupFolder, profileId + "." + time.GetLocalNow().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".ico"));
        }

        string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, data);
            FileRetry.Run(() => File.Move(temporary, target, overwrite: true));
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }

        return target;
    }
}

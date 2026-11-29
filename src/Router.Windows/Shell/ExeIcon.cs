using System.Runtime.InteropServices;

namespace ChromeUrlRouter.Windows.Shell;

/// <summary>
/// The icon of an executable as Windows shows it for the file: its first icon group. Used for the Personal profile
/// with the trusted chrome.exe, so no Chrome logo ships with ShiftGate. The file is mapped as an image resource only
/// (LOAD_LIBRARY_AS_DATAFILE | LOAD_LIBRARY_AS_IMAGE_RESOURCE): none of its code runs, and the module handle, the only
/// handle that needs releasing (resource handles belong to the module), is freed before returning.
/// Reads the file, so callers run it off the UI thread.
/// </summary>
public static unsafe partial class ExeIcon
{
    private const uint LoadLibraryAsDatafile = 0x00000002;
    private const uint LoadLibraryAsImageResource = 0x00000020;
    private static readonly IntPtr RtIcon = 3;
    private static readonly IntPtr RtGroupIcon = 14;

    /// <summary>The frame of the executable's icon for <paramref name="pixels"/>, or null on any failure.</summary>
    public static IconFrame? Load(string path, int pixels)
    {
        try
        {
            // Stamp first: if the file is replaced while it is read, the stamp no longer matches and the icon is read again.
            if (string.IsNullOrWhiteSpace(path) || IconStamp.Of(path) is not { } stamp)
            {
                return null;
            }

            return ReadIcon(path) is { } ico ? new IconFrame(IcoFile.SelectFrame(ico, pixels), path, stamp) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static byte[]? ReadIcon(string path)
    {
        IntPtr module = LoadLibraryExW(path, IntPtr.Zero, LoadLibraryAsDatafile | LoadLibraryAsImageResource);
        if (module == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var first = new FirstName();
            var handle = GCHandle.Alloc(first);
            try
            {
                // Returns false once the callback stops after the first name; the result is in `first`.
                EnumResourceNamesW(module, RtGroupIcon, &OnName, GCHandle.ToIntPtr(handle));
            }
            finally
            {
                handle.Free();
            }

            byte[]? group = first.Name is { } name ? ReadResource(module, name, RtGroupIcon)
                : first.Id is { } id ? ReadResource(module, id, RtGroupIcon)
                : null;
            return group is null ? null : IcoFile.FromGroupIcon(group, iconId => ReadResource(module, iconId, RtIcon));
        }
        finally
        {
            FreeLibrary(module);
        }
    }

    private static byte[]? ReadResource(IntPtr module, string name, IntPtr type)
    {
        fixed (char* chars = name)
        {
            return ReadResource(module, (IntPtr)chars, type);
        }
    }

    private static byte[]? ReadResource(IntPtr module, int id, IntPtr type) => ReadResource(module, (IntPtr)id, type);

    private static byte[]? ReadResource(IntPtr module, IntPtr name, IntPtr type)
    {
        IntPtr info = FindResourceW(module, name, type);
        if (info == IntPtr.Zero)
        {
            return null;
        }

        uint size = SizeofResource(module, info);
        IntPtr loaded = size is 0 or > IcoFile.MaxBytes ? IntPtr.Zero : LoadResource(module, info);
        IntPtr data = loaded == IntPtr.Zero ? IntPtr.Zero : LockResource(loaded);
        if (data == IntPtr.Zero)
        {
            return null;
        }

        var bytes = new byte[size];
        Marshal.Copy(data, bytes, 0, (int)size);
        return bytes;
    }

    /// <summary>Takes the first icon group name and stops the enumeration. Names are copied: they are valid only here.</summary>
    [UnmanagedCallersOnly]
    private static int OnName(IntPtr module, IntPtr type, IntPtr name, IntPtr state)
    {
        try
        {
            if (GCHandle.FromIntPtr(state).Target is FirstName first)
            {
                if ((nuint)name >> 16 == 0)
                {
                    first.Id = (int)(nuint)name;
                }
                else
                {
                    first.Name = Marshal.PtrToStringUni(name);
                }
            }
        }
        catch (InvalidOperationException)
        {
        }

        return 0;
    }

    private sealed class FirstName
    {
        public string? Name { get; set; }

        public int? Id { get; set; }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "LoadLibraryExW", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr LoadLibraryExW(string fileName, IntPtr file, uint flags);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FreeLibrary(IntPtr module);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumResourceNamesW(IntPtr module, IntPtr type, delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, int> callback, IntPtr state);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr FindResourceW(IntPtr module, IntPtr name, IntPtr type);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint SizeofResource(IntPtr module, IntPtr resource);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr LoadResource(IntPtr module, IntPtr resource);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr LockResource(IntPtr data);
}

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace ChromeUrlRouter.Windows.Shell.Interop;

// Source-generated COM (Native AOT compatible): [ComImport] interop is not available under AOT.
// Method order follows the Windows SDK headers (ShObjIdl_core.h, ObjIdl.h, propsys.h); it must not change.

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("000214F9-0000-0000-C000-000000000046")]
internal unsafe partial interface IShellLinkW
{
    void GetPath(char* file, int fileLength, IntPtr findData, uint flags);

    void GetIDList(out IntPtr idList);

    void SetIDList(IntPtr idList);

    void GetDescription(char* name, int nameLength);

    void SetDescription(string name);

    void GetWorkingDirectory(char* directory, int directoryLength);

    void SetWorkingDirectory(string directory);

    void GetArguments(char* arguments, int argumentsLength);

    void SetArguments(string arguments);

    void GetHotkey(out ushort hotkey);

    void SetHotkey(ushort hotkey);

    void GetShowCmd(out int showCommand);

    void SetShowCmd(int showCommand);

    void GetIconLocation(char* iconPath, int iconPathLength, out int iconIndex);

    void SetIconLocation(string iconPath, int iconIndex);

    void SetRelativePath(string relativePath, uint reserved);

    void Resolve(IntPtr window, uint flags);

    void SetPath(string file);
}

[GeneratedComInterface]
[Guid("0000010C-0000-0000-C000-000000000046")]
internal partial interface IPersist
{
    void GetClassID(out Guid classId);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("0000010B-0000-0000-C000-000000000046")]
internal partial interface IPersistFile : IPersist
{
    [PreserveSig]
    int IsDirty();

    void Load(string fileName, uint mode);

    void Save(string? fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);

    void SaveCompleted(string fileName);

    void GetCurFile(out IntPtr fileName);
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey
{
    public Guid FormatId;
    public uint PropertyId;

    /// <summary>System.AppUserModel.ID: {9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3}, 5.</summary>
    public static PropertyKey AppUserModelId => new() { FormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), PropertyId = 5 };
}

/// <summary>PROPVARIANT (24 bytes on x64). Only VT_EMPTY and VT_LPWSTR are used.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PropVariant
{
    public const ushort VtEmpty = 0;
    public const ushort VtLpwstr = 31;

    public ushort VarType;
    public ushort Reserved1;
    public ushort Reserved2;
    public ushort Reserved3;
    public IntPtr Pointer;
    public IntPtr Pointer2;
}

[GeneratedComInterface]
[Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
internal partial interface IPropertyStore
{
    void GetCount(out uint count);

    void GetAt(uint index, out PropertyKey key);

    void GetValue(in PropertyKey key, out PropVariant value);

    void SetValue(in PropertyKey key, in PropVariant value);

    void Commit();
}

internal static partial class ShellNative
{
    public static readonly Guid ShellLinkClassId = new("00021401-0000-0000-C000-000000000046");

    private const uint ClsctxInprocServer = 0x1;

    private static readonly StrategyBasedComWrappers Wrappers = new();

    /// <summary>Creates a COM object; the caller releases it with <see cref="Release"/>.</summary>
    public static object Create(Guid classId)
    {
        Guid unknown = new("00000000-0000-0000-C000-000000000046");
        int hr = CoCreateInstance(classId, IntPtr.Zero, ClsctxInprocServer, unknown, out IntPtr pointer);
        Marshal.ThrowExceptionForHR(hr);
        try
        {
            return Wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    /// <summary>Property store of a window (read only here: identities of other windows are never changed).</summary>
    public static IPropertyStore? WindowPropertyStore(IntPtr window, out object? owner)
    {
        owner = null;
        Guid iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window, iid, out IntPtr pointer) < 0 || pointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            owner = Wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance);
            return (IPropertyStore)owner;
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    public static void Release(object? comObject)
    {
        if (comObject is ComObject com)
        {
            com.FinalRelease();
        }
    }

    public static string? ReadString(IPropertyStore store, PropertyKey key)
    {
        store.GetValue(key, out var value);
        try
        {
            return value.VarType == PropVariant.VtLpwstr && value.Pointer != IntPtr.Zero ? Marshal.PtrToStringUni(value.Pointer) : null;
        }
        finally
        {
            _ = PropVariantClear(ref value);
        }
    }

    public static void WriteString(IPropertyStore store, PropertyKey key, string text)
    {
        var value = new PropVariant { VarType = PropVariant.VtLpwstr, Pointer = Marshal.StringToCoTaskMemUni(text) };
        try
        {
            store.SetValue(key, value);
        }
        finally
        {
            _ = PropVariantClear(ref value);
        }
    }

    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CoCreateInstance(in Guid classId, IntPtr outer, uint context, in Guid interfaceId, out IntPtr pointer);

    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int PropVariantClear(ref PropVariant value);

    [LibraryImport("shell32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SHGetPropertyStoreForWindow(IntPtr window, in Guid interfaceId, out IntPtr store);
}

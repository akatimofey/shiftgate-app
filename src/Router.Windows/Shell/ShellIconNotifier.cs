using System.Runtime.InteropServices;

namespace ChromeUrlRouter.Windows.Shell;

/// <summary>Tells the Windows shell that an icon file changed in place; injected so tests never notify the real shell.</summary>
public interface IShellIconNotifier
{
    /// <summary>The icon file was rewritten at the same path; <paramref name="shortcuts"/> use it.</summary>
    void IconChanged(string iconPath, IReadOnlyList<string> shortcuts);
}

/// <summary>
/// Targeted refresh of one icon: updates the shell's cached image of the icon file (SHUpdateImage with the cached
/// image index) and reports the file and its shortcuts as updated items (SHChangeNotify SHCNE_UPDATEITEM). No global
/// icon cache reset, no association change broadcast, no Explorer restart; shortcut files are not written.
/// </summary>
public sealed partial class ShellIconNotifier : IShellIconNotifier
{
    private const int ShcneUpdateItem = 0x00002000;
    private const uint ShcnfPathW = 0x0005;
    private const uint ShcnfFlushNoWait = 0x3000;

    public void IconChanged(string iconPath, IReadOnlyList<string> shortcuts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(iconPath);
        ArgumentNullException.ThrowIfNull(shortcuts);
        int imageIndex = Shell_GetCachedImageIndexW(iconPath, 0, 0);
        if (imageIndex >= 0)
        {
            SHUpdateImageW(iconPath, 0, 0, imageIndex);
        }

        SHChangeNotify(ShcneUpdateItem, ShcnfPathW | ShcnfFlushNoWait, iconPath, IntPtr.Zero);
        foreach (string shortcut in shortcuts)
        {
            SHChangeNotify(ShcneUpdateItem, ShcnfPathW | ShcnfFlushNoWait, shortcut, IntPtr.Zero);
        }
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Shell_GetCachedImageIndexW(string iconPath, int iconIndex, uint flags);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void SHUpdateImageW(string hashItem, int index, uint flags, int imageIndex);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void SHChangeNotify(int eventId, uint flags, string item1, IntPtr item2);
}

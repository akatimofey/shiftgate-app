using System.Runtime.InteropServices;
using ChromeUrlRouter.Windows.Shell.Interop;

namespace ChromeUrlRouter.Windows.Shell;

/// <summary>Reads and writes one .lnk file. Replaceable in tests.</summary>
public interface IShortcutFile
{
    /// <summary>Null when the file does not exist or is not a readable shortcut.</summary>
    ShortcutInfo? Read(string path);

    /// <summary>Writes a new shortcut file at <paramref name="path"/> (overwrites).</summary>
    void Write(string path, ShortcutSpec spec);
}

/// <summary>
/// .lnk access through the Windows Shell Link object (IShellLinkW, IPersistFile, IPropertyStore), the method proven
/// by the earlier setup scripts: target, arguments, folder, description and icon, then System.AppUserModel.ID written
/// through the link's property store, Commit, Save. Every COM object is released in finally.
/// </summary>
public sealed class ShellLinkFile : IShortcutFile
{
    private const uint ReadOnlyMode = 0; // STGM_READ
    private const int TextBuffer = 32 * 1024; // arguments can be longer than MAX_PATH

    public unsafe ShortcutInfo? Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            return null;
        }

        object link = ShellNative.Create(ShellNative.ShellLinkClassId);
        try
        {
            ((IPersistFile)link).Load(path, ReadOnlyMode);
            var shell = (IShellLinkW)link;
            char[] buffer = new char[TextBuffer];
            fixed (char* text = buffer)
            {
                shell.GetPath(text, TextBuffer, IntPtr.Zero, 0x4); // SLGP_RAWPATH
                string target = new(text);
                shell.GetArguments(text, TextBuffer);
                string arguments = new(text);
                shell.GetWorkingDirectory(text, TextBuffer);
                string folder = new(text);
                shell.GetDescription(text, TextBuffer);
                string description = new(text);
                shell.GetIconLocation(text, TextBuffer, out int iconIndex);
                string icon = new(text);
                string? id = ShellNative.ReadString((IPropertyStore)link, PropertyKey.AppUserModelId);
                return new ShortcutInfo(target, arguments, folder, icon, iconIndex, description, id);
            }
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            ShellNative.Release(link);
        }
    }

    public void Write(string path, ShortcutSpec spec)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(spec);
        object link = ShellNative.Create(ShellNative.ShellLinkClassId);
        try
        {
            var shell = (IShellLinkW)link;
            shell.SetPath(spec.TargetPath);
            shell.SetArguments(spec.Arguments);
            shell.SetWorkingDirectory(spec.WorkingDirectory);
            shell.SetDescription(spec.Description);
            shell.SetIconLocation(spec.IconPath, 0);
            var store = (IPropertyStore)link;
            ShellNative.WriteString(store, PropertyKey.AppUserModelId, spec.AppUserModelId);
            store.Commit();
            ((IPersistFile)link).Save(path, true);
        }
        finally
        {
            ShellNative.Release(link);
        }
    }
}

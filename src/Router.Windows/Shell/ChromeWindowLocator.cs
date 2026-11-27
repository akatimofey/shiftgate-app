using System.Diagnostics;
using System.Runtime.InteropServices;
using ChromeUrlRouter.Windows.Shell.Interop;

namespace ChromeUrlRouter.Windows.Shell;

public enum WindowSearchStatus
{
    /// <summary>A browser process of this environment with exactly one window identity was confirmed.</summary>
    Found,

    /// <summary>No browser process with exactly this user-data-dir was confirmed.</summary>
    NotRunning,

    /// <summary>The process is confirmed but has no visible browser window yet.</summary>
    NoWindow,

    /// <summary>The environment's windows report different identities; nothing is guessed.</summary>
    AmbiguousIdentity,
}

/// <param name="ProcessId">The confirmed browser process.</param>
/// <param name="StartTimeUtc">Its start time (with the PID it identifies the process across checks).</param>
/// <param name="AppUserModelId">The identity read from its real window.</param>
public sealed record ChromeWindowResult(WindowSearchStatus Status, int ProcessId, DateTime StartTimeUtc, string? AppUserModelId);

public interface IChromeWindowLocator
{
    /// <summary>One look, no waiting.</summary>
    ChromeWindowResult Find(string chromePath, string dataDirectory);

    /// <summary>Repeats <see cref="Find"/> until <see cref="WindowSearchStatus.Found"/>, ambiguity or the timeout.</summary>
    Task<ChromeWindowResult> WaitAsync(string chromePath, string dataDirectory, TimeSpan timeout, CancellationToken cancellation);

    /// <summary>Identities of the personal (default user-data-dir) Chrome windows that are open now.</summary>
    IReadOnlyCollection<string> PersonalWindowIds(string chromePath);
}

/// <summary>
/// Finds the real main window of one Chrome environment with layered checks, never by window title or by assumption:
/// 1. candidate from Chrome's single-instance message window, whose name is the user-data-dir (Chromium internal,
///    used only as a hint); 2. otherwise every running chrome.exe; 3. each candidate must be the verified chrome.exe,
///    a browser process (no --type) whose command line has exactly one --user-data-dir equal to this environment;
///    4. its visible top-level browser windows must report one System.AppUserModel.ID. Other windows are only read.
/// </summary>
public sealed partial class ChromeWindowLocator : IChromeWindowLocator
{
    private const string MessageWindowClass = "Chrome_MessageWindow";
    private const string BrowserWindowClass = "Chrome_WidgetWin_1";
    private static readonly IntPtr MessageOnlyParent = new(-3);

    private readonly IProcessCommandLineReader reader;
    private readonly Func<IEnumerable<int>> chromeProcessIds;

    public ChromeWindowLocator(IProcessCommandLineReader reader, Func<IEnumerable<int>>? chromeProcessIds = null)
    {
        this.reader = reader ?? throw new ArgumentNullException(nameof(reader));
        this.chromeProcessIds = chromeProcessIds ?? AllChromeProcessIds;
    }

    public static ChromeWindowLocator CreateDefault() => new(new NtProcessCommandLineReader());

    public ChromeWindowResult Find(string chromePath, string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chromePath);
        string expected = ChromeCommandLine.NormalizeDirectory(dataDirectory) ?? throw new ArgumentException("The data directory must be absolute.", nameof(dataDirectory));

        var candidates = new List<int>();
        int hinted = MessageWindowProcess(expected);
        if (hinted > 0)
        {
            candidates.Add(hinted);
        }

        candidates.AddRange(chromeProcessIds().Where(id => id != hinted));
        foreach (int processId in candidates)
        {
            if (reader.Read(processId) is { } snapshot && IsBrowserOf(snapshot, chromePath, expected))
            {
                var ids = WindowIds(snapshot.ProcessId);
                var status = ids.Count == 0 ? WindowSearchStatus.NoWindow : ids.Count == 1 ? WindowSearchStatus.Found : WindowSearchStatus.AmbiguousIdentity;
                return new ChromeWindowResult(status, snapshot.ProcessId, snapshot.StartTimeUtc, ids.Count == 1 ? ids.First() : null);
            }
        }

        return new ChromeWindowResult(WindowSearchStatus.NotRunning, 0, default, null);
    }

    public async Task<ChromeWindowResult> WaitAsync(string chromePath, string dataDirectory, TimeSpan timeout, CancellationToken cancellation)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var result = Find(chromePath, dataDirectory);
            if (result.Status is WindowSearchStatus.Found or WindowSearchStatus.AmbiguousIdentity || DateTime.UtcNow >= deadline)
            {
                return result;
            }

            await Task.Delay(500, cancellation).ConfigureAwait(false);
        }
    }

    public IReadOnlyCollection<string> PersonalWindowIds(string chromePath)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (int processId in chromeProcessIds())
        {
            if (reader.Read(processId) is { } snapshot && IsChrome(snapshot, chromePath))
            {
                var arguments = ChromeCommandLine.Parse(CommandLineArguments.SplitCommandLine(snapshot.CommandLine).Arguments);
                if (!arguments.Any(a => a.SwitchName is "type" or "user-data-dir"))
                {
                    ids.UnionWith(WindowIds(processId));
                }
            }
        }

        return ids;
    }

    /// <summary>The verified chrome.exe, a browser process (no --type), exactly one matching --user-data-dir.</summary>
    internal static bool IsBrowserOf(ProcessSnapshot snapshot, string chromePath, string normalizedDataDirectory)
    {
        if (!IsChrome(snapshot, chromePath))
        {
            return false;
        }

        var arguments = ChromeCommandLine.Parse(CommandLineArguments.SplitCommandLine(snapshot.CommandLine).Arguments);
        if (arguments.Any(a => a.SwitchName == "type"))
        {
            return false;
        }

        var directories = arguments.Where(a => a.SwitchName == "user-data-dir").ToArray();
        return directories.Length == 1
            && string.Equals(ChromeCommandLine.NormalizeDirectory(directories[0].Value), normalizedDataDirectory, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsChrome(ProcessSnapshot snapshot, string chromePath) =>
        string.Equals(Path.GetFullPath(snapshot.ImagePath), Path.GetFullPath(chromePath), StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<int> AllChromeProcessIds()
    {
        var processes = Process.GetProcessesByName("chrome");
        try
        {
            return processes.Select(p => p.Id).ToArray();
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    private static int MessageWindowProcess(string dataDirectory)
    {
        IntPtr window = FindWindowExW(MessageOnlyParent, IntPtr.Zero, MessageWindowClass, dataDirectory);
        return window != IntPtr.Zero && GetWindowThreadProcessId(window, out uint processId) != 0 ? (int)processId : 0;
    }

    /// <summary>Identities of the visible top-level browser windows of one process.</summary>
    private static HashSet<string> WindowIds(int processId)
    {
        var windows = new List<IntPtr>();
        var handle = GCHandle.Alloc(windows);
        try
        {
            unsafe
            {
                EnumWindows(&CollectWindow, GCHandle.ToIntPtr(handle));
            }
        }
        finally
        {
            handle.Free();
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (IntPtr window in windows)
        {
            if (GetWindowThreadProcessId(window, out uint owner) == 0 || owner != processId || !IsWindowVisible(window)
                || GetWindowTextLengthW(window) == 0 || ClassName(window) != BrowserWindowClass
                || (GetWindowLongW(window, -20) & 0x80) != 0) // WS_EX_TOOLWINDOW
            {
                continue;
            }

            var store = ShellNative.WindowPropertyStore(window, out object? owner2);
            try
            {
                if (store is not null && ShellNative.ReadString(store, PropertyKey.AppUserModelId) is { Length: > 0 } id)
                {
                    ids.Add(id);
                }
            }
            catch (COMException)
            {
                // Window closed while reading; ignored.
            }
            finally
            {
                ShellNative.Release(owner2);
            }
        }

        return ids;
    }

    [UnmanagedCallersOnly]
    private static int CollectWindow(IntPtr window, IntPtr state)
    {
        ((List<IntPtr>)GCHandle.FromIntPtr(state).Target!).Add(window);
        return 1;
    }

    private static unsafe string ClassName(IntPtr window)
    {
        char* buffer = stackalloc char[64];
        int length = GetClassNameW(window, buffer, 64);
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr FindWindowExW(IntPtr parent, IntPtr after, string className, string windowName);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumWindows(delegate* unmanaged<IntPtr, IntPtr, int> callback, IntPtr state);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetWindowTextLengthW(IntPtr window);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial int GetClassNameW(IntPtr window, char* className, int maxCount);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetWindowLongW(IntPtr window, int index);
}

public enum IdentityCheck
{
    Accepted,
    Missing,

    /// <summary>Equal to the personal Chrome identity: the environment is not isolated.</summary>
    SameAsPersonal,

    /// <summary>Already used by another registered environment.</summary>
    UsedByAnotherEnvironment,
}

/// <summary>
/// Accepts a window identity for an environment only when it is not the personal Chrome identity (the plain "Chrome"
/// and every identity read from personal windows or Chrome's own shortcuts) and no other environment uses it.
/// </summary>
public static class AppUserModelIdValidator
{
    public const string ChromeDefault = "Chrome";

    public static IdentityCheck Check(string? candidate, IEnumerable<string> personalIds, IEnumerable<string> otherEnvironmentIds)
    {
        ArgumentNullException.ThrowIfNull(personalIds);
        ArgumentNullException.ThrowIfNull(otherEnvironmentIds);
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return IdentityCheck.Missing;
        }

        if (string.Equals(candidate, ChromeDefault, StringComparison.OrdinalIgnoreCase) || personalIds.Contains(candidate, StringComparer.OrdinalIgnoreCase))
        {
            return IdentityCheck.SameAsPersonal;
        }

        return otherEnvironmentIds.Contains(candidate, StringComparer.OrdinalIgnoreCase) ? IdentityCheck.UsedByAnotherEnvironment : IdentityCheck.Accepted;
    }
}

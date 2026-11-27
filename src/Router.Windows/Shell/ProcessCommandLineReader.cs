using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ChromeUrlRouter.Windows.Shell;

/// <summary>
/// One consistent snapshot of a process, read through a single open handle (the handle keeps the process object
/// alive, so a reused PID cannot mix two processes). Never logged or stored: the command line can contain URLs.
/// </summary>
public sealed record ProcessSnapshot(int ProcessId, string ImagePath, string CommandLine, DateTime StartTimeUtc);

/// <summary>Reads another process's image path and command line. Null when it cannot be read.</summary>
public interface IProcessCommandLineReader
{
    ProcessSnapshot? Read(int processId);
}

/// <summary>
/// Implementation over NtQueryInformationProcess(ProcessCommandLineInformation, class 60, Windows 8.1+) with
/// PROCESS_QUERY_LIMITED_INFORMATION. Microsoft documents this function as subject to change, so it is isolated here:
/// a missing entry point, access denied, an exited process or any other failure gives null and the caller falls
/// back or refuses; nothing is guessed.
/// </summary>
public sealed partial class NtProcessCommandLineReader : IProcessCommandLineReader
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ProcessCommandLineInformation = 60;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
    private const int StatusBufferOverflow = unchecked((int)0x80000005);
    private const int StatusBufferTooSmall = unchecked((int)0xC0000023);
    private const int MaxCommandLineBytes = 1024 * 1024;

    private static bool unavailable;

    public ProcessSnapshot? Read(int processId)
    {
        if (unavailable || processId <= 4)
        {
            return null;
        }

        using var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle.IsInvalid)
        {
            return null;
        }

        try
        {
            string? image = ImagePath(handle);
            string? commandLine = CommandLine(handle);
            if (image is null || commandLine is null || !GetProcessTimes(handle, out long created, out _, out _, out _))
            {
                return null;
            }

            return new ProcessSnapshot(processId, image, commandLine, DateTime.FromFileTimeUtc(created));
        }
        catch (EntryPointNotFoundException)
        {
            unavailable = true;
            return null;
        }
    }

    private static unsafe string? ImagePath(SafeProcessHandle handle)
    {
        char[] buffer = new char[32 * 1024];
        int length = buffer.Length;
        fixed (char* text = buffer)
        {
            return QueryFullProcessImageNameW(handle, 0, text, ref length) ? new string(text, 0, length) : null;
        }
    }

    private static unsafe string? CommandLine(SafeProcessHandle handle)
    {
        int size = 4096;
        while (size <= MaxCommandLineBytes)
        {
            byte[] buffer = new byte[size];
            fixed (byte* data = buffer)
            {
                int status = NtQueryInformationProcess(handle, ProcessCommandLineInformation, data, size, out int needed);
                if (status is StatusInfoLengthMismatch or StatusBufferOverflow or StatusBufferTooSmall)
                {
                    size = Math.Max(needed, size * 2);
                    continue;
                }

                if (status < 0)
                {
                    return null;
                }

                // UNICODE_STRING { USHORT Length; USHORT MaximumLength; PWSTR Buffer; } followed by the text.
                var unicode = (UnicodeString*)data;
                if (unicode->Buffer == IntPtr.Zero || unicode->Length == 0)
                {
                    return string.Empty;
                }

                long start = (byte*)unicode->Buffer - data;
                if (start < 0 || start + unicode->Length > size)
                {
                    return null;
                }

                return new string((char*)unicode->Buffer, 0, unicode->Length / 2);
            }
        }

        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int processId);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, char* name, ref int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(SafeProcessHandle process, out long creation, out long exit, out long kernel, out long user);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial int NtQueryInformationProcess(SafeProcessHandle process, int informationClass, byte* information, int length, out int returnLength);

}

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace ChromeUrlRouter.Windows.History;

/// <summary>Encrypts and decrypts history files. Replaceable in tests.</summary>
public interface IDataProtector
{
    byte[] Protect(byte[] plaintext);

    /// <exception cref="CryptographicDataException">The data cannot be decrypted (other user, other machine, damaged).</exception>
    byte[] Unprotect(byte[] protectedData);
}

/// <summary>Data that could not be decrypted. Never carries the data itself.</summary>
public sealed class CryptographicDataException : Exception
{
    public CryptographicDataException()
        : base("The history data could not be decrypted.")
    {
    }

    public CryptographicDataException(string message)
        : base(message)
    {
    }

    public CryptographicDataException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Windows DPAPI for the current user (CryptProtectData without CRYPTPROTECT_LOCAL_MACHINE), with an application
/// specific entropy so other DPAPI users of the same account cannot decrypt the files by accident. No UI, no
/// network. P/Invoke instead of the System.Security.Cryptography.ProtectedData package: one call each, no extra
/// dependency, AOT compatible.
/// </summary>
public sealed class DpapiProtector : IDataProtector
{
    private const int CryptProtectUiForbidden = 0x1;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ChromeURLRouter.LinkHistory.v1");

    public byte[] Protect(byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        return Transform(plaintext, protect: true);
    }

    public byte[] Unprotect(byte[] protectedData)
    {
        ArgumentNullException.ThrowIfNull(protectedData);
        return Transform(protectedData, protect: false);
    }

    private static byte[] Transform(byte[] input, bool protect)
    {
        var inputHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        var entropyHandle = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
        var output = default(DataBlob);
        try
        {
            var inBlob = new DataBlob { Size = input.Length, Data = inputHandle.AddrOfPinnedObject() };
            var entropyBlob = new DataBlob { Size = Entropy.Length, Data = entropyHandle.AddrOfPinnedObject() };
            bool ok = protect
                ? CryptProtectData(ref inBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output);
            if (!ok)
            {
                var error = new Win32Exception(Marshal.GetLastPInvokeError());
                if (protect)
                {
                    throw new IOException("The history could not be encrypted.", error);
                }

                throw new CryptographicDataException("The history data could not be decrypted.", error);
            }

            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            return result;
        }
        finally
        {
            if (output.Data != IntPtr.Zero)
            {
                // Plaintext from CryptUnprotectData is wiped before the buffer is released.
                for (int i = 0; i < output.Size; i++)
                {
                    Marshal.WriteByte(output.Data, i, 0);
                }

                _ = LocalFree(output.Data);
            }

            inputHandle.Free();
            entropyHandle.Free();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr LocalFree(IntPtr memory);
}

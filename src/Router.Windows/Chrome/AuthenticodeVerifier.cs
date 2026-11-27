using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace ChromeUrlRouter.Windows.Chrome;

/// <summary>Decides whether an executable is a genuine, signed Google Chrome binary.</summary>
public interface ISignatureVerifier
{
    bool IsTrustedChrome(string path);
}

/// <summary>
/// F1: the file must carry a valid embedded Authenticode signature (WinVerifyTrust, trusted root) whose signer is
/// <c>CN=Google LLC, O=Google LLC</c>. Offline by design: revocation is not checked and URL retrieval is limited to
/// the local cache, so verification never makes network requests (docs/architecture.md).
/// Residual risk: a file replaced between verification and launch (requires write access to the Chrome folder).
/// </summary>
public sealed class AuthenticodeVerifier : ISignatureVerifier
{
    public const string ExpectedPublisher = "Google LLC";

    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    public bool IsTrustedChrome(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        return HasTrustedEmbeddedSignature(path) && IsExpectedPublisher(path);
    }

    private static bool IsExpectedPublisher(string path)
    {
#pragma warning disable SYSLIB0057 // Reads the embedded signer; WinVerifyTrust has already checked trust.
        return IsExpectedPublisher(() => X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
    }

    internal static bool IsExpectedPublisher(Func<X509Certificate> readSigner)
    {
        try
        {
            using var certificate = readSigner();
#pragma warning disable SYSLIB0057 // Reads the signer of an Authenticode-signed file; trust itself is established by WinVerifyTrust.
            using var signer = new X509Certificate2(certificate);
#pragma warning restore SYSLIB0057
            string? organization = signer.SubjectName.EnumerateRelativeDistinguishedNames()
                .Where(rdn => rdn.GetSingleElementType().Value == "2.5.4.10")
                .Select(rdn => rdn.GetSingleElementValue())
                .FirstOrDefault();
            return signer.GetNameInfo(X509NameType.SimpleName, forIssuer: false) == ExpectedPublisher
                && organization == ExpectedPublisher;
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool HasTrustedEmbeddedSignature(string path)
    {
        IntPtr filePath = Marshal.StringToHGlobalUni(path);
        IntPtr fileInfo = IntPtr.Zero;
        try
        {
            var file = new NativeMethods.WinTrustFileInfo
            {
                StructSize = (uint)Marshal.SizeOf<NativeMethods.WinTrustFileInfo>(),
                FilePath = filePath,
            };
            fileInfo = Marshal.AllocHGlobal(Marshal.SizeOf<NativeMethods.WinTrustFileInfo>());
            Marshal.StructureToPtr(file, fileInfo, fDeleteOld: false);

            var data = new NativeMethods.WinTrustData
            {
                StructSize = (uint)Marshal.SizeOf<NativeMethods.WinTrustData>(),
                UIChoice = NativeMethods.WtdUiNone,
                RevocationChecks = NativeMethods.WtdRevokeNone,
                UnionChoice = NativeMethods.WtdChoiceFile,
                File = fileInfo,
                StateAction = NativeMethods.WtdStateActionVerify,
                ProvFlags = NativeMethods.WtdCacheOnlyUrlRetrieval | NativeMethods.WtdRevocationCheckNone,
            };

            Guid action = GenericVerifyV2;
            int result = NativeMethods.WinVerifyTrust(NativeMethods.InvalidHandle, ref action, ref data);

            data.StateAction = NativeMethods.WtdStateActionClose;
            _ = NativeMethods.WinVerifyTrust(NativeMethods.InvalidHandle, ref action, ref data);
            return result == 0;
        }
        finally
        {
            if (fileInfo != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(fileInfo);
            }

            Marshal.FreeHGlobal(filePath);
        }
    }

    private static class NativeMethods
    {
        public const uint WtdUiNone = 2;
        public const uint WtdRevokeNone = 0;
        public const uint WtdChoiceFile = 1;
        public const uint WtdStateActionVerify = 1;
        public const uint WtdStateActionClose = 2;
        public const uint WtdRevocationCheckNone = 0x10;
        public const uint WtdCacheOnlyUrlRetrieval = 0x1000;

        public static readonly IntPtr InvalidHandle = new(-1);

        [StructLayout(LayoutKind.Sequential)]
        public struct WinTrustFileInfo
        {
            public uint StructSize;
            public IntPtr FilePath;
            public IntPtr FileHandle;
            public IntPtr KnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WinTrustData
        {
            public uint StructSize;
            public IntPtr PolicyCallbackData;
            public IntPtr SipClientData;
            public uint UIChoice;
            public uint RevocationChecks;
            public uint UnionChoice;
            public IntPtr File;
            public uint StateAction;
            public IntPtr StateData;
            public IntPtr UrlReference;
            public uint ProvFlags;
            public uint UIContext;
            public IntPtr SignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int WinVerifyTrust(IntPtr hwnd, ref Guid actionId, ref WinTrustData data);
    }
}

using ChromeUrlRouter.Windows.Chrome;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32;

namespace ChromeUrlRouter.Windows.Tests;

public sealed class ChromeLocatorTests
{
    internal sealed class FakeRegistry : IRegistryReader
    {
        public Dictionary<(RegistryHive, RegistryView, string, string?), object?> Values { get; } = [];

        public void SetAppPath(RegistryHive hive, RegistryView view, string? value) =>
            Values[(hive, view, ChromeLocator.AppPathsKey, null)] = value;

        public object? ReadValue(RegistryHive hive, RegistryView view, string subKey, string? valueName) =>
            Values.GetValueOrDefault((hive, view, subKey, valueName));
    }

    private sealed class FakeVerifier(params string[] trusted) : ISignatureVerifier
    {
        public List<string> Checked { get; } = [];

        public bool IsTrustedChrome(string path)
        {
            Checked.Add(path);
            return trusted.Contains(path, StringComparer.OrdinalIgnoreCase);
        }
    }

    private static readonly Dictionary<string, string?> Environment = new()
    {
        ["ProgramW6432"] = @"C:\PF64",
        ["ProgramFiles"] = @"C:\PF",
        ["ProgramFiles(x86)"] = @"C:\PF86",
    };

    private static ChromeLocator Create(FakeRegistry registry, string[] existingFiles, string[]? trustedFiles = null) =>
        new(
            registry,
            name => Environment.GetValueOrDefault(name),
            @"C:\Local",
            path => existingFiles.Contains(path, StringComparer.OrdinalIgnoreCase),
            new FakeVerifier(trustedFiles ?? existingFiles));

    [Fact]
    public void MachineWideLocationsComeBeforePerUserLocations()
    {
        var registry = new FakeRegistry();
        registry.SetAppPath(RegistryHive.CurrentUser, RegistryView.Registry64, "cu64");
        registry.SetAppPath(RegistryHive.CurrentUser, RegistryView.Registry32, "cu32");
        registry.SetAppPath(RegistryHive.LocalMachine, RegistryView.Registry64, "lm64");
        registry.SetAppPath(RegistryHive.LocalMachine, RegistryView.Registry32, "lm32");

        Assert.Equal(
            [
                "lm64", "lm32",
                @"C:\PF64\Google\Chrome\Application\chrome.exe",
                @"C:\PF\Google\Chrome\Application\chrome.exe",
                @"C:\PF86\Google\Chrome\Application\chrome.exe",
                "cu64", "cu32",
                @"C:\Local\Google\Chrome\Application\chrome.exe",
            ],
            Create(registry, []).Candidates());
    }

    [Fact]
    public void HkcuAppPathCannotOverrideMachineWideChrome()
    {
        var registry = new FakeRegistry();
        registry.SetAppPath(RegistryHive.CurrentUser, RegistryView.Registry64, @"C:\Users\x\evil\chrome.exe");
        var locator = Create(registry, [@"C:\Users\x\evil\chrome.exe", @"C:\PF64\Google\Chrome\Application\chrome.exe"]);
        Assert.Equal(@"C:\PF64\Google\Chrome\Application\chrome.exe", locator.Find());
    }

    [Fact]
    public void PerUserChromeIsUsedWhenNoMachineWideInstallExists()
    {
        var locator = Create(new FakeRegistry(), [@"C:\Local\Google\Chrome\Application\chrome.exe"]);
        Assert.Equal(@"C:\Local\Google\Chrome\Application\chrome.exe", locator.Find());
    }

    [Fact]
    public void UntrustedCandidatesAreSkipped()
    {
        var registry = new FakeRegistry();
        registry.SetAppPath(RegistryHive.LocalMachine, RegistryView.Registry64, @"C:\Fake\chrome.exe");
        var locator = Create(registry, [@"C:\Fake\chrome.exe", @"C:\PF\Google\Chrome\Application\chrome.exe"], [@"C:\PF\Google\Chrome\Application\chrome.exe"]);
        Assert.Equal(@"C:\PF\Google\Chrome\Application\chrome.exe", locator.Find());
    }

    [Fact]
    public void OnlyUntrustedChromeFailsClosed()
    {
        var locator = Create(new FakeRegistry(), [@"C:\PF\Google\Chrome\Application\chrome.exe"], []);
        Assert.Null(locator.TryFind());
        Assert.Throws<ChromeNotTrustedException>(locator.Find);
    }

    [Theory]
    [InlineData(@"chrome.exe")]
    [InlineData(@"relative\chrome.exe")]
    [InlineData(@"C:\Evil\notchrome.exe")]
    [InlineData(@"C:\Evil\chrome.exe.bak")]
    [InlineData(@"   ")]
    public void InvalidRegistryValuesAreSkipped(string value)
    {
        var registry = new FakeRegistry();
        registry.SetAppPath(RegistryHive.LocalMachine, RegistryView.Registry64, value);
        var locator = Create(registry, [value, @"C:\PF\Google\Chrome\Application\chrome.exe"]);
        Assert.Equal(@"C:\PF\Google\Chrome\Application\chrome.exe", locator.Find());
    }

    [Theory]
    [InlineData(@"\Chrome\chrome.exe", @"\ChromeRoot")]
    [InlineData(@"C:Chrome\chrome.exe", @"C:ChromeRoot")]
    [InlineData(@"D:chrome.exe", @"D:")]
    public void PartiallyQualifiedCandidatesNeverReachExistenceOrTrust(string registryValue, string environmentValue)
    {
        const string fallback = @"C:\Local\Google\Chrome\Application\chrome.exe";
        var registry = new FakeRegistry();
        registry.SetAppPath(RegistryHive.LocalMachine, RegistryView.Registry64, registryValue);
        var verifier = new FakeVerifier(registryValue, fallback);
        var probes = new List<string>();
        var locator = new ChromeLocator(registry, _ => environmentValue, @"C:\Local",
            path => { probes.Add(path); return true; }, verifier);

        Assert.Equal(fallback, locator.Find());
        Assert.Equal([fallback], probes);
        Assert.Equal([fallback], verifier.Checked);
    }

    [Theory]
    [InlineData(@"X:\Chrome\chrome.exe")]
    [InlineData(@"\\host.example\share\Chrome\chrome.exe")]
    [InlineData(@"\\?\C:\Chrome\chrome.exe")]
    public void FullyQualifiedCandidatesKeepExistingFilenameAndTrustChecks(string candidate)
    {
        var registry = new FakeRegistry();
        registry.SetAppPath(RegistryHive.CurrentUser, RegistryView.Registry64, candidate);
        var verifier = new FakeVerifier(candidate);
        var probes = new List<string>();
        var locator = new ChromeLocator(registry, _ => null, string.Empty,
            path => { probes.Add(path); return true; }, verifier);

        Assert.Equal(candidate, locator.Find());
        Assert.Equal([candidate], probes);
        Assert.Equal([candidate], verifier.Checked);
    }

    [Fact]
    public void NothingFoundThrowsNotFound()
    {
        var registry = new FakeRegistry();
        registry.SetAppPath(RegistryHive.LocalMachine, RegistryView.Registry64, @"C:\Gone\chrome.exe");
        var locator = Create(registry, []);
        Assert.Null(locator.TryFind());
        Assert.Throws<ChromeNotFoundException>(locator.Find);
    }

    [Fact]
    public void FileNameComparisonIsCaseInsensitive()
    {
        var registry = new FakeRegistry();
        registry.SetAppPath(RegistryHive.LocalMachine, RegistryView.Registry64, @"C:\Chrome\CHROME.EXE");
        Assert.Equal(@"C:\Chrome\CHROME.EXE", Create(registry, [@"C:\Chrome\CHROME.EXE"]).Find());
    }

    [Fact(Explicit = true)]
    public void DefaultLocatorFindsInstalledSignedChromeReadOnly()
    {
        string? path = ChromeLocator.CreateDefault().TryFind();
        Assert.SkipWhen(path is null, "Signed Google Chrome is not installed on this machine.");
        Assert.Equal("chrome.exe", Path.GetFileName(path), ignoreCase: true);
        Assert.True(File.Exists(path));
    }
}

public sealed class AuthenticodeVerifierTests
{
    private readonly AuthenticodeVerifier verifier = new();

    private sealed class ObservedCertificate(X509Certificate certificate) : X509Certificate(certificate)
    {
        public bool Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Disposed |= disposing;
            base.Dispose(disposing);
        }
    }

    [Theory]
    [InlineData("CN=Google LLC,O=Google LLC", true)]
    [InlineData("CN=Synthetic Publisher,O=Synthetic Publisher", false)]
    public void PublisherCheckDisposesTheSignerWithoutChangingTheDecision(string subject, bool expectedMatch)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var observed = new ObservedCertificate(certificate);

        Assert.Equal(expectedMatch, AuthenticodeVerifier.IsExpectedPublisher(() => observed));
        Assert.True(observed.Disposed);
    }

    [Fact(Explicit = true)]
    public void InstalledChromeIsTrusted()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Chrome\Application\chrome.exe");
        Assert.SkipUnless(File.Exists(path), "Google Chrome is not installed in Program Files.");
        Assert.True(verifier.IsTrustedChrome(path));
    }

    [Fact]
    public void UnsignedExecutableIsNotTrusted()
    {
        Assert.False(verifier.IsTrustedChrome(Path.Combine(AppContext.BaseDirectory, "ArgvEcho.exe")));
    }

    [Fact(Explicit = true)]
    public void ExecutableSignedByAnotherPublisherIsNotTrusted()
    {
        string dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"dotnet\dotnet.exe");
        Assert.SkipUnless(File.Exists(dotnet), "dotnet.exe not found in Program Files.");
        Assert.False(verifier.IsTrustedChrome(dotnet));
    }

    [Fact(Explicit = true)]
    public void CopyOfChromeWithTamperedBytesIsNotTrusted()
    {
        string chrome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Chrome\Application\chrome.exe");
        Assert.SkipUnless(File.Exists(chrome), "Google Chrome is not installed in Program Files.");
        using var folder = new TempFolder();
        string copy = folder.File("chrome.exe");
        byte[] bytes = File.ReadAllBytes(chrome);
        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(copy, bytes);
        Assert.False(verifier.IsTrustedChrome(copy));
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"C:\does-not-exist\chrome.exe")]
    public void MissingFilesAreNotTrusted(string path)
    {
        Assert.False(verifier.IsTrustedChrome(path));
    }
}

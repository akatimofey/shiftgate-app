using Microsoft.Win32;

namespace ChromeUrlRouter.Windows.Chrome;

/// <summary>Finds chrome.exe. Abstracted so the launcher can be tested without Chrome.</summary>
public interface IChromeLocator
{
    /// <exception cref="ChromeNotFoundException">No acceptable chrome.exe was found.</exception>
    string Find();
}

/// <summary>Read-only registry access (App Paths, Chrome policies).</summary>
public interface IRegistryReader
{
    /// <summary>The value, or null when the key or value does not exist. <paramref name="valueName"/> null = default value.</summary>
    object? ReadValue(RegistryHive hive, RegistryView view, string subKey, string? valueName);
}

public static class RegistryReaderExtensions
{
    public static string? ReadDefaultValue(this IRegistryReader registry, RegistryHive hive, RegistryView view, string subKey)
    {
        ArgumentNullException.ThrowIfNull(registry);
        return registry.ReadValue(hive, view, subKey, valueName: null) as string;
    }
}

/// <summary>Production registry reader. Opens keys read-only and never writes.</summary>
public sealed class WindowsRegistryReader : IRegistryReader
{
    public object? ReadValue(RegistryHive hive, RegistryView view, string subKey, string? valueName)
    {
        using var root = RegistryKey.OpenBaseKey(hive, view);
        using var key = root.OpenSubKey(subKey, writable: false);
        return key?.GetValue(valueName);
    }
}

public sealed class ChromeNotFoundException : InvalidOperationException
{
    public ChromeNotFoundException()
        : base("Google Chrome Stable was not found.")
    {
    }
}

/// <summary>chrome.exe exists but none of the candidates carries a valid Google signature (fail closed, F1).</summary>
public sealed class ChromeNotTrustedException : InvalidOperationException
{
    public ChromeNotTrustedException()
        : base("Google Chrome was found but its digital signature could not be verified.")
    {
    }
}

/// <summary>
/// Finds a genuine chrome.exe. F1 hardening of v0.3.1 Router.Chrome():
/// machine-wide locations first (HKLM App Paths 64/32-bit, Program Files), which only administrators can change,
/// then per-user locations (HKCU App Paths, %LOCALAPPDATA%), which any process of the user can change.
/// A candidate must be fully qualified, named chrome.exe, exist and pass <see cref="ISignatureVerifier"/>.
/// </summary>
public sealed class ChromeLocator : IChromeLocator
{
    public const string AppPathsKey = @"Software\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe";

    private const string InstallSubPath = @"Google\Chrome\Application\chrome.exe";

    private readonly IRegistryReader registry;
    private readonly Func<string, string?> getEnvironmentVariable;
    private readonly string localAppData;
    private readonly Func<string, bool> fileExists;
    private readonly ISignatureVerifier signatureVerifier;

    public ChromeLocator(
        IRegistryReader registry,
        Func<string, string?> getEnvironmentVariable,
        string localAppData,
        Func<string, bool> fileExists,
        ISignatureVerifier signatureVerifier)
    {
        this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
        this.getEnvironmentVariable = getEnvironmentVariable ?? throw new ArgumentNullException(nameof(getEnvironmentVariable));
        this.localAppData = localAppData ?? throw new ArgumentNullException(nameof(localAppData));
        this.fileExists = fileExists ?? throw new ArgumentNullException(nameof(fileExists));
        this.signatureVerifier = signatureVerifier ?? throw new ArgumentNullException(nameof(signatureVerifier));
    }

    public static ChromeLocator CreateDefault() => new(
        new WindowsRegistryReader(),
        Environment.GetEnvironmentVariable,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        File.Exists,
        new AuthenticodeVerifier());

    /// <summary>Candidates in lookup order (may contain null or invalid entries, filtered by <see cref="TryFind"/>).</summary>
    public IReadOnlyList<string?> Candidates()
    {
        var candidates = new List<string?>
        {
            registry.ReadDefaultValue(RegistryHive.LocalMachine, RegistryView.Registry64, AppPathsKey),
            registry.ReadDefaultValue(RegistryHive.LocalMachine, RegistryView.Registry32, AppPathsKey),
        };
        AddInstallFolder(candidates, getEnvironmentVariable("ProgramW6432"));
        AddInstallFolder(candidates, getEnvironmentVariable("ProgramFiles"));
        AddInstallFolder(candidates, getEnvironmentVariable("ProgramFiles(x86)"));
        candidates.Add(registry.ReadDefaultValue(RegistryHive.CurrentUser, RegistryView.Registry64, AppPathsKey));
        candidates.Add(registry.ReadDefaultValue(RegistryHive.CurrentUser, RegistryView.Registry32, AppPathsKey));
        AddInstallFolder(candidates, localAppData);
        return candidates;
    }

    /// <summary>First trusted candidate, or null when chrome.exe is absent or untrusted (see <see cref="Find"/>).</summary>
    public string? TryFind() => ExistingCandidates().FirstOrDefault(signatureVerifier.IsTrustedChrome);

    public string Find()
    {
        var existing = ExistingCandidates().ToList();
        if (existing.Count == 0)
        {
            throw new ChromeNotFoundException();
        }

        return existing.FirstOrDefault(signatureVerifier.IsTrustedChrome) ?? throw new ChromeNotTrustedException();
    }

    private IEnumerable<string> ExistingCandidates() => Candidates()
        .Where(p => !string.IsNullOrWhiteSpace(p)
            && Path.IsPathFullyQualified(p)
            && string.Equals(Path.GetFileName(p), "chrome.exe", StringComparison.OrdinalIgnoreCase)
            && fileExists(p))
        .Select(p => p!)
        .Distinct(StringComparer.OrdinalIgnoreCase);

    private static void AddInstallFolder(List<string?> candidates, string? basePath)
    {
        if (!string.IsNullOrEmpty(basePath) && Path.IsPathFullyQualified(basePath))
        {
            candidates.Add(Path.Combine(basePath, InstallSubPath));
        }
    }
}

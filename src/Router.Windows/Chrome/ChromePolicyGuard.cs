using Microsoft.Win32;

namespace ChromeUrlRouter.Windows.Chrome;

/// <summary>Refuses to launch when Chrome policies would defeat profile isolation.</summary>
public interface IChromePolicyGuard
{
    /// <exception cref="ChromePolicyException">A managed policy overrides the user data directory.</exception>
    void EnsureUserDataDirNotManaged();
}

public sealed class ChromePolicyException : InvalidOperationException
{
    public ChromePolicyException()
        : base("Chrome UserDataDir is managed by policy. Ask IT before using ShiftGate.")
    {
    }
}

/// <summary>
/// F2: a mandatory <c>UserDataDir</c> policy overrides <c>--user-data-dir</c>, so every environment would silently open
/// in the same directory. Same check as the standalone setup scripts (legacy/browser-setup): HKLM, HKCU and the
/// 32-bit HKLM policy keys. Any non-empty value fails closed; the policy is never bypassed or changed.
/// Limitation: only registry (GPO/MDM) policies are visible; cloud-delivered policies are not inspected.
/// </summary>
public sealed class ChromePolicyGuard : IChromePolicyGuard
{
    public const string PolicyValueName = "UserDataDir";

    public static IReadOnlyList<(RegistryHive Hive, RegistryView View, string SubKey)> PolicyKeys { get; } =
    [
        (RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Policies\Google\Chrome"),
        (RegistryHive.CurrentUser, RegistryView.Registry64, @"SOFTWARE\Policies\Google\Chrome"),
        (RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\WOW6432Node\Policies\Google\Chrome"),
    ];

    private readonly IRegistryReader registry;

    public ChromePolicyGuard(IRegistryReader registry)
    {
        this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    public static ChromePolicyGuard CreateDefault() => new(new WindowsRegistryReader());

    public bool IsUserDataDirManaged() => PolicyKeys.Any(key =>
        registry.ReadValue(key.Hive, key.View, key.SubKey, PolicyValueName) switch
        {
            null => false,
            string text => !string.IsNullOrWhiteSpace(text),
            _ => true, // unexpected value type: treat as managed (fail closed)
        });

    public void EnsureUserDataDirNotManaged()
    {
        if (IsUserDataDirManaged())
        {
            throw new ChromePolicyException();
        }
    }
}

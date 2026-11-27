using ChromeUrlRouter.Windows.Chrome;
using Microsoft.Win32;

namespace ChromeUrlRouter.Windows.Tests;

public sealed class ChromePolicyGuardTests
{
    private static ChromePolicyGuard GuardWith(RegistryHive hive, string subKey, object? value)
    {
        var registry = new ChromeLocatorTests.FakeRegistry();
        registry.Values[(hive, RegistryView.Registry64, subKey, ChromePolicyGuard.PolicyValueName)] = value;
        return new ChromePolicyGuard(registry);
    }

    [Fact]
    public void NoPolicyAllowsLaunch()
    {
        var guard = new ChromePolicyGuard(new ChromeLocatorTests.FakeRegistry());
        Assert.False(guard.IsUserDataDirManaged());
        guard.EnsureUserDataDirNotManaged();
    }

    [Theory]
    [InlineData(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Google\Chrome")]
    [InlineData(RegistryHive.CurrentUser, @"SOFTWARE\Policies\Google\Chrome")]
    [InlineData(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Policies\Google\Chrome")]
    public void ManagedUserDataDirInAnyPolicyKeyFailsClosed(RegistryHive hive, string subKey)
    {
        var guard = GuardWith(hive, subKey, @"${local_app_data}\Corp\Chrome");
        Assert.True(guard.IsUserDataDirManaged());
        Assert.Throws<ChromePolicyException>(guard.EnsureUserDataDirNotManaged);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyPolicyValueIsIgnored(string value)
    {
        Assert.False(GuardWith(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Google\Chrome", value).IsUserDataDirManaged());
    }

    [Fact]
    public void UnexpectedValueTypeFailsClosed()
    {
        Assert.True(GuardWith(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Google\Chrome", 1).IsUserDataDirManaged());
    }

    [Fact]
    public void PolicyMessageIsSafeToShow()
    {
        Assert.DoesNotContain("Corp", new ChromePolicyException().Message, StringComparison.Ordinal);
    }

    [Fact(Explicit = true)]
    public void RealPolicyKeysCanBeReadReadOnly()
    {
        // Read-only probe of the real policy keys. Skips (instead of failing) on machines where IT manages UserDataDir.
        bool managed = ChromePolicyGuard.CreateDefault().IsUserDataDirManaged();
        Assert.SkipWhen(managed, "UserDataDir is managed by policy on this machine: the router would refuse to launch.");
    }
}

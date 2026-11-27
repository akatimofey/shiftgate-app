using System.Reflection;
using System.Runtime.Versioning;
using ChromeUrlRouter.Core.Configuration;

namespace ChromeUrlRouter.Core.Tests;

/// <summary>Guards decision D7: Core stays free of Windows, UI, process launch and network dependencies.</summary>
public sealed class ArchitectureTests
{
    private static readonly Assembly CoreAssembly = typeof(ConfigSchema).Assembly;

    [Fact]
    public void CoreDoesNotReferenceWindowsUiProcessOrNetworkAssemblies()
    {
        string[] forbidden =
        [
            "Router.Windows",
            "Router.Desktop",
            "System.Windows.Forms",
            "PresentationFramework",
            "Microsoft.Win32.Registry",
            "System.Diagnostics.Process",
            "System.Net.Http",
            "System.Net.Sockets",
        ];

        var referenced = CoreAssembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty);

        Assert.Empty(referenced.Intersect(forbidden, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void CoreIsPlatformNeutral()
    {
        Assert.Empty(CoreAssembly.GetCustomAttributes<SupportedOSPlatformAttribute>());
    }

    [Fact]
    public void SchemaFourIsTheOnlyFormat()
    {
        Assert.Equal(4, ConfigSchema.Current);
    }
}

using ChromeUrlRouter.Windows.Routing;

namespace ChromeUrlRouter.Windows.Tests;

/// <summary>
/// v0.7 MSI M4: <c>--legacy-check</c> decides from the registered command and the RouterPaths rule alone; the file
/// system is a stub, so no real installation, registry value or configuration is used.
/// </summary>
public sealed class LegacyCheckTests
{
    private const string LocalAppData = @"C:\Users\Synthetic\AppData\Local";
    private const string DataFolder = LocalAppData + @"\ChromeURLRouter";
    private const string SharedConfig = DataFolder + @"\config.json";
    private const string MsiExe = LocalAppData + @"\Programs\Chrome URL Router\ChromeURLRouter.exe";

    private static (int Code, string Output) Check(string? command, params string[] existingFiles)
    {
        var files = new HashSet<string>(existingFiles, StringComparer.OrdinalIgnoreCase);
        using var output = new StringWriter();
        int code = InstallerCommands.LegacyCheck(SharedConfig, command, LocalAppData, files.Contains, output);
        return (code, output.ToString().Trim());
    }

    private static string Open(string exe) => "\"" + exe + "\" \"%1\"";

    [Fact]
    public void CleanMachineIsReady()
    {
        Assert.Equal((ExitCodes.Success, "legacy-check: no previous registration"), Check(null));
        Assert.Equal((ExitCodes.Success, "legacy-check: no previous registration"), Check("  "));
    }

    [Fact]
    public void V031InstallationSharesTheConfigurationBesideItsExe()
    {
        // v0.3.1 keeps the EXE and config.json together in %LOCALAPPDATA%\ChromeURLRouter: the same file the MSI uses.
        Assert.Equal((ExitCodes.Success, "legacy-check: same configuration"), Check(Open(DataFolder + @"\ChromeURLRouter.exe"), SharedConfig));
    }

    [Fact]
    public void V031InstallationWithoutConfigurationIsReady()
    {
        Assert.Equal((ExitCodes.Success, "legacy-check: same configuration"), Check(Open(DataFolder + @"\ChromeURLRouter.exe")));
    }

    [Fact]
    public void DeployRouterInstallationUsesTheSharedConfiguration()
    {
        Assert.Equal((ExitCodes.Success, "legacy-check: same configuration"), Check(Open(DataFolder + @"\app\0.4.0-dev+8e56043c\ChromeURLRouter.exe"), SharedConfig));
    }

    [Fact]
    public void RepairOfTheSameMsiIsReady()
    {
        Assert.Equal((ExitCodes.Success, "legacy-check: same configuration"), Check(Open(MsiExe), SharedConfig));
    }

    [Fact]
    public void HandlerWithItsOwnConfigBesideTheExeIsRefused()
    {
        const string app = DataFolder + @"\app\0.4.0\";
        // Both exist (two configurations) and only the one beside the old EXE exists (minimal would replace it).
        Assert.Equal((ExitCodes.CommandFailed, "legacy-check: refused (the registered EXE uses a separate config.json)"), Check(Open(app + "ChromeURLRouter.exe"), app + "config.json", SharedConfig));
        Assert.Equal((ExitCodes.CommandFailed, "legacy-check: refused (the registered EXE uses a separate config.json)"), Check(Open(app + "ChromeURLRouter.exe"), app + "config.json"));
        Assert.Equal((ExitCodes.CommandFailed, "legacy-check: refused (the registered EXE uses a separate config.json)"), Check(Open(@"D:\Portable\Router\ChromeURLRouter.exe"), @"D:\Portable\Router\config.json"));
    }

    [Fact]
    public void HandlerElsewhereWithoutItsOwnConfigUsesTheSharedOne()
    {
        Assert.Equal((ExitCodes.Success, "legacy-check: same configuration"), Check(Open(@"D:\Portable\Router\ChromeURLRouter.exe"), SharedConfig));
    }

    [Theory]
    [InlineData("\"\" \"%1\"")]
    [InlineData("\"ChromeURLRouter.exe\" \"%1\"")]
    [InlineData("ChromeURLRouter.exe %1")]
    [InlineData("\"C:\\unterminated")]
    public void UnreadableCommandIsRefused(string command)
    {
        var (code, output) = Check(command, SharedConfig);
        Assert.Equal(ExitCodes.CommandFailed, code);
        Assert.StartsWith("legacy-check: ", output, StringComparison.Ordinal);
        Assert.DoesNotContain("same configuration", output, StringComparison.Ordinal);
    }

    [Fact]
    public void UnquotedCommandIsParsedUpToTheFirstSpace()
    {
        Assert.Equal(DataFolder + @"\ChromeURLRouter.exe", InstallerCommands.CommandExecutable(DataFolder + @"\ChromeURLRouter.exe %1"));
        Assert.Equal(MsiExe, InstallerCommands.CommandExecutable("  " + Open(MsiExe)));
    }

    [Fact]
    public void OutputNamesNoPath()
    {
        const string app = @"D:\Portable\Router\";
        string output = Check(Open(app + "ChromeURLRouter.exe"), app + "config.json").Output;
        Assert.DoesNotContain(@"D:\", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Synthetic", output, StringComparison.OrdinalIgnoreCase);
    }
}

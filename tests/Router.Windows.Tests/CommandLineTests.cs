using ChromeUrlRouter.Windows.Routing;

namespace ChromeUrlRouter.Windows.Tests;

public sealed class CommandLineTests
{
    [Fact]
    public void InstallerSwitchesAreRecognised()
    {
        Assert.Equal(CommandKind.SelfTest, CommandLine.Parse(["--self-test"]).Kind);
        Assert.Equal(CommandKind.MergeSeed, CommandLine.Parse(["--merge-seed"]).Kind);
        Assert.Equal(CommandKind.PackageSelfTest, CommandLine.Parse(["--package-self-test"]).Kind);
        Assert.Equal(CommandKind.InitConfig, CommandLine.Parse(["--init-config"]).Kind);
        Assert.Equal(CommandKind.LegacyCheck, CommandLine.Parse(["--legacy-check"]).Kind);
    }

    [Fact]
    public void NoArgumentsOrSettingsSwitchOpenSettings()
    {
        Assert.Equal(CommandKind.Settings, CommandLine.Parse([]).Kind);
        Assert.Equal(CommandKind.Settings, CommandLine.Parse(["--settings"]).Kind);
    }

    [Fact]
    public void OneValidUrlIsRoutedUnchanged()
    {
        const string url = "https://example.com/a?b=1#c";
        var command = CommandLine.Parse([url]);
        Assert.Equal(CommandKind.Route, command.Kind);
        Assert.Equal(url, command.Url);
    }

    [Theory]
    [InlineData("--incognito")]
    [InlineData("--SELF-TEST")]
    [InlineData("--INIT-CONFIG")]
    [InlineData("--init-config=1")]
    [InlineData("--package-self-test ")]
    [InlineData("file:///C:/x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://user@example.com/")]
    [InlineData("")]
    public void AnythingElseIsInvalid(string argument)
    {
        Assert.Equal(CommandKind.Invalid, CommandLine.Parse([argument]).Kind);
    }

    [Fact]
    public void MoreThanOneArgumentIsInvalid()
    {
        Assert.Equal(CommandKind.Invalid, CommandLine.Parse(["https://example.com/", "--incognito"]).Kind);
        Assert.Equal(CommandKind.Invalid, CommandLine.Parse(["--self-test", "--merge-seed"]).Kind);
        Assert.Equal(CommandKind.Invalid, CommandLine.Parse(["--package-self-test", "--init-config"]).Kind);
        Assert.Equal(CommandKind.Invalid, CommandLine.Parse(["--settings", "https://example.com/"]).Kind);
    }

    [Fact]
    public void OnlyInstallerCommandsAreHeadless()
    {
        Assert.True(CommandLine.IsHeadless(CommandKind.SelfTest));
        Assert.True(CommandLine.IsHeadless(CommandKind.MergeSeed));
        Assert.True(CommandLine.IsHeadless(CommandKind.PackageSelfTest));
        Assert.True(CommandLine.IsHeadless(CommandKind.InitConfig));
        Assert.True(CommandLine.IsHeadless(CommandKind.LegacyCheck));
        Assert.False(CommandLine.IsHeadless(CommandKind.Route));
        Assert.False(CommandLine.IsHeadless(CommandKind.Settings));
        Assert.False(CommandLine.IsHeadless(CommandKind.Invalid));
    }
}

public sealed class CommandLineLengthTests
{
    [Fact]
    public void VersionIsAHeadlessCommand()
    {
        var command = CommandLine.Parse(["--version"]);
        Assert.Equal(new RouterCommand(CommandKind.Version, null), command);
        Assert.True(CommandLine.IsHeadless(command.Kind));
        Assert.Equal(CommandKind.Invalid, CommandLine.Parse(["--VERSION"]).Kind);
        Assert.Equal(CommandKind.Invalid, CommandLine.Parse(["--version", "x"]).Kind);
    }

    [Fact]
    public void AppVersionMatchesTheBuildProperties()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$", AppVersion.Current);
        Assert.StartsWith("0.8.0", AppVersion.Current, StringComparison.Ordinal);
    }

    [Fact]
    public void OverLongWebLinkGetsItsOwnCommand()
    {
        var command = CommandLine.Parse(["https://example.com/" + new string('a', Core.Routing.UrlPolicy.MaxLength)]);
        Assert.Equal(new RouterCommand(CommandKind.UrlTooLong, null), command);
        Assert.False(CommandLine.IsHeadless(command.Kind));
    }

    [Fact]
    public void OverLongNonWebArgumentStaysInvalid()
    {
        Assert.Equal(CommandKind.Invalid, CommandLine.Parse(["--x" + new string('a', Core.Routing.UrlPolicy.MaxLength)]).Kind);
    }
}
public sealed class RouterPathsTests
{
    [Fact]
    public void ConfigNextToExecutableWins()
    {
        var paths = RouterPaths.Resolve(@"C:\Stage", @"C:\Local", p => p == @"C:\Stage\config.json");
        Assert.Equal(@"C:\Stage\config.json", paths.ConfigPath);
        Assert.Equal(@"C:\Stage\seed.json", paths.SeedPath);
    }

    [Fact]
    public void VersionedAppFolderUsesSharedLocalAppDataConfig()
    {
        var paths = RouterPaths.Resolve(@"C:\Local\ChromeURLRouter\app\0.4.0", @"C:\Local", _ => false);
        Assert.Equal(@"C:\Local\ChromeURLRouter\config.json", paths.ConfigPath);
    }
}

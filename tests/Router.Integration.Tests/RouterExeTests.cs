using System.Diagnostics;
using System.Text.Json;
using ChromeUrlRouter.Testing;
using ChromeUrlRouter.Windows.Chrome;

namespace ChromeUrlRouter.Integration.Tests;

/// <summary>One private copy of the Desktop build output per test run (WinUI self-contained output is large).</summary>
public sealed class RouterExeFixture : IDisposable
{
    public RouterExeFixture()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ChromeUrlRouter.slnx")))
        {
            dir = dir.Parent;
        }

        string configuration = AppContext.BaseDirectory.Contains(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase) ? "Debug" : "Release";
        string source = Path.Combine(dir!.FullName, "src", "Router.Desktop", "bin", configuration, "net10.0-windows10.0.19041.0", "win-x64");
        if (!File.Exists(Path.Combine(source, "ChromeURLRouter.exe")))
        {
            throw new InvalidOperationException("Build src/Router.Desktop first: " + source);
        }

        Folder = Path.Combine(Path.GetTempPath(), "ChromeUrlRouter.Tests", Guid.NewGuid().ToString("N"));
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(Folder, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    public string Folder { get; }

    // A freshly copied EXE can stay locked for a moment after the process exits (antivirus scanning), so retry.
    public void Dispose()
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Delete(Folder, recursive: true);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 50)
            {
                Thread.Sleep(100);
            }
        }
    }
}

/// <summary>
/// The installer contract of the real EXE (decision D9) with config.json beside it, so the user's
/// %LOCALAPPDATA%\ChromeURLRouter\config.json is never read. Only headless modes: no UI, no Chrome launch.
/// The explicit --self-test cases additionally inspect the host's profile folders, Chrome policy and installed Chrome.
/// </summary>
public sealed class RouterExeTests(RouterExeFixture fixture) : IClassFixture<RouterExeFixture>, IDisposable
{
    private const string Demo = """
        {"schemaVersion":4,"defaultTarget":"Ask","rules":[{"domain":"example.com","target":"Personal","scope":"Exact"}],
         "profiles":[{"id":"Personal","name":"Personal","color":"#375C41"},{"id":"Work","name":"Work","color":"#005C96","dataDirectory":"Chrome-Work"}]}
        """;

    private string ConfigPath => Path.Combine(fixture.Folder, "config.json");

    private string SeedPath => Path.Combine(fixture.Folder, "seed.json");

    private string SettingsPath => Path.Combine(fixture.Folder, "settings.json");

    public void Dispose()
    {
        File.Delete(ConfigPath);
        File.Delete(SeedPath);
        File.Delete(SettingsPath);
    }

    private (int Code, string Output) RunWithOutput(string argument)
    {
        var start = new ProcessStartInfo(Path.Combine(fixture.Folder, "ChromeURLRouter.exe")) { UseShellExecute = false, RedirectStandardOutput = true, WorkingDirectory = fixture.Folder };
        start.ArgumentList.Add(argument);
        var result = ProcessTestRunner.Run(start, TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        return (result.Code, result.Output.Trim());
    }

    private int Run(string argument)
    {
        var start = new ProcessStartInfo(Path.Combine(fixture.Folder, "ChromeURLRouter.exe")) { UseShellExecute = false, WorkingDirectory = fixture.Folder };
        start.ArgumentList.Add(argument);
        return ProcessTestRunner.Run(start, TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken).Code;
    }

    [Fact]
    public void VersionIsPrintedForInstallers()
    {
        var start = new ProcessStartInfo(Path.Combine(fixture.Folder, "ChromeURLRouter.exe")) { UseShellExecute = false, RedirectStandardOutput = true, WorkingDirectory = fixture.Folder };
        start.ArgumentList.Add("--version");
        var (code, output) = ProcessTestRunner.Run(start, TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.Equal(0, code);
        Assert.Equal(ChromeUrlRouter.Windows.AppVersion.Current, output);

        var info = FileVersionInfo.GetVersionInfo(Path.Combine(fixture.Folder, "ChromeURLRouter.exe"));
        Assert.StartsWith(output, info.ProductVersion, StringComparison.Ordinal);
        Assert.Equal("ShiftGate", info.FileDescription);
        Assert.Equal("ShiftGate", info.ProductName);
    }
    // v0.7 MSI M3. No config.json beside the EXE here on purpose: the package check must not need or read one.
    [Fact]
    public void PackageSelfTestPassesWithoutAnyConfiguration()
    {
        string[] before = Directory.GetFileSystemEntries(fixture.Folder, "*", SearchOption.AllDirectories);
        var watch = Stopwatch.StartNew();
        Assert.Equal((0, "package-self-test: passed"), RunWithOutput("--package-self-test"));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30));
        Assert.Equal(before, Directory.GetFileSystemEntries(fixture.Folder, "*", SearchOption.AllDirectories));
    }

    // With config.json beside the EXE, --init-config resolves to this folder (never the user's LocalAppData) and
    // must keep the existing file, even a corrupt one, byte for byte. The missing-file cases are unit tests and M6.
    [Fact]
    public void InitConfigKeepsCorruptConfigurationAndCreatesOnlyMissingSettings()
    {
        const string broken = "{\"schemaVersion\":2,\"rules\":[";
        File.WriteAllText(ConfigPath, broken);
        byte[] before = File.ReadAllBytes(ConfigPath);

        Assert.Equal((0, "init-config: config kept (not valid), settings created"), RunWithOutput("--init-config"));
        Assert.Equal(before, File.ReadAllBytes(ConfigPath));
        Assert.True(File.Exists(SettingsPath));
        Assert.Equal((0, "init-config: config kept (not valid), settings kept"), RunWithOutput("--init-config"));
        Assert.Equal(before, File.ReadAllBytes(ConfigPath));
        Assert.Empty(Directory.GetFiles(fixture.Folder, "*.tmp"));
    }

    [Fact(Explicit = true)]
    public void SelfTestPassesWithDemoConfiguration()
    {
        Assert.SkipWhen(ChromeLocator.CreateDefault().TryFind() is null, "Signed Google Chrome is not installed.");
        File.WriteAllText(ConfigPath, Demo);
        Assert.Equal(0, Run("--self-test"));
    }

    [Fact]
    public void MergeSeedRejectsUnsupportedSchemaAndKeepsFile()
    {
        const string current = """
            {"schemaVersion":4,"defaultTarget":"Ask","rules":[],
             "profiles":[{"id":"Personal","name":"Personal","color":"#375C41","locked":true}]}
            """;
        File.WriteAllText(ConfigPath, current);
        Assert.Equal(0, Run("--merge-seed"));

        string unsupported = current.Replace("\"schemaVersion\":4", "\"schemaVersion\":5", StringComparison.Ordinal);
        File.WriteAllText(ConfigPath, unsupported);
        byte[] before = File.ReadAllBytes(ConfigPath);

        Assert.Equal(2, Run("--merge-seed"));
        Assert.Equal(before, File.ReadAllBytes(ConfigPath));
        Assert.Empty(Directory.GetFiles(fixture.Folder, "*.tmp"));
    }

    [Fact]
    public void MergeSeedRejectsEarlierSchemasAndKeepsTheFile()
    {
        // OD-2: earlier schemas are no longer migrated; the installer step fails closed and writes nothing.
        File.WriteAllText(SeedPath, Demo);
        foreach (string legacy in new[]
        {
            "{\"defaultTarget\":\"Ask\",\"rules\":[{\"domain\":\"own.example\",\"target\":\"Personal\"}]}",
            "{\"schemaVersion\":2,\"defaultTarget\":\"Ask\",\"rules\":[]}",
            "{\"schemaVersion\":3,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"}]}",
        })
        {
            File.WriteAllText(ConfigPath, legacy);
            Assert.Equal(2, Run("--merge-seed"));
            Assert.Equal(legacy, File.ReadAllText(ConfigPath));
        }

        Assert.Empty(Directory.GetFiles(fixture.Folder, "*.tmp"));
        Assert.Empty(Directory.GetFiles(fixture.Folder, "*backup*"));
    }

    [Fact]
    public void MergeSeedLeavesTheCurrentSchemaUntouched()
    {
        File.WriteAllText(ConfigPath, Demo);
        byte[] before = File.ReadAllBytes(ConfigPath);
        Assert.Equal(0, Run("--merge-seed"));
        Assert.Equal(before, File.ReadAllBytes(ConfigPath));
        Assert.Empty(Directory.GetFiles(fixture.Folder, "*.tmp"));
    }

    [Fact]
    public void MergeSeedFailsClosedAndKeepsFile()
    {
        const string broken = "{\"schemaVersion\":2,\"rules\":[";
        File.WriteAllText(ConfigPath, broken);
        Assert.Equal(2, Run("--merge-seed"));
        Assert.Equal(broken, File.ReadAllText(ConfigPath));
    }

    [Fact(Explicit = true)]
    public void CheckedConfigurationIsAcceptedByTheSameExe()
    {
        Assert.SkipWhen(ChromeLocator.CreateDefault().TryFind() is null, "Signed Google Chrome is not installed.");
        File.WriteAllText(ConfigPath, Demo);
        Assert.Equal(0, Run("--merge-seed"));
        Assert.Equal(0, Run("--self-test"));
    }
}

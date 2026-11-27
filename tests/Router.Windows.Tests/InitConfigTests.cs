using System.Text.Json;
using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;
using ChromeUrlRouter.Windows.Configuration;
using ChromeUrlRouter.Windows.Routing;
using ChromeUrlRouter.Windows.Settings;

namespace ChromeUrlRouter.Windows.Tests;

/// <summary>v0.7 MSI M3: <c>--init-config</c> creates the minimal configuration only when nothing exists.</summary>
public sealed class InitConfigTests : IDisposable
{
    private readonly TempFolder folder = new();

    public void Dispose() => folder.Dispose();

    // A data folder that does not exist yet, as on a clean installation.
    private string DataFolder => Path.Combine(folder.Path, "ChromeURLRouter");

    private string ConfigPath => Path.Combine(DataFolder, "config.json");

    private string SettingsPath => Path.Combine(DataFolder, "settings.json");

    private (int Code, string Output) Init(TimeSpan? lockTimeout = null)
    {
        var store = lockTimeout is { } timeout ? new ConfigStore(ConfigPath, timeout) : new ConfigStore(ConfigPath);
        using var output = new StringWriter();
        int code = InstallerCommands.InitConfig(store, new AppSettingsStore(SettingsPath), output);
        return (code, output.ToString().Trim());
    }

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(DataFolder);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void CleanInstallationGetsMinimalConfigurationAndDefaultSettings()
    {
        var (code, output) = Init();

        Assert.Equal(ExitCodes.Success, code);
        Assert.Equal("init-config: config created, settings created", output);
        var configuration = new ConfigStore(ConfigPath).Load().Configuration;
        Assert.Equal(ProfileIds.Ask, configuration.DefaultTarget);
        Assert.Empty(configuration.Rules);
        Assert.Equal(ProfileIds.Personal, Assert.Single(configuration.Profiles).Id);

        var settings = new AppSettingsStore(SettingsPath).Load();
        Assert.False(settings.HistoryEnabled);
        Assert.True(settings.RemoveSensitiveUrlData);
        using var doc = JsonDocument.Parse(File.ReadAllText(SettingsPath));
        Assert.False(doc.RootElement.GetProperty("historyEnabled").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("removeSensitiveUrlData").GetBoolean());

        Assert.Empty(Directory.GetFiles(DataFolder, "*.tmp"));
        Assert.Equal(["config.json", "settings.json"], Directory.GetFileSystemEntries(DataFolder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void SecondRunKeepsBothFilesByteForByte()
    {
        Assert.Equal(ExitCodes.Success, Init().Code);
        byte[] config = File.ReadAllBytes(ConfigPath);
        byte[] settings = File.ReadAllBytes(SettingsPath);

        var (code, output) = Init();

        Assert.Equal(ExitCodes.Success, code);
        Assert.Equal("init-config: config kept, settings kept", output);
        Assert.Equal(config, File.ReadAllBytes(ConfigPath));
        Assert.Equal(settings, File.ReadAllBytes(SettingsPath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"schemaVersion\":2,\"rules\":[")]
    [InlineData("{\"schemaVersion\":99}")]
    [InlineData("not json")]
    public void ExistingConfigIsNeverReplacedEvenWhenCorrupt(string existing)
    {
        Write(ConfigPath, existing);
        var before = File.GetLastWriteTimeUtc(ConfigPath);

        var (code, output) = Init();

        Assert.Equal(ExitCodes.Success, code);
        Assert.Equal("init-config: config kept (not valid), settings created", output);
        Assert.Equal(existing, File.ReadAllText(ConfigPath));
        Assert.Equal(before, File.GetLastWriteTimeUtc(ConfigPath));
        Assert.Empty(Directory.GetFiles(DataFolder, "config.schema*"));
    }

    [Fact]
    public void ExistingUserConfigurationIsKept()
    {
        const string user = """
            {"schemaVersion":4,"defaultTarget":"Personal","rules":[{"domain":"own.example","target":"Work"}],
             "profiles":[{"id":"Personal","name":"Personal","color":"#375C41"},{"id":"Work","name":"Work","color":"#005C96","dataDirectory":"Chrome-Work"}]}
            """;
        Write(ConfigPath, user);
        Write(SettingsPath, "{\"historyEnabled\":true}");

        Assert.Equal("init-config: config kept, settings kept", Init().Output);
        Assert.Equal(user, File.ReadAllText(ConfigPath));
        Assert.Equal("{\"historyEnabled\":true}", File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void MissingConfigIsCreatedWithoutTouchingExistingSettings()
    {
        Write(SettingsPath, "{\"language\":\"uk\"}");

        Assert.Equal("init-config: config created, settings kept", Init().Output);
        Assert.Equal("{\"language\":\"uk\"}", File.ReadAllText(SettingsPath));
        Assert.Single(new ConfigStore(ConfigPath).Load().Configuration.Profiles);
    }

    [Fact]
    public void FolderNamedConfigJsonFailsAndIsLeftAlone()
    {
        Directory.CreateDirectory(Path.Combine(ConfigPath, "inside"));

        Assert.Equal((ExitCodes.CommandFailed, "init-config: failed (config.json is not a file)"), Init());
        Assert.True(Directory.Exists(Path.Combine(ConfigPath, "inside")));
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public void FolderNamedSettingsJsonFailsBeforeAnythingIsWritten()
    {
        Directory.CreateDirectory(SettingsPath);

        Assert.Equal((ExitCodes.CommandFailed, "init-config: failed (settings.json is not a file)"), Init());
        Assert.True(Directory.Exists(SettingsPath));
        Assert.False(Path.Exists(ConfigPath));
    }

    [Fact]
    public void UnreadableExistingSettingsAreKeptAndReported()
    {
        Write(SettingsPath, "{ not json");

        Assert.Equal((ExitCodes.Success, "init-config: config created, settings kept (not valid)"), Init());
        Assert.Equal("{ not json", File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void UnusableDataFolderFailsWithCommandFailed()
    {
        File.WriteAllText(DataFolder, "a file where the data folder should be");

        var (code, output) = Init();

        Assert.Equal(ExitCodes.CommandFailed, code);
        Assert.Equal("init-config: failed", output);
        Assert.Equal("a file where the data folder should be", File.ReadAllText(DataFolder));
    }

    [Fact]
    public void BusyWriterLockFailsWithoutWriting()
    {
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        // A mutex belongs to the thread that took it: hold it on a dedicated thread.
        var holder = new Thread(() =>
        {
            using var writeLock = NamedLock.Acquire(ConfigStore.LockScope, ConfigPath, TimeSpan.FromSeconds(5));
            held.Set();
            release.Wait(TimeSpan.FromSeconds(10));
        });
        holder.Start();
        Assert.True(held.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        try
        {
            Assert.Equal((ExitCodes.CommandFailed, "init-config: failed"), Init(TimeSpan.FromMilliseconds(100)));
            Assert.False(File.Exists(ConfigPath));
        }
        finally
        {
            release.Set();
            holder.Join();
        }
    }

    [Fact]
    public void OutputNamesNoPathAndNoContent()
    {
        string output = Init().Output;
        Assert.DoesNotContain(folder.Path, output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Personal", output, StringComparison.Ordinal);
    }

    [Fact]
    public void FileCreatedByAnotherProcessMeanwhileWins()
    {
        string path = folder.File("race.json");

        bool created = AtomicFile.CreateIfMissing(path, "mine", beforePublish: () => File.WriteAllText(path, "theirs"));

        Assert.False(created);
        Assert.Equal("theirs", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(folder.Path, "*.tmp"));
    }

    [Fact]
    public async Task ConcurrentCreatorsProduceExactlyOneCompleteFile()
    {
        string path = folder.File("concurrent.json");
        string text = ConfigJson.Serialize(InitialConfiguration.Minimal);
        using var start = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, 16).Select(_ => Task.Run(
            () =>
            {
                start.Wait();
                return AtomicFile.CreateIfMissing(path, text);
            },
            TestContext.Current.CancellationToken)).ToArray();

        start.Set();
        bool[] results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(text, File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(folder.Path, "*.tmp"));
    }

    [Fact]
    public void InvalidConfigurationIsNeverWritten()
    {
        var invalid = new RouterConfiguration("Nobody", [], InitialConfiguration.Minimal.Profiles);
        Assert.Throws<ConfigException>(() => new ConfigStore(ConfigPath).CreateIfMissing(invalid));
        Assert.False(File.Exists(ConfigPath));
    }
}

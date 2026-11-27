using ChromeUrlRouter.Windows.Shell;

namespace ChromeUrlRouter.Windows.Tests;

public sealed class CommandLineArgumentsTests
{
    [Theory]
    [InlineData("a b  c", new[] { "a", "b", "c" })]
    [InlineData("\"a b\" c", new[] { "a b", "c" })]
    [InlineData("--user-data-dir=\"C:\\Users\\Test User\\Data\" --profile-directory=Default", new[] { "--user-data-dir=C:\\Users\\Test User\\Data", "--profile-directory=Default" })]
    [InlineData("\"--user-data-dir=C:\\A B\\C\"", new[] { "--user-data-dir=C:\\A B\\C" })]
    [InlineData("a\\\\\"b c\"", new[] { "a\\b c" })]
    [InlineData("a\\\"b", new[] { "a\"b" })]
    [InlineData("\"a\"\"b\"", new[] { "a\"b" })]
    [InlineData("C:\\path\\ x", new[] { "C:\\path\\", "x" })]
    [InlineData("", new string[0])]
    public void SplitsLikeWindows(string input, string[] expected)
    {
        Assert.Equal(expected, CommandLineArguments.Split(input));
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("with space")]
    [InlineData("C:\\Users\\Test User\\")]
    [InlineData("quote\"inside")]
    [InlineData("--user-data-dir=C:\\Users\\Тест\\Chrome-Clients\\x")]
    [InlineData("")]
    public void QuoteRoundTrips(string argument)
    {
        Assert.Equal([argument, "next"], CommandLineArguments.Split(CommandLineArguments.Quote(argument) + " next"));
    }

    [Fact]
    public void SplitsAProcessCommandLine()
    {
        var (program, arguments) = CommandLineArguments.SplitCommandLine("\"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe\" --user-data-dir=\"C:\\D\" --flag");
        Assert.Equal("C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe", program);
        Assert.Equal(["--user-data-dir=C:\\D", "--flag"], arguments);
    }

    [Fact]
    public void ParsesChromeSwitchesTheWayChromeDoes()
    {
        var parsed = ChromeCommandLine.Parse(["--User-Data-Dir=C:\\A", "-incognito", "/disable-gpu", "https://x.example/", "--", "--not-a-switch"]);
        Assert.Equal(("user-data-dir", "C:\\A"), (parsed[0].SwitchName, parsed[0].Value));
        Assert.Equal("incognito", parsed[1].SwitchName);
        Assert.Equal("disable-gpu", parsed[2].SwitchName);
        Assert.False(parsed[3].IsSwitch);
        Assert.False(parsed[4].IsSwitch);
        Assert.Equal("--not-a-switch", parsed[4].Raw);
    }
}

public sealed class ShortcutEvaluatorTests
{
    private const string Chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
    private const string Dir = @"C:\Users\Test User\AppData\Local\Google\Chrome-Clients\client-0123456789abcdef0123456789abcdef";
    private const string Id = "Chrome.client0123456789abcdef0123456789abcdef.Default";
    private const string Icon = @"C:\Users\Test User\AppData\Local\ChromeURLRouter\icons\client-0123456789abcdef0123456789abcdef.ico";

    private static readonly ExpectedShortcut Expected = new(Chrome, Dir, Id, Icon);

    private static ShortcutInfo Good(string? arguments = null, string? id = Id, string icon = Icon, string target = Chrome, string folder = @"C:\Program Files\Google\Chrome\Application") =>
        new(target, arguments ?? EnvironmentShortcut.Arguments(Dir), folder, icon, 0, "Chrome", id);

    [Fact]
    public void ManagedShortcutIsHealthy()
    {
        Assert.Equal(ShortcutHealth.Healthy, ShortcutEvaluator.Evaluate(Good(), Expected).Health);
        Assert.Equal(ShortcutHealth.NotDetected, ShortcutEvaluator.Evaluate(null, Expected).Health);
    }

    [Theory]
    [InlineData("--profile-directory=Default --user-data-dir=\"" + Dir + "\"")]
    [InlineData("\"--user-data-dir=" + Dir + "\\\\\" --profile-directory=default --source-shortcut-location=taskbar")]
    public void SemanticallyEqualArgumentsStayHealthy(string arguments)
    {
        Assert.Equal(ShortcutHealth.Healthy, ShortcutEvaluator.Evaluate(Good(arguments), Expected).Health);
    }

    [Fact]
    public void MissingProfileDirectoryIconOrFolderIsDrift()
    {
        var noProfile = ShortcutEvaluator.Evaluate(Good("--user-data-dir=\"" + Dir + "\""), Expected);
        Assert.Equal((ShortcutHealth.Drift, ShortcutFinding.ProfileDirectoryMissing), (noProfile.Health, Assert.Single(noProfile.Findings)));
        Assert.Equal(ShortcutHealth.Drift, ShortcutEvaluator.Evaluate(Good(icon: @"C:\Other\a.ico"), Expected).Health);
        Assert.Equal(ShortcutHealth.Drift, ShortcutEvaluator.Evaluate(Good(folder: @"C:\"), Expected).Health);
    }

    [Theory]
    [InlineData("--profile-directory=Default", ShortcutFinding.DataDirectoryMissing)]
    [InlineData("--user-data-dir=\"C:\\Users\\Test User\\AppData\\Local\\Google\\Chrome\\User Data\" --profile-directory=Default", ShortcutFinding.DataDirectoryMismatch)]
    [InlineData("--user-data-dir=\"" + Dir + "\" --user-data-dir=\"C:\\Other\" --profile-directory=Default", ShortcutFinding.DataDirectoryDuplicate)]
    [InlineData("--user-data-dir=\"" + Dir + "\" --profile-directory=\"Profile 1\"", ShortcutFinding.ProfileDirectoryMismatch)]
    [InlineData("--user-data-dir=\"" + Dir + "\" --profile-directory=Default --incognito", ShortcutFinding.UnexpectedArgument)]
    [InlineData("--user-data-dir=\"" + Dir + "\" --profile-directory=Default /disable-web-security", ShortcutFinding.UnexpectedArgument)]
    [InlineData("--user-data-dir=\"" + Dir + "\" --profile-directory=Default https://x.example/", ShortcutFinding.UnexpectedArgument)]
    [InlineData("--user-data-dir=\"" + Dir + "\\\" --profile-directory=Default", ShortcutFinding.DataDirectoryMismatch)]
    [InlineData("--user-data-dir=\"%LOCALAPPDATA%\\Google\\Chrome-Clients\\client-0123456789abcdef0123456789abcdef\" --profile-directory=Default", ShortcutFinding.DataDirectoryMismatch)]
    public void ArgumentsThatChangeTheTargetAreCritical(string arguments, ShortcutFinding finding)
    {
        var result = ShortcutEvaluator.Evaluate(Good(arguments), Expected);
        Assert.Equal(ShortcutHealth.CriticalDrift, result.Health);
        Assert.Contains(finding, result.Findings);
    }

    [Fact]
    public void IdentityAndTargetProblemsAreCritical()
    {
        Assert.Equal(ShortcutHealth.CriticalDrift, ShortcutEvaluator.Evaluate(Good(id: null), Expected).Health);
        Assert.Equal(ShortcutHealth.CriticalDrift, ShortcutEvaluator.Evaluate(Good(id: "Chrome"), Expected).Health);
        Assert.Equal(ShortcutHealth.CriticalDrift, ShortcutEvaluator.Evaluate(Good(target: @"C:\Evil\chrome.exe"), Expected).Health);
    }

    [Fact]
    public void UnknownIdentityIsNotJudgedBeforeVerification()
    {
        Assert.Equal(ShortcutHealth.Healthy, ShortcutEvaluator.Evaluate(Good(id: "Chrome.Anything.Default"), Expected with { AppUserModelId = null }).Health);
    }

    [Fact]
    public void OwnershipIsByChromeAndDataDirectoryNotByName()
    {
        Assert.True(ShortcutEvaluator.BelongsTo(Good(), Chrome, Dir));
        Assert.True(ShortcutEvaluator.BelongsTo(Good("--user-data-dir=\"" + Dir + "\""), Chrome, Dir + "\\"));
        Assert.False(ShortcutEvaluator.BelongsTo(Good(target: @"C:\Windows\notepad.exe"), Chrome, Dir));
        Assert.False(ShortcutEvaluator.BelongsTo(Good("--profile-directory=Default"), Chrome, Dir));
        Assert.False(ShortcutEvaluator.BelongsTo(Good("--user-data-dir=\"C:\\Other\""), Chrome, Dir));
    }

    [Theory]
    [InlineData("Test Profile", "Chrome Test Profile.lnk")]
    [InlineData("A/B:C*?", "Chrome A_B_C__.lnk")]
    [InlineData("Client. ", "Chrome Client.lnk")]
    public void ShortcutFileNames(string name, string expected)
    {
        Assert.Equal(expected, EnvironmentShortcut.FileName(name));
    }
}

/// <summary>Real Windows Shell Link objects in a temp folder (no user shortcut is touched).</summary>
public sealed class ShellLinkFileTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly ShellLinkFile file = new();

    public void Dispose() => folder.Dispose();

    private ShortcutSpec Spec(string id = "Chrome.TestEnvironment.Default", string? arguments = null) => new(
        Path.Combine(Environment.SystemDirectory, "notepad.exe"),
        arguments ?? EnvironmentShortcut.Arguments(Path.Combine(folder.Path, "Data Dir")),
        Environment.SystemDirectory,
        Path.Combine(Environment.SystemDirectory, "shell32.dll"),
        "Test environment",
        id);

    [Fact]
    public void WritesAndReadsBackEveryPropertyIncludingTheAppUserModelId()
    {
        string path = folder.File("Test.lnk");
        var spec = Spec(arguments: EnvironmentShortcut.Arguments(Path.Combine(folder.Path, "Тест dir", new string('x', 200))));
        file.Write(path, spec);
        var info = file.Read(path);
        Assert.NotNull(info);
        Assert.True(spec.IsSatisfiedBy(info), "read back differs");
        Assert.Equal("Chrome.TestEnvironment.Default", info.AppUserModelId);
    }

    [Fact]
    public void MissingOrForeignFilesReadAsNull()
    {
        Assert.Null(file.Read(folder.File("none.lnk")));
        File.WriteAllText(folder.File("text.lnk"), "not a shortcut");
        Assert.Null(file.Read(folder.File("text.lnk")));
    }
}

public sealed class ShortcutServiceTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly ShellLinkFile file = new();
    private readonly ManualTime time = new(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => folder.Dispose();

    private string Notepad => Path.Combine(Environment.SystemDirectory, "notepad.exe");

    private string DataDir => Path.Combine(folder.Path, "env");

    private ShortcutSpec Spec(string icon = "shell32.dll") => new(Notepad, EnvironmentShortcut.Arguments(DataDir), Environment.SystemDirectory, Path.Combine(Environment.SystemDirectory, icon), "Env", "Chrome.Env.Default");

    private bool Owned(ShortcutInfo info) => ShortcutEvaluator.BelongsTo(info, Notepad, DataDir);

    private ShortcutService Service(IShortcutFile? custom = null) => new(custom ?? file, Path.Combine(folder.Path, "router"), time);

    [Fact]
    public void CreateIsIdempotentAndUpdatesWithABackup()
    {
        string path = Path.Combine(folder.Path, "Desktop", "Chrome Env.lnk");
        var service = Service();
        Assert.Equal(ShortcutChange.Created, service.Write(path, Spec(), Owned).Change);
        Assert.Equal(new ShortcutWriteResult(ShortcutChange.Unchanged, null), service.Write(path, Spec(), Owned));

        time.Advance(TimeSpan.FromSeconds(1));
        var updated = service.Write(path, Spec("imageres.dll"), Owned);
        Assert.Equal(ShortcutChange.Updated, updated.Change);
        Assert.True(File.Exists(updated.BackupPath));
        Assert.EndsWith("shell32.dll", file.Read(updated.BackupPath!)!.IconPath, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("imageres.dll", file.Read(path)!.IconPath, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(Path.Combine(folder.Path, "router", "staging")));
    }

    [Fact]
    public void ForeignShortcutWithTheSameNameIsNeverChanged()
    {
        string path = folder.File("Chrome Env.lnk");
        file.Write(path, Spec() with { Arguments = "--user-data-dir=\"C:\\Somebody else\"" });
        byte[] before = File.ReadAllBytes(path);
        Assert.Throws<ShortcutConflictException>(() => Service().Write(path, Spec(), Owned));
        Assert.Equal(before, File.ReadAllBytes(path));

        File.WriteAllText(folder.File("Other.lnk"), "not a shortcut");
        Assert.Throws<ShortcutConflictException>(() => Service().Write(folder.File("Other.lnk"), Spec(), Owned));
    }

    [Fact]
    public void RetireMovesAnOwnedShortcutToTheBackupFolder()
    {
        string path = folder.File("Chrome Old Name.lnk");
        file.Write(path, Spec());
        string backup = Service().Retire(path, Owned);
        Assert.False(File.Exists(path));
        Assert.True(File.Exists(backup));
    }

    [Fact]
    public void FailedVerificationRestoresThePreviousShortcut()
    {
        string path = folder.File("Chrome Env.lnk");
        file.Write(path, Spec());
        byte[] before = File.ReadAllBytes(path);
        var breaking = new BreakAfterCopyFile(file, path);
        Assert.Throws<ShortcutVerificationException>(() => Service(breaking).Write(path, Spec("imageres.dll"), Owned));
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void RelativePathsAreRefused()
    {
        Assert.Throws<ArgumentException>(() => Service().Write("Chrome Env.lnk", Spec(), Owned));
        Assert.Throws<ArgumentException>(() => Service().Write(folder.File("a.lnk"), Spec() with { IconPath = "shell32.dll" }, Owned));
    }

    /// <summary>Lets staging verify, then reports a wrong shortcut at the final path (simulated disk problem).</summary>
    private sealed class BreakAfterCopyFile(IShortcutFile inner, string finalPath) : IShortcutFile
    {
        private int finalReads;

        public ShortcutInfo? Read(string path)
        {
            var info = inner.Read(path);
            if (string.Equals(path, finalPath, StringComparison.OrdinalIgnoreCase) && ++finalReads > 1 && info is not null)
            {
                return info with { Arguments = string.Empty };
            }

            return info;
        }

        public void Write(string path, ShortcutSpec spec) => inner.Write(path, spec);
    }
}

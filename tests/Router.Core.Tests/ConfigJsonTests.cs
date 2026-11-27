using System.Text.Json;
using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;

namespace ChromeUrlRouter.Core.Tests;

public sealed class ConfigJsonTests
{
    private const string P3 = TestData.P3;

    private static string Outcome(string json)
    {
        try
        {
            var c = ConfigJson.Parse(json);
            return $"Valid(schema={c.SchemaVersion},profiles={c.Profiles.Count},rules={c.Rules.Count})";
        }
        catch (ConfigException e)
        {
            return "Rejected:" + e.Kind;
        }
    }

    // Harness V01-V17 validation decisions, now on schema 4 (the only schema read since OD-2).
    [Theory]
    [InlineData("V01", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[]," + P3 + "}", "Valid(schema=3,profiles=2,rules=0)")]
    [InlineData("V03", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[{\"domain\":\"a.example\",\"target\":\"Personal\"},{\"domain\":\"A.EXAMPLE.\",\"target\":\"Work\"}]," + P3 + "}", "Rejected:InvalidRule")]
    [InlineData("V04", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[{\"domain\":\"a.example\",\"target\":\"Nobody\"}]," + P3 + "}", "Rejected:InvalidRule")]
    [InlineData("V05", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\",\"archived\":true},{\"id\":\"Work\",\"name\":\"Work\",\"color\":\"#005C96\",\"dataDirectory\":\"Chrome-Work\"}]}", "Rejected:InvalidProfile")]
    [InlineData("V06", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Home\",\"color\":\"#375C41\"},{\"id\":\"Work\",\"name\":\"Work\",\"color\":\"#005C96\",\"dataDirectory\":\"Chrome-Work\"}]}", "Rejected:InvalidProfile")]
    [InlineData("V08", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"red\"},{\"id\":\"Work\",\"name\":\"Work\",\"color\":\"#005C96\",\"dataDirectory\":\"Chrome-Work\"}]}", "Rejected:InvalidProfile")]
    [InlineData("V09", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"},{\"id\":\"Work\",\"name\":\"Work\",\"color\":\"#005C96\",\"dataDirectory\":\"Chrome-Work\"},{\"id\":\"client-0123456789abcdef0123456789abcdef\",\"name\":\"ask\",\"color\":\"#000000\"}]}", "Rejected:InvalidProfile")]
    [InlineData("V10", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"},{\"id\":\"Work\",\"name\":\"Work\",\"color\":\"#005C96\",\"dataDirectory\":\"Chrome-Work\"},{\"id\":\"client-0123456789abcdef0123456789abcdef\",\"name\":\"PERSONAL\",\"color\":\"#000000\"}]}", "Rejected:InvalidProfile")]
    [InlineData("V11", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"},{\"id\":\"Work\",\"name\":\"Work\",\"color\":\"#005C96\",\"dataDirectory\":\"Chrome-Work\"},{\"id\":\"client-0123456789ABCDEF0123456789ABCDEF\",\"name\":\"X\",\"color\":\"#000000\"}]}", "Rejected:InvalidProfile")]
    [InlineData("V15", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[{\"domain\":\"a.example\",\"target\":\"Personal\",\"scope\":\"exact\"}]," + P3 + "}", "Rejected:InvalidRule")]
    [InlineData("V16", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[{\"domain\":\"localhost\",\"target\":\"Personal\"}]," + P3 + "}", "Rejected:InvalidRule")]
    [InlineData("V17", "null", "Rejected:InvalidStructure")]
    // Observed legacy behaviour V18-V25 (artifacts/legacy/harness.txt).
    [InlineData("V18", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[]," + P3 + ",\"extra\":1}", "Valid(schema=3,profiles=2,rules=0)")]
    [InlineData("V19", "{\"SchemaVersion\":4,\"DefaultTarget\":\"Ask\",\"Rules\":[],\"Profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"},{\"id\":\"Work\",\"name\":\"Work\",\"color\":\"#005C96\",\"dataDirectory\":\"Chrome-Work\"}]}", "Valid(schema=3,profiles=2,rules=0)")]
    [InlineData("V22", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[], /* c */ " + P3 + "}", "Rejected:Malformed")]
    [InlineData("V23", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[]," + P3 + ",}", "Rejected:Malformed")]
    [InlineData("V24", "{\"schemaVersion\":4,\"schemaVersion\":2,\"defaultTarget\":\"Ask\",\"rules\":[]," + P3 + "}", "Rejected:InvalidStructure")]
    [InlineData("V25", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[{\"domain\":\"пример.рф\",\"target\":\"Personal\"}]," + P3 + "}", "Valid(schema=3,profiles=2,rules=1)")]
    public void ParsesLikeLegacy(string id, string json, string expected)
    {
        expected = expected.Replace("Valid(schema=3,", "Valid(schema=4,", StringComparison.Ordinal);
        string actual = Outcome(json);
        Assert.True(expected == actual, id + ": expected " + expected + ", actual " + actual);
    }

    // Schema 4: the current format; only Personal is mandatory.
    [Theory]
    [InlineData("V02", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[]," + P3 + "}", "Valid(schema=4,profiles=2,rules=0)")]
    [InlineData("V07", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"}]}", "Valid(schema=4,profiles=1,rules=0)")]
    [InlineData("S5", "{\"schemaVersion\":5,\"defaultTarget\":\"Ask\",\"rules\":[]," + P3 + "}", "Rejected:InvalidStructure")]
    [InlineData("S4-no-personal", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Work\",\"name\":\"Work\",\"color\":\"#005C96\",\"dataDirectory\":\"Chrome-Work\"}]}", "Rejected:InvalidDefaultOrMissingProtectedProfile")]
    [InlineData("S4-locked-archived", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"},{\"id\":\"Work\",\"name\":\"Work\",\"color\":\"#005C96\",\"dataDirectory\":\"Chrome-Work\",\"locked\":true,\"archived\":true}]}", "Rejected:InvalidProfile")]
    public void Schema4Rules(string id, string json, string expected)
    {
        string actual = Outcome(json);
        Assert.True(expected == actual, id + ": expected " + expected + ", actual " + actual);
    }

    [Fact]
    public void LocksAndFoldersComeFromTheConfiguration()
    {
        var c = ConfigJson.Parse(TestData.GenericJson);
        Assert.True(c.FindProfile(ProfileIds.Personal)!.Locked);
        Assert.Null(c.FindProfile(ProfileIds.Personal)!.DataDirectory);
        Assert.Equal((true, "Chrome-Work"), (c.FindProfile("Work")!.Locked, c.FindProfile("Work")!.DataDirectory));
        Assert.Equal((false, "Chrome-TestProfile"), (c.FindProfile("TestProfile")!.Locked, c.FindProfile("TestProfile")!.DataDirectory));
        Assert.All(c.Profiles.Where(p => ProfileIds.IsClient(p.Id)), p => Assert.False(p.Locked));
    }

    [Fact]
    public void UnlockedNamedProfileCanBeRenamedAndRemoved()
    {
        Assert.Throws<InvalidOperationException>(() => ProfileLifecycle.Remove(TestData.Generic, "Work"));
        var unlocked = ProfileLifecycle.SetLocked(TestData.Generic, "Work", locked: false);
        var renamed = ProfileLifecycle.Edit(unlocked, "Work", "Office", "#005C96");
        Assert.Equal(("Office", "Chrome-Work"), (renamed.FindProfile("Work")!.Name, renamed.FindProfile("Work")!.DataDirectory));
        var removed = ProfileLifecycle.Remove(renamed, "Work");
        Assert.Null(ConfigJson.Parse(ConfigJson.Serialize(removed)).FindProfile("Work"));
    }

    [Fact]
    public void PersonalCanNeverBeUnlocked()
    {
        Assert.Throws<InvalidOperationException>(() => ProfileLifecycle.SetLocked(TestData.Generic, ProfileIds.Personal, locked: false));
        Assert.True(ConfigJson.Parse("{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\",\"locked\":false}]}").FindProfile(ProfileIds.Personal)!.Locked);
    }

    [Theory]
    [InlineData("Chrome-JustTest", true)]
    [InlineData("Chrome-JustTest-2", true)]
    [InlineData("Chrome-Work", true)]
    [InlineData("chrome-clients", false)]
    [InlineData("Chrome-Clients", false)]
    [InlineData("Chrome", false)]
    [InlineData("Chrome-Just Test", false)]
    [InlineData("Chrome-..\\Evil", false)]
    [InlineData("..\\Chrome-Work", false)]
    [InlineData("C:\\Chrome-X", false)]
    [InlineData("Chrome-Тест", false)]
    [InlineData("Chrome-X-0", false)]
    public void ClientFoldersAreConfinedToReadableNamesUnderGoogle(string folder, bool valid)
    {
        Assert.Equal(valid, ProfileStorage.IsValidClientFolder(folder));
        string json = "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"},{\"id\":\"client-0123456789abcdef0123456789abcdef\",\"name\":\"X\",\"color\":\"#000000\",\"dataDirectory\":" + JsonSerializer.Serialize(folder) + "}]}";
        Assert.Equal(valid ? "Valid(schema=4,profiles=2,rules=0)" : "Rejected:InvalidProfile", Outcome(json));
    }

    [Fact]
    public void ClientFolderOnlyForClientsAndUnique()
    {
        const string twin = "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"},{\"id\":\"client-0123456789abcdef0123456789abcdef\",\"name\":\"A\",\"color\":\"#000000\",\"dataDirectory\":\"Chrome-A\"},{\"id\":\"client-fedcba9876543210fedcba9876543210\",\"name\":\"B\",\"color\":\"#000000\",\"dataDirectory\":\"chrome-a\"}]}";
        Assert.Equal("Rejected:InvalidProfile", Outcome(twin));
        const string onLegacy = "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\",\"dataDirectory\":\"Chrome-P\"}]}";
        Assert.Equal("Rejected:InvalidProfile", Outcome(onLegacy));
    }

    [Theory]
    [InlineData("Just Test", "Chrome-JustTest")]
    [InlineData("  Acme, Inc.  ", "Chrome-AcmeInc")]
    [InlineData("Клієнт", "Chrome-Client")]
    [InlineData("Work", "Chrome-Work")]
    public void NewClientFoldersComeFromTheName(string name, string expected)
    {
        Assert.Equal(expected, ProfileStorage.NewClientFolder(name, _ => false));
    }

    [Fact]
    public void NewClientFolderNeverReusesAnExistingOne()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Chrome-JustTest", "Chrome-JustTest-2" };
        Assert.Equal("Chrome-JustTest-3", ProfileStorage.NewClientFolder("Just Test", taken.Contains));
    }

    // Documented deviation D4: legacy JavaScriptSerializer coerced strings; .NET 10 rejects (fail closed).
    [Theory]
    [InlineData("V20", "{\"schemaVersion\":\"3\",\"defaultTarget\":\"Ask\",\"rules\":[]," + P3 + "}")]
    [InlineData("V21", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\",\"archived\":\"false\"},{\"id\":\"Work\",\"name\":\"Work\",\"color\":\"#005C96\",\"dataDirectory\":\"Chrome-Work\"}]}")]
    public void RejectsStringsInPlaceOfNumbersAndBooleans(string id, string json)
    {
        Assert.True("Rejected:Malformed" == Outcome(json), id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{")]
    public void RejectsMalformedJson(string json)
    {
        Assert.Equal(ConfigErrorKind.Malformed, Assert.Throws<ConfigException>(() => ConfigJson.Parse(json)).Kind);
    }

    [Fact]
    public void RejectsInputLongerThanLegacyLimit()
    {
        string json = "{\"schemaVersion\":3" + new string(' ', ConfigJson.MaxLength) + "}";
        Assert.Equal(ConfigErrorKind.TooLarge, Assert.Throws<ConfigException>(() => ConfigJson.Parse(json)).Kind);
    }

    [Fact]
    public void ExceptionMessageNeverContainsConfigurationContent()
    {
        var ex = Assert.Throws<ConfigException>(() => ConfigJson.Parse("{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[{\"domain\":\"secret-token.example\",\"target\":\"Nobody\"}]," + P3 + "}"));
        Assert.DoesNotContain("secret-token", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingScopeIsSubdomains()
    {
        var rule = TestData.Generic.Rules.Single(r => r.Domain == "legacy.example");
        Assert.Equal(MatchScope.Subdomains, rule.Scope);
    }

    [Fact]
    public void SerializeRoundTripsAndUsesLegacyPropertyNames()
    {
        var config = TestData.Generic;
        string json = ConfigJson.Serialize(config);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(4, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("Ask", root.GetProperty("defaultTarget").GetString());
        var rule = root.GetProperty("rules")[5];
        Assert.Equal(["domain", "target", "scope"], rule.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Subdomains", rule.GetProperty("scope").GetString());
        Assert.Equal(["id", "name", "color", "archived", "locked"], root.GetProperty("profiles")[0].EnumerateObject().Select(p => p.Name));

        var again = ConfigJson.Parse(json);
        Assert.Equal(config.DefaultTarget, again.DefaultTarget);
        Assert.Equal(config.Rules, again.Rules);
        Assert.Equal(config.Profiles, again.Profiles);
    }

    [Fact]
    public void SerializeRefusesInvalidConfiguration()
    {
        var invalid = TestData.Generic with { DefaultTarget = "Nobody" };
        Assert.Throws<ConfigException>(() => ConfigJson.Serialize(invalid));
    }

    // OD-2 (owner decision 27.11.2026): configurations of the earlier private builds are not migrated any more.
    [Theory]
    [InlineData("{\"defaultTarget\":\"Ask\",\"rules\":[{\"domain\":\"a.example\",\"target\":\"Personal\"}]}")]
    [InlineData("{\"schemaVersion\":2,\"defaultTarget\":\"Ask\",\"rules\":[{\"domain\":\"a.example\",\"target\":\"Personal\",\"scope\":\"Exact\"}]}")]
    [InlineData("{\"schemaVersion\":2,\"defaultTarget\":\"Ask\",\"rules\":[]," + P3 + "}")]
    [InlineData("{\"schemaVersion\":3,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"}]}")]
    public void EarlierSchemasAreRejectedWithoutMigration(string json)
    {
        Assert.Equal("Rejected:InvalidStructure", Outcome(json));
    }

    private static string Profiles(params string[] profiles) =>
        "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"}"
        + string.Concat(profiles.Select(p => "," + p)) + "]}";

    private static string Named(string id, string name, string? folder) =>
        "{\"id\":" + JsonSerializer.Serialize(id) + ",\"name\":" + JsonSerializer.Serialize(name) + ",\"color\":\"#000000\""
        + (folder is null ? string.Empty : ",\"dataDirectory\":" + JsonSerializer.Serialize(folder)) + "}";

    [Theory]
    [InlineData("Work", true)]
    [InlineData("TestProfile2", true)]
    [InlineData("A", true)]
    [InlineData("work", true)]
    [InlineData("1Work", false)]
    [InlineData("Work-1", false)]
    [InlineData("Work Profile", false)]
    [InlineData("Wörk", false)]
    [InlineData("ask", false)]
    [InlineData("ASK", false)]
    [InlineData("personal", false)]
    [InlineData("CON", false)]
    [InlineData("nul", false)]
    [InlineData("Com1", false)]
    [InlineData("LPT9", false)]
    [InlineData("client-0123456789ABCDEF0123456789ABCDEF", false)]
    [InlineData("..", false)]
    [InlineData("", false)]
    public void NamedProfileIdsAreSafeFolderNames(string id, bool valid)
    {
        Assert.Equal(valid, ProfileIds.IsNamed(id));
        Assert.Equal(valid ? "Valid(schema=4,profiles=2,rules=0)" : "Rejected:InvalidProfile", Outcome(Profiles(Named(id, "X", "Chrome-X"))));
    }

    [Fact]
    public void NamedProfileIdsAreAtMostFortyCharacters()
    {
        Assert.True(ProfileIds.IsNamed("W" + new string('x', ProfileIds.MaxNamedIdLength - 1)));
        Assert.False(ProfileIds.IsNamed("W" + new string('x', ProfileIds.MaxNamedIdLength)));
    }

    [Fact]
    public void NamedProfileRequiresItsOwnDataFolder()
    {
        Assert.Equal("Rejected:InvalidProfile", Outcome(Profiles(Named("Work", "Work", null))));
        Assert.Equal("Valid(schema=4,profiles=2,rules=0)", Outcome(Profiles(Named("Work", "Work", "Chrome-Work"))));
        var work = new BrowserProfile("Work", "Work", "#000000", Archived: false);
        Assert.Throws<ArgumentException>(() => ProfileStorage.GetRelativeDataDirectory(work));
        Assert.Throws<ArgumentException>(() => ProfileStorage.GetRelativeDataDirectory("Work"));
        Assert.Equal(["Google", "Chrome-Work"], ProfileStorage.GetRelativeDataDirectory(work with { DataDirectory = "Chrome-Work" }));
    }

    [Theory]
    [InlineData("Chrome-Work", "Chrome-Work")]
    [InlineData("Chrome-Work", "chrome-work")]
    [InlineData("Chrome-Work", "CHROME-WORK")]
    public void TwoProfilesNeverShareOneDataFolder(string first, string second)
    {
        Assert.Equal("Rejected:InvalidProfile", Outcome(Profiles(Named("Work", "Work", first), Named("Office", "Office", second))));
        Assert.Equal("Rejected:InvalidProfile", Outcome(Profiles(Named("Work", "Work", first),
            Named("client-0123456789abcdef0123456789abcdef", "Client", second))));
    }

    [Fact]
    public void ProfileIdsAreUniqueIgnoringLetterCase()
    {
        Assert.Equal("Rejected:InvalidProfile", Outcome(Profiles(Named("Work", "Work", "Chrome-Work"), Named("work", "Office", "Chrome-Office"))));
        Assert.Equal("Rejected:InvalidProfile", Outcome(Profiles(Named("Personal", "Home", "Chrome-Home"))));
    }

    [Theory]
    [InlineData("Chrome-P")]
    [InlineData("Chrome-Work")]
    public void PersonalNeverHasADataFolder(string folder)
    {
        string json = "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\",\"dataDirectory\":" + JsonSerializer.Serialize(folder) + "}]}";
        Assert.Equal("Rejected:InvalidProfile", Outcome(json));
        Assert.False(ProfileStorage.AcceptsDataDirectory(ProfileIds.Personal));
    }

    [Fact]
    public void PublishedDemoConfigurationIsValidSchema4()
    {
        string path = TestData.FindRepositoryFile("examples", "config.demo.json")
            ?? throw new InvalidOperationException("examples/config.demo.json not found.");
        var demo = ConfigJson.Parse(File.ReadAllText(path));
        Assert.Equal(["Personal", "Work", "client-0123456789abcdef0123456789abcdef"], demo.Profiles.Select(p => p.Id));
        Assert.Equal("Chrome-Work", demo.FindProfile("Work")!.DataDirectory);
    }
}

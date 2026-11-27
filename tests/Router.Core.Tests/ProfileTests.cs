using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;
using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Core.Tests;

public sealed class ProfileTests
{
    // Harness D01-D06 (relative to %LOCALAPPDATA%).
    [Theory]
    [InlineData("Personal", "Google|Chrome|User Data")]
    [InlineData("Work", "Google|Chrome-Work")]
    [InlineData("TestProfile", "Google|Chrome-TestProfile")]
    [InlineData(TestData.Client, "Google|Chrome-Clients|" + TestData.Client)]
    public void DataDirectoriesStayWhereLegacyPutThem(string id, string expected)
    {
        Assert.Equal(expected, string.Join('|', ProfileStorage.GetRelativeDataDirectory(TestData.Generic.FindProfile(id)!)));
    }

    [Theory]
    [InlineData(ProfileIds.Personal)]
    [InlineData(TestData.Client)]
    public void FixedDataDirectorySegmentsCannotBeChangedThroughAList(string id)
    {
        var segments = ProfileStorage.GetRelativeDataDirectory(id);
        if (segments is IList<string> list)
        {
            // Assign the current value so running against the old code cannot corrupt the shared path.
            string original = list[0];
            Assert.Throws<NotSupportedException>(() => { list[0] = original; });
        }
    }

    [Theory]
    [InlineData("..\\..\\Windows")]
    [InlineData("client-0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("client-0123456789abcdef0123456789abcde")]
    [InlineData("Ask")]
    [InlineData("personal")]
    [InlineData("Work")]
    [InlineData("")]
    public void UnknownIdsHaveNoDataDirectory(string id)
    {
        Assert.Throws<ArgumentException>(() => ProfileStorage.GetRelativeDataDirectory(id));
    }

    [Fact]
    public void NewClientIdsAreValidAndUnique()
    {
        string a = ProfileIds.NewClientId(), b = ProfileIds.NewClientId();
        Assert.True(ProfileIds.IsClient(a));
        Assert.NotEqual(a, b);
    }

    [Theory]
    [InlineData("Personal", true)]
    [InlineData("Work", true)]
    [InlineData("TestProfile", false)]
    [InlineData(TestData.Client, false)]
    public void OnlyPersonalAndLockedProfilesAreProtected(string id, bool expected)
    {
        Assert.Equal(expected, ProfileLifecycle.IsLocked(TestData.Generic.FindProfile(id)!));
    }

    // Harness N01-N07 (rule editor input).
    [Theory]
    [InlineData("N01", "https://Example.COM/path?q=1", "example.com")]
    [InlineData("N02", "  sub.example.org.  ", "sub.example.org")]
    [InlineData("N03", "http://пример.рф/", "xn--e1afmkfd.xn--p1ai")]
    [InlineData("N04", "пример.рф", null)]
    [InlineData("N05", "https://127.0.0.1/", null)]
    [InlineData("N06", "localhost", null)]
    [InlineData("N07", "example.com/path", null)]
    public void HostInputMatchesLegacy(string id, string input, string? expected)
    {
        bool ok = HostInput.TryNormalize(input, out var host);
        Assert.True(expected == host && ok == (expected is not null), id + ": actual " + (host ?? "<rejected>"));
    }

    [Fact]
    public void AddClientAppendsActiveProfileWithUppercaseColor()
    {
        var (config, id) = ProfileLifecycle.AddClient(TestData.Generic, "  New Client  ", "#abcdef");
        var added = config.Profiles[^1];
        Assert.Equal(new BrowserProfile(id, "New Client", "#ABCDEF", false, Locked: false, DataDirectory: "Chrome-NewClient"), added);
        ConfigValidator.Validate(config);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ask")]
    [InlineData("client a")]
    [InlineData("PERSONAL")]
    [InlineData("tab\there")]
    public void AddClientRejectsInvalidOrDuplicateNames(string name)
    {
        Assert.Throws<ArgumentException>(() => ProfileLifecycle.AddClient(TestData.Generic, name, "#123456"));
    }

    [Fact]
    public void AddClientRejectsNamesLongerThan60()
    {
        Assert.Throws<ArgumentException>(() => ProfileLifecycle.AddClient(TestData.Generic, new string('x', 61), "#123456"));
        ProfileLifecycle.AddClient(TestData.Generic, new string('x', 60), "#123456");
    }

    [Fact]
    public void AddClientRejectsInvalidColor()
    {
        Assert.Throws<ArgumentException>(() => ProfileLifecycle.AddClient(TestData.Generic, "X", "red"));
    }

    [Fact]
    public void EditKeepsIdRulesAndDirectory()
    {
        var config = ProfileLifecycle.Edit(TestData.Generic, TestData.Client, "Client Renamed", "#000000");
        Assert.Equal(new BrowserProfile(TestData.Client, "Client Renamed", "#000000", false), config.FindProfile(TestData.Client));
        Assert.Equal(TestData.Generic.Rules, config.Rules);
    }

    [Fact]
    public void EditOfPermanentProfileChangesOnlyColor()
    {
        var config = ProfileLifecycle.Edit(TestData.Generic, ProfileIds.Personal, "Home", "#111111");
        Assert.Equal(new BrowserProfile("Personal", "Personal", "#111111", false, Locked: true), config.FindProfile(ProfileIds.Personal));
        ConfigValidator.Validate(config);
    }

    [Fact]
    public void EditMayKeepOwnNameInDifferentCase()
    {
        var config = ProfileLifecycle.Edit(TestData.Generic, TestData.Client, "CLIENT A", "#123456");
        Assert.Equal("CLIENT A", config.FindProfile(TestData.Client)!.Name);
    }

    [Theory]
    [InlineData(ProfileIds.Personal)]
    [InlineData("Work")]
    public void PermanentProfilesCannotBeArchivedOrRemoved(string id)
    {
        Assert.Throws<InvalidOperationException>(() => ProfileLifecycle.ToggleArchive(TestData.Generic, id));
        Assert.Throws<InvalidOperationException>(() => ProfileLifecycle.Remove(TestData.Generic, id));
    }

    [Fact]
    public void ArchiveAndRestoreKeepRules()
    {
        var archived = ProfileLifecycle.ToggleArchive(TestData.Generic, TestData.Client);
        Assert.True(archived.FindProfile(TestData.Client)!.Archived);
        Assert.Equal(TestData.Generic.Rules, archived.Rules);
        Assert.False(ProfileLifecycle.ToggleArchive(archived, TestData.Client).FindProfile(TestData.Client)!.Archived);
    }

    [Fact]
    public void RemoveTurnsRulesAndDefaultIntoAsk()
    {
        var config = TestData.Generic with { DefaultTarget = TestData.Client };
        var removed = ProfileLifecycle.Remove(config, TestData.Client);

        Assert.Null(removed.FindProfile(TestData.Client));
        Assert.Equal(ProfileIds.Ask, removed.DefaultTarget);
        Assert.Equal(ProfileIds.Ask, removed.Rules.Single(r => r.Domain == "client.example").Target);
        Assert.Equal(config.Rules.Count, removed.Rules.Count);
        ConfigValidator.Validate(removed);
    }

    [Fact]
    public void RemovingUnlockedNamedProfileIsAllowed()
    {
        var removed = ProfileLifecycle.Remove(TestData.Generic, "TestProfile");
        Assert.Equal(ProfileIds.Ask, removed.Rules.Single(r => r.Domain == "legacy.example").Target);
    }
}

using System.Text.Json;
using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;

namespace ChromeUrlRouter.Core.Tests;

/// <summary>v0.7 MSI M3: the configuration of a clean installation (user decision 26.11.2026).</summary>
public sealed class InitialConfigurationTests
{
    [Fact]
    public void MinimalHasOnlyPersonalNoRulesAndAsks()
    {
        var c = InitialConfiguration.Minimal;
        Assert.Equal(ProfileIds.Ask, c.DefaultTarget);
        Assert.Empty(c.Rules);
        var personal = Assert.Single(c.Profiles);
        Assert.Equal(ProfileIds.Personal, personal.Id);
        Assert.Equal("Personal", personal.Name);
        Assert.True(personal.Locked);
        Assert.False(personal.Archived);
        Assert.Null(personal.DataDirectory);
    }

    [Fact]
    public void MinimalSerializesAsValidSchema4AndRoundTrips()
    {
        string json = ConfigJson.Serialize(InitialConfiguration.Minimal);
        using (var doc = JsonDocument.Parse(json))
        {
            Assert.Equal(ConfigSchema.Current, doc.RootElement.GetProperty("schemaVersion").GetInt32());
            Assert.Equal(0, doc.RootElement.GetProperty("rules").GetArrayLength());
            Assert.Equal(1, doc.RootElement.GetProperty("profiles").GetArrayLength());
        }

        var parsed = ConfigJson.Parse(json);
        Assert.Equal(InitialConfiguration.Minimal.DefaultTarget, parsed.DefaultTarget);
        Assert.Equal(InitialConfiguration.Minimal.Profiles, parsed.Profiles);
        Assert.Empty(parsed.Rules);
    }

    [Fact]
    public void MinimalContainsNoClientProfilesOrDomains()
    {
        string json = ConfigJson.Serialize(InitialConfiguration.Minimal);
        Assert.DoesNotContain("Work", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TestProfile", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("icon", json, StringComparison.OrdinalIgnoreCase);
    }
}

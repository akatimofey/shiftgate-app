using ChromeUrlRouter.Core.Configuration;

namespace ChromeUrlRouter.Core.Tests;

/// <summary>
/// The installer step <c>--merge-seed</c> after OD-2: a schema 4 configuration is read and left untouched, the earlier
/// schemas are rejected without migration, and seed.json is never read.
/// </summary>
public sealed class SeedMergerTests
{
    private const string Current = """
        {"schemaVersion":4,"defaultTarget":"Ask",
         "rules":[{"domain":"example.com","target":"Personal","scope":"Exact"},
                  {"domain":"work.example.org","target":"Work","scope":"Subdomains"},
                  {"domain":"client.example.net","target":"TestProfile","scope":"Exact"}],
         "profiles":[{"id":"Personal","name":"Personal","color":"#375C41","locked":true},
                     {"id":"Work","name":"Work","color":"#005C96","dataDirectory":"Chrome-Work"},
                     {"id":"TestProfile","name":"Demo client","color":"#A6192D","dataDirectory":"Chrome-TestProfile"}]}
        """;

    private static string NoSeed() => throw new FileNotFoundException("seed.json must not be read");

    [Fact]
    public void Schema4IsKeptAsItIsWithoutReadingSeed()
    {
        var result = SeedMerger.Merge(Current, NoSeed);
        Assert.False(result.RequiresSave);
        Assert.Equal(ConfigJson.Parse(Current).Rules, result.Configuration.Rules);
        Assert.Equal(ConfigJson.Parse(Current).Profiles, result.Configuration.Profiles);
    }

    [Theory]
    [InlineData("V01", "{\"defaultTarget\":\"Ask\",\"rules\":[{\"domain\":\"own.example\",\"target\":\"Personal\"}]}")]
    [InlineData("V02", "{\"schemaVersion\":2,\"defaultTarget\":\"Ask\",\"rules\":[{\"domain\":\"own.example\",\"target\":\"Personal\",\"scope\":\"Exact\"}]}")]
    [InlineData("V03", "{\"schemaVersion\":3,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"}]}")]
    [InlineData("M4", "{\"schemaVersion\":2,\"rules\":[")]
    [InlineData("M5", "{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[]}")]
    [InlineData("V05", "{\"schemaVersion\":5,\"defaultTarget\":\"Ask\",\"rules\":[],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"}]}")]
    [InlineData("null", "null")]
    public void EarlierInvalidOrNewerConfigFailsWithoutReadingSeed(string id, string json)
    {
        Assert.True(Record.Exception(() => SeedMerger.Merge(json, NoSeed)) is ConfigException, id);
    }
}

using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Core.Tests;

/// <summary>F8: Unicode rule domains (hand-edited config.json) are compared in their punycode form.</summary>
public sealed class IdnRuleTests
{
    private const string Profiles = "\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"},{\"id\":\"Work\",\"name\":\"Work\",\"color\":\"#005C96\",\"dataDirectory\":\"Chrome-Work\"}]";

    private static RouterConfiguration Config(string rules) =>
        ConfigJson.Parse("{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[" + rules + "]," + Profiles + "}");

    [Theory]
    [InlineData("\u043f\u0440\u0438\u043c\u0435\u0440.\u0440\u0444", "xn--e1afmkfd.xn--p1ai")]
    [InlineData("\u041f\u0420\u0418\u041c\u0415\u0420.\u0420\u0424.", "xn--e1afmkfd.xn--p1ai")]
    [InlineData("b\u00fccher.example", "xn--bcher-kva.example")]
    [InlineData("Example.COM.", "example.com")]
    public void NormalizesToLowercasePunycode(string domain, string expected)
    {
        Assert.Equal(expected, HostNormalizer.Normalize(domain));
    }

    [Theory]
    [InlineData("https://\u043f\u0440\u0438\u043c\u0435\u0440.\u0440\u0444/page")]
    [InlineData("https://xn--e1afmkfd.xn--p1ai/page")]
    [InlineData("https://sub.\u043f\u0440\u0438\u043c\u0435\u0440.\u0440\u0444/")]
    public void UnicodeRuleDomainNowMatches(string raw)
    {
        var config = Config("{\"domain\":\"\u043f\u0440\u0438\u043c\u0435\u0440.\u0440\u0444\",\"target\":\"Work\"}");
        Assert.True(UrlPolicy.TryParse(raw, out var url));
        Assert.Equal("Work", RuleEngine.Resolve(config, url));
    }

    [Fact]
    public void UnicodeAndPunycodeTwinsAreDuplicates()
    {
        var error = Assert.Throws<ConfigException>(() => Config(
            "{\"domain\":\"\u043f\u0440\u0438\u043c\u0435\u0440.\u0440\u0444\",\"target\":\"Work\"},{\"domain\":\"xn--e1afmkfd.xn--p1ai\",\"target\":\"Personal\"}"));
        Assert.DoesNotContain("xn--", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void StoredDomainIsKeptAsWritten()
    {
        var config = Config("{\"domain\":\"\u043f\u0440\u0438\u043c\u0435\u0440.\u0440\u0444\",\"target\":\"Work\"}");
        Assert.Equal("\u043f\u0440\u0438\u043c\u0435\u0440.\u0440\u0444", Assert.Single(config.Rules).Domain);
        Assert.Equal("\u043f\u0440\u0438\u043c\u0435\u0440.\u0440\u0444", Assert.Single(ConfigJson.Parse(ConfigJson.Serialize(config)).Rules).Domain);
    }

    [Fact]
    public void AsciiHostsAreUnchanged()
    {
        Assert.Equal("a.work.example", HostNormalizer.Normalize("A.Work.Example."));
    }
}
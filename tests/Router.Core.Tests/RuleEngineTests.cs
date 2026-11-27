using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;
using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Core.Tests;

public sealed class RuleEngineTests
{
    private static string Route(RouterConfiguration config, string raw) =>
        UrlPolicy.TryParse(raw, out var url) ? RuleEngine.Resolve(config, url) : "Reject";

    // Harness G01-G29 and observed O05-O12 routing results.
    [Theory]
    [InlineData("G01", "https://EXAMPLE.com:8443/x", "Personal")]
    [InlineData("G02", "https://a.b.example.com/", "Personal")]
    [InlineData("G03", "https://deep.example.com/", "Work")]
    [InlineData("G04", "https://x.deep.example.com/", "Personal")]
    [InlineData("G05", "https://notexample.com/", "Ask")]
    [InlineData("G06", "https://example.com.evil.test/", "Ask")]
    [InlineData("G07", "http://пример.рф/", "Work")]
    [InlineData("G08", "https://sub.пример.рф/", "Work")]
    [InlineData("G09", "https://xn--e1afmkfd.xn--p1ai/", "Work")]
    [InlineData("G10", "https://127.0.0.1/", "Ask")]
    [InlineData("G11", "https://[::1]/", "Ask")]
    [InlineData("G16", "HTTPS://example.com/", "Personal")]
    [InlineData("G19", "https://example.com./", "Personal")]
    [InlineData("G21", "https://client.example/", TestData.Client)]
    [InlineData("G22", "https://sub.client.example/", "Ask")]
    [InlineData("G23", "https://old.example/", "Ask")]
    [InlineData("G24", "https://x.legacy.example/", "TestProfile")]
    [InlineData("G28", "https://safelinks.protection.outlook.com/", "Ask")]
    [InlineData("G29", "https://evil-safelinks.protection.outlook.com.example/", "Ask")]
    [InlineData("O05", "https://0x7f000001/", "Ask")]
    [InlineData("O06", "https://exam​ple.com/", "Personal")]
    [InlineData("O07", "https://ｅｘａｍｐｌｅ.com/", "Personal")]
    [InlineData("O09", "https://EXAMPLE.COM/%zz", "Personal")]
    [InlineData("O11", "https://ex_ample.com/", "Ask")]
    [InlineData("O12", "https://example.com#@evil.test", "Personal")]
    public void ResolvesLikeLegacy(string id, string raw, string expected)
    {
        Assert.True(expected == Route(TestData.Generic, raw), id + ": expected " + expected + ", actual " + Route(TestData.Generic, raw));
    }

    [Fact]
    public void RulesForTheSafeLinksHostItselfNeverApply()
    {
        var config = TestData.Generic with
        {
            Rules = [new RoutingRule("safelinks.protection.outlook.com", ProfileIds.Personal, MatchScope.Subdomains)],
        };
        Assert.Equal(ProfileIds.Ask, Route(config, "https://emea01.safelinks.protection.outlook.com/?url=https%3A%2F%2Funknown.example"));
    }

    // User decision 25.11.2026: the wrapped address decides; Chrome still receives the original link.
    [Theory]
    [InlineData("https://emea01.safelinks.protection.outlook.com/?url=https%3A%2F%2Fexample.com%2Fa&data=x", "Personal")]
    [InlineData("https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?url=https%3A%2F%2Fclient.example&locale=en-us", TestData.Client)]
    [InlineData("https://emea01.safelinks.protection.outlook.com/?url=https%3A%2F%2Fold.example", "Ask")]
    public void SafeLinksFollowTheRuleForTheWrappedAddress(string raw, string expected)
    {
        Assert.Equal(expected, Route(TestData.Generic, raw));
    }

    [Theory]
    [InlineData("https://safelinks.protection.outlook.com/")]
    [InlineData("https://emea01.safelinks.protection.outlook.com/?url=javascript%3Aalert(1)")]
    [InlineData("https://emea01.safelinks.protection.outlook.com/?url=https%3A%2F%2F127.0.0.1%2F")]
    [InlineData("https://emea01.safelinks.protection.outlook.com/?url=https%3A%2F%2Fxn--80ak6aa92e.com%2F")]
    [InlineData("https://emea01.safelinks.protection.outlook.com/?url=https%3A%2F%2Fx.safelinks.protection.outlook.com%2F%3Furl%3Dhttps%253A%252F%252Fexample.com")]
    [InlineData("https://NAM02.SAFELINKS.PROTECTION.OUTLOOK.COM./")]
    public void SafeLinksWithoutAUsableAddressAskEvenWhenDefaultIsAProfile(string raw)
    {
        var config = TestData.Generic with { DefaultTarget = ProfileIds.Personal };
        Assert.Equal(ProfileIds.Ask, Route(config, raw));
    }

    [Theory]
    [InlineData("Personal", true)]
    [InlineData(TestData.Client, true)]
    [InlineData(TestData.ArchivedClient, false)]
    [InlineData("Ask", false)]
    [InlineData("Nobody", false)]
    [InlineData(null, false)]
    public void IsActiveProfileExcludesAskArchivedAndUnknown(string? id, bool expected)
    {
        Assert.Equal(expected, RuleEngine.IsActiveProfile(TestData.Generic, id));
    }

    [Fact]
    public void F01_UnmatchedUsesActiveDefault()
    {
        var config = TestData.Generic with { DefaultTarget = ProfileIds.Personal, Rules = [] };
        Assert.Equal(ProfileIds.Personal, Route(config, "https://unknown.test/"));
    }

    [Fact]
    public void F02_ArchivedDefaultFallsBackToAsk()
    {
        var config = TestData.Generic with { DefaultTarget = TestData.ArchivedClient, Rules = [] };
        Assert.Equal(ProfileIds.Ask, Route(config, "https://unknown.test/"));
    }

    [Fact]
    public void LongestMatchingDomainWinsRegardlessOfOrder()
    {
        RoutingRule shorter = new("example.com", ProfileIds.Personal, MatchScope.Subdomains);
        RoutingRule longer = new("a.example.com", "Work", MatchScope.Subdomains);
        Assert.Equal("Work", Route(TestData.Generic with { Rules = [shorter, longer] }, "https://x.a.example.com/"));
        Assert.Equal("Work", Route(TestData.Generic with { Rules = [longer, shorter] }, "https://x.a.example.com/"));
    }

    [Fact]
    public void PathQueryAndFragmentNeverInfluenceRouting()
    {
        Assert.Equal(ProfileIds.Ask, Route(TestData.Generic, "https://unknown.test/example.com?u=https://example.com#example.com"));
    }

    // Port of the assertions in v0.3.1 Router.SelfTest (with synthetic domains).
    [Theory]
    [InlineData("https://work.example/", "Work")]
    [InlineData("https://genesys.work.example/a", "Work")]
    [InlineData("https://work.example.example.org/", "Ask")]
    [InlineData("https://notwork.example/", "Ask")]
    [InlineData("https://client.example.net/", "TestProfile")]
    [InlineData("https://SPECIAL.client.example.net./", "Personal")]
    [InlineData("https://example.org/?q=client.example.net", "Ask")]
    [InlineData("https://x.safelinks.protection.outlook.com/?url=https%3A%2F%2Fclient.example.net", "TestProfile")]
    public void LegacySelfTestRouting(string raw, string expected)
    {
        Assert.Equal(expected, Route(TestData.SelfTestConfig(), raw));
    }

    [Fact]
    public void LegacySelfTestClientLifecycle()
    {
        var config = TestData.SelfTestConfig();
        var (withClient, id) = ProfileLifecycle.AddClient(config, "New client", "#123456");
        withClient = withClient with { Rules = [.. withClient.Rules, new RoutingRule("client.example", id, MatchScope.Exact)] };
        ConfigValidator.Validate(withClient);
        Assert.Equal(id, Route(withClient, "https://client.example/"));

        var renamed = ProfileLifecycle.Edit(withClient, id, "Renamed client", "#123456");
        Assert.Equal(ProfileStorage.GetRelativeDataDirectory(id), ProfileStorage.GetRelativeDataDirectory(renamed.FindProfile(id)!.Id));
        Assert.Equal(id, Route(renamed, "https://client.example/"));

        var archived = ProfileLifecycle.ToggleArchive(renamed, id);
        Assert.Equal(ProfileIds.Ask, Route(archived, "https://client.example/"));
        Assert.Equal(id, Route(ProfileLifecycle.ToggleArchive(archived, id), "https://client.example/"));
    }
}

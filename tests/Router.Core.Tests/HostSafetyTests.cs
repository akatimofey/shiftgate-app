using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;
using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Core.Tests;

public sealed class HostSafetyTests
{
    private static HostSafetyInfo Analyze(string raw)
    {
        Assert.True(UrlPolicy.TryParse(raw, out var url));
        return HostSafety.Analyze(url);
    }

    [Theory]
    [InlineData("https://example.com/")]
    [InlineData("https://EXAMPLE.COM./")]
    [InlineData("https://127.0.0.1/")]
    public void OrdinaryHostsAreNotFlagged(string raw)
    {
        var info = Analyze(raw);
        Assert.False(info.IsInternational);
        Assert.False(info.IsLookalike);
        Assert.False(info.IsSafeLinks);
    }

    [Theory]
    [InlineData("http://пример.рф/")]
    [InlineData("https://xn--e1afmkfd.xn--p1ai/")]
    [InlineData("https://київ.укр/")]
    public void GenuineCyrillicDomainsAreInternationalButNotLookalikes(string raw)
    {
        var info = Analyze(raw);
        Assert.True(info.IsInternational);
        Assert.False(info.IsLookalike);
    }

    [Theory]
    [InlineData("https://xn--80ak6aa92e.com/")]
    [InlineData("https://аррӏе.com/")]
    [InlineData("https://pаypаl.com/")]
    [InlineData("https://gοοgle.com/")]
    public void LookalikeDomainsAreFlagged(string raw)
    {
        var info = Analyze(raw);
        Assert.True(info.IsInternational);
        Assert.True(info.IsLookalike);
        Assert.StartsWith("xn--", info.AsciiHost, StringComparison.Ordinal);
    }

    [Fact]
    public void UnicodeFormIsProvidedForDisplay()
    {
        var info = Analyze("https://xn--80ak6aa92e.com/");
        Assert.Equal("аррӏе.com", info.UnicodeHost);
    }

    [Fact]
    public void SafeLinksIsRecognised()
    {
        Assert.True(Analyze("https://eur01.safelinks.protection.outlook.com/?url=x").IsSafeLinks);
    }
}

public sealed class RuleEditingTests
{
    [Fact]
    public void AddsExactRuleFirstAndReplacesExistingOne()
    {
        var config = TestData.Generic;
        var updated = RuleEditing.SetExactRule(config, "Docs.Example.com.", "Work");
        Assert.NotNull(updated);
        Assert.Equal(new RoutingRule("docs.example.com", "Work", MatchScope.Exact), updated.Rules[0]);

        var replaced = RuleEditing.SetExactRule(updated, "docs.example.com", ProfileIds.Personal);
        Assert.NotNull(replaced);
        Assert.Single(replaced.Rules, r => r.Domain == "docs.example.com");
        Assert.Equal(ProfileIds.Personal, replaced.Rules[0].Target);
    }

    [Theory]
    [InlineData("127.0.0.1", "Personal")]
    [InlineData("localhost", "Personal")]
    [InlineData("docs.example.com", TestData.ArchivedClient)]
    [InlineData("docs.example.com", "Ask")]
    [InlineData("docs.example.com", "client-00000000000000000000000000000000")]
    public void RefusesInvalidHostOrInactiveProfile(string host, string profile)
    {
        Assert.Null(RuleEditing.SetExactRule(TestData.Generic, host, profile));
    }
}

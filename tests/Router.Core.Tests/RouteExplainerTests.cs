using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Core.Tests;

public sealed class RouteExplainerTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyInput(string? raw)
    {
        Assert.Equal(RouteExplanationKind.Empty, RouteExplainer.Explain(TestData.Generic, raw).Kind);
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://user@example.com/")]
    public void InvalidInput(string raw)
    {
        Assert.Equal(RouteExplanationKind.Invalid, RouteExplainer.Explain(TestData.Generic, raw).Kind);
    }

    [Fact]
    public void MatchedRuleAndProfileAreReported()
    {
        var e = RouteExplainer.Explain(TestData.Generic, "  https://x.deep.example.com/a?b=1  ");
        Assert.Equal(RouteExplanationKind.Profile, e.Kind);
        Assert.Equal("example.com", e.MatchedRule?.Domain);
        Assert.Equal("Personal", e.Profile?.Id);
    }

    [Fact]
    public void ArchivedTargetAsksAndNamesTheProfile()
    {
        var e = RouteExplainer.Explain(TestData.Generic, "https://old.example/");
        Assert.Equal(RouteExplanationKind.Ask, e.Kind);
        Assert.True(e.Profile?.Archived);
    }

    [Fact]
    public void UnknownHostUsesDefault()
    {
        var e = RouteExplainer.Explain(TestData.Generic, "https://unknown.test/");
        Assert.Equal(RouteExplanationKind.Ask, e.Kind);
        Assert.Null(e.MatchedRule);
        var personalDefault = RouteExplainer.Explain(TestData.Generic with { DefaultTarget = "Personal" }, "https://unknown.test/");
        Assert.Equal(RouteExplanationKind.Profile, personalDefault.Kind);
        Assert.Null(personalDefault.MatchedRule);
    }

    [Fact]
    public void SafeLinksWins()
    {
        var config = TestData.Generic with { Rules = [new RoutingRule("safelinks.protection.outlook.com", "Personal", MatchScope.Subdomains)] };
        Assert.Equal(RouteExplanationKind.SafeLinks, RouteExplainer.Explain(config, "https://eur01.safelinks.protection.outlook.com/").Kind);
    }

    [Theory]
    [InlineData("https://a.b.example.com/")]
    [InlineData("https://client.example/")]
    [InlineData("https://sub.client.example/")]
    [InlineData("https://old.example/")]
    [InlineData("https://unknown.test/")]
    public void AgreesWithRuleEngine(string raw)
    {
        Assert.True(UrlPolicy.TryParse(raw, out var url));
        string resolved = RuleEngine.Resolve(TestData.Generic, url);
        var e = RouteExplainer.Explain(TestData.Generic, raw);
        Assert.Equal(resolved, e.Kind == RouteExplanationKind.Profile ? e.Profile!.Id : "Ask");
    }

    [Theory]
    [InlineData("https://x.safelinks.protection.outlook.com/?url=https%3A%2F%2Fdeep.example.com", "deep.example.com", "Work", RouteExplanationKind.Profile, "Work", true)]
    [InlineData("https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?url=https%3A%2F%2Fclient.example", "client.example", TestData.Client, RouteExplanationKind.Profile, TestData.Client, true)]
    [InlineData("https://x.safelinks.protection.outlook.com/?url=https%3A%2F%2Fold.example", "old.example", TestData.ArchivedClient, RouteExplanationKind.Ask, "Ask", true)]
    [InlineData("https://x.safelinks.protection.outlook.com/?url=https%3A%2F%2Fmissing.example", "missing.example", null, RouteExplanationKind.Ask, "Ask", true)]
    [InlineData("https://x.safelinks.protection.outlook.com/", null, null, RouteExplanationKind.SafeLinks, "Ask", false)]
    public void SafeLinksKeepDecisionAndExplanationInAgreement(
        string raw, string? domain, string? profile, RouteExplanationKind kind, string target, bool viaSafeLinks)
    {
        var config = TestData.Generic with
        {
            DefaultTarget = "Personal",
            Rules = [.. TestData.Generic.Rules, new RoutingRule("missing.example", "Missing", MatchScope.Exact)],
        };

        Assert.True(UrlPolicy.TryParse(raw, out var url));
        Assert.Equal(target, RuleEngine.Resolve(config, url));
        var explanation = RouteExplainer.Explain(config, raw);
        Assert.Equal((kind, domain, profile, viaSafeLinks),
            (explanation.Kind, explanation.MatchedRule?.Domain, explanation.Profile?.Id, explanation.ViaSafeLinks));
    }
}

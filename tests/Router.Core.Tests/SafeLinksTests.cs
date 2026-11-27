using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Core.Tests;

/// <summary>Safe Links wrappers (Outlook and Teams). Synthetic addresses only.</summary>
public sealed class SafeLinksTests
{
    private const string Teams = "https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?url=https%3A%2F%2Fgithub.example%2Forg%2Frepo%3Ftab%3D1&locale=en-us&dest=x";
    private const string Outlook = "https://eur01.safelinks.protection.outlook.com/?url=https%3A%2F%2Fdocs.example.com%2Fa&data=05%7Cabc&reserved=0";

    private static Uri U(string raw)
    {
        Assert.True(UrlPolicy.TryParse(raw, out var url), raw);
        return url;
    }

    [Theory]
    [InlineData(Teams, true)]
    [InlineData(Outlook, true)]
    [InlineData("https://TEAMS.public.onecdn.static.microsoft/Evergreen-Assets/SafeLinks/2/x.html?url=a", true)]
    [InlineData("https://teams.public.onecdn.static.microsoft/evergreen-assets/icons/a.png", false)]
    [InlineData("https://safelinks.example.com/?url=https%3A%2F%2Fa.example", false)]
    [InlineData("https://teams.public.onecdn.static.microsoft.evil.example/evergreen-assets/safelinks/x", false)]
    public void RecognizesWrappers(string raw, bool expected)
    {
        Assert.Equal(expected, SafeLinks.IsWrapper(U(raw)));
    }

    [Theory]
    [InlineData(Teams, "https://github.example/org/repo?tab=1")]
    [InlineData(Outlook, "https://docs.example.com/a")]
    public void ReadsTheWrappedAddressForDisplay(string raw, string expected)
    {
        Assert.True(SafeLinks.TryGetDestination(U(raw), out var destination));
        Assert.Equal(expected, destination.OriginalString);
    }

    [Theory]
    [InlineData("https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?url=javascript%3Aalert(1)")]
    [InlineData("https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?locale=en-us")]
    [InlineData("https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?url=%E0%A4%A")]
    [InlineData("https://example.com/?url=https%3A%2F%2Fa.example")]
    public void NoDestinationWithoutAValidWebLinkInAWrapper(string raw)
    {
        Assert.False(SafeLinks.TryGetDestination(U(raw), out _));
    }

    [Theory]
    [InlineData("url=https%3A%2F%2Fexample.com&url=https%3A%2F%2Fexample.com", false)]
    [InlineData("url=https%3A%2F%2Fexample.com&URL=https%3A%2F%2Fclient.example", false)]
    [InlineData("url=https%3A%2F%2Fexample.com&%75%72%6c=https%3A%2F%2Fclient.example", false)]
    [InlineData("url=https%3A%2F%2Fexample.com&url=", false)]
    [InlineData("url=https%3A%2F%2Fexample.com&URL", false)]
    [InlineData("url=&url=https%3A%2F%2Fexample.com", false)]
    [InlineData("url", false)]
    [InlineData("url=https%3A%2F%2Fexample.com%2F%ZZ", false)]
    [InlineData("url=mailto%3Ademo%40example.com", false)]
    [InlineData("url=https%3A%2F%2F127.0.0.1", false)]
    [InlineData("url=https%3A%2F%2Fx.safelinks.protection.outlook.com%2F", false)]
    [InlineData("url=https%3A%2F%2Fxn--80ak6aa92e.example", false)]
    [InlineData("UrL=https%3A%2F%2Fexample.com&data=1", true)]
    [InlineData("%75%72%6C=https%3A%2F%2Fexample.com&data=1", true)]
    [InlineData("url=https%3A%2F%2Fexample.com#&url=ignored", true)]
    public void LocalQueryGrammarAgreesAcrossBothForms(string query, bool routable)
    {
        foreach (string wrapper in new[] {
            "https://one.safelinks.protection.outlook.com/?",
            "https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?" })
        {
            string raw = wrapper + query;
            Uri url = U(raw);
            Assert.Equal(routable, SafeLinks.TryGetRoutableDestination(url, out _));
            Assert.Equal(routable ? "Personal" : "Ask", RuleEngine.Resolve(TestData.Generic, url));
            Assert.Equal(routable ? RouteExplanationKind.Profile : RouteExplanationKind.SafeLinks,
                RouteExplainer.Explain(TestData.Generic, raw).Kind);
            Assert.Equal(routable, HistoryUrlSanitizer.TryPrepare(raw, removeSensitiveData: true, out var metadata));
            if (routable)
            {
                Assert.Equal(new HistoryRecord(HistoryEntryKind.SafeLinkMetadata, "example.com"), metadata);
            }

            Assert.True(HistoryUrlSanitizer.TryPrepare(raw, removeSensitiveData: false, out var full));
            Assert.Equal(raw, full.Value);
        }
    }

    [Fact]
    public void TeamsWrapperFollowsTheWrappedAddressNotItsOwnHost()
    {
        var config = ConfigJson.Parse("{\"schemaVersion\":4,\"defaultTarget\":\"Ask\",\"rules\":[{\"domain\":\"teams.public.onecdn.static.microsoft\",\"target\":\"Work\"},{\"domain\":\"github.example\",\"target\":\"Personal\"}],\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"},{\"id\":\"Work\",\"name\":\"Work\",\"color\":\"#005C96\",\"dataDirectory\":\"Chrome-Work\"}]}");
        Assert.Equal("Personal", RuleEngine.Resolve(config, U(Teams)));
        var explained = RouteExplainer.Explain(config, Teams);
        Assert.Equal((RouteExplanationKind.Profile, "github.example", true), (explained.Kind, explained.MatchedRule!.Domain, explained.ViaSafeLinks));
        Assert.True(HostSafety.Analyze(U(Teams)).IsSafeLinks);
        Assert.Equal("Ask", RuleEngine.Resolve(config, U("https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?locale=en-us")));
        Assert.Equal(RouteExplanationKind.SafeLinks, RouteExplainer.Explain(config, "https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/x.html").Kind);

        // Other files on the same CDN host are ordinary links and follow the rules.
        Assert.Equal("Work", RuleEngine.Resolve(config, U("https://teams.public.onecdn.static.microsoft/evergreen-assets/icons/a.png")));
    }
}
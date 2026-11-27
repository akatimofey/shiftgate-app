using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Core.Tests;

public sealed class UrlPolicyTests
{
    [Theory]
    [InlineData("https://example.com/")]
    [InlineData("http://example.com/")]
    [InlineData("HTTPS://example.com/")]
    [InlineData("https://EXAMPLE.com:8443/x")]
    [InlineData("https://example.com./")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("https://[::1]/")]
    [InlineData("http://\u043f\u0440\u0438\u043c\u0435\u0440.\u0440\u0444/")]
    [InlineData("https://example.com/?a=1&b=%22%20#fragment")]
    public void AcceptsHttpAndHttpsUrls(string raw)
    {
        Assert.True(UrlPolicy.TryParse(raw, out var url));
        Assert.NotNull(url);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("file:///C:/x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("--incognito")]
    [InlineData("ftp://example.com/")]
    [InlineData("//example.com/")]
    [InlineData("https://user@example.com/")]
    [InlineData("https://work.example@evil.example/")]
    [InlineData("https://example.com%2F@evil.test/")]
    [InlineData("https://example.com/\"")]
    [InlineData("https://example.com/\n")]
    [InlineData("https://example.com/\t")]
    [InlineData("https://example.com/ a")]
    [InlineData("https://example.com/\u00a0")]
    [InlineData("https://example.com/\\foo")]
    [InlineData("https://example.com\\@evil.test/")]
    public void RejectsEverythingElse(string? raw)
    {
        Assert.False(UrlPolicy.TryParse(raw, out var url));
        Assert.Null(url);
    }

    // Observed legacy (.NET Framework 4.8) behaviour, artifacts/legacy/harness.txt, cases O01-O12.
    [Theory]
    [InlineData("O01", "https://%65xample.com/", false)]
    [InlineData("O02", "https:example.com", false)]
    [InlineData("O03", "https:///example.com", false)]
    [InlineData("O04", "https://example..com/", false)]
    [InlineData("O05", "https://0x7f000001/", true)]
    [InlineData("O06", "https://exam\u200bple.com/", true)]
    [InlineData("O07", "https://\uff45\uff58\uff41\uff4d\uff50\uff4c\uff45.com/", true)]
    [InlineData("O09", "https://EXAMPLE.COM/%zz", true)]
    [InlineData("O10", "http://example.com:99999/", false)]
    [InlineData("O11", "https://ex_ample.com/", true)]
    [InlineData("O12", "https://example.com#@evil.test", true)]
    public void MatchesLegacyParserOnEdgeCases(string id, string raw, bool legacyAccepted)
    {
        Assert.True(UrlPolicy.TryParse(raw, out _) == legacyAccepted, id);
    }

    [Fact]
    public void O08_VeryLongUrlIsRefusedSinceF11()
    {
        // v0.3.1 accepted it and failed later inside CreateProcess; v0.4 refuses it up front with its own message.
        string raw = "https://example.com/" + new string('a', 40000);
        Assert.False(UrlPolicy.TryParse(raw, out _));
        Assert.True(UrlPolicy.IsTooLong(raw));
    }

    [Fact]
    public void LengthLimitBoundary()
    {
        string prefix = "https://example.com/";
        string atLimit = prefix + new string('a', UrlPolicy.MaxLength - prefix.Length);
        Assert.Equal(UrlPolicy.MaxLength, atLimit.Length);
        Assert.True(UrlPolicy.TryParse(atLimit, out _));
        Assert.False(UrlPolicy.IsTooLong(atLimit));
        Assert.False(UrlPolicy.TryParse(atLimit + "a", out _));
        Assert.True(UrlPolicy.IsTooLong(atLimit + "a"));
    }

    [Theory]
    [InlineData("HTTPS://example.com/", true)]
    [InlineData("http://example.com/", true)]
    [InlineData("file:///C:/", false)]
    [InlineData("--incognito", false)]
    public void TooLongIsReportedOnlyForWebLinks(string prefix, bool web)
    {
        Assert.Equal(web, UrlPolicy.IsTooLong(prefix + new string('a', UrlPolicy.MaxLength)));
    }

    [Fact]
    public void KeepsTheOriginalStringUntouched()
    {
        const string raw = "https://Example.com/a%20b?q=%22x%22#Frag";
        Assert.True(UrlPolicy.TryParse(raw, out var url));
        Assert.Equal(raw, url.OriginalString);
    }
}

using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Core.Tests;

/// <summary>"Remove sensitive URL data" for Link History. Synthetic addresses only.</summary>
public sealed class HistoryUrlSanitizerTests
{
    private const string Teams = "https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?url=https%3A%2F%2Fgithub.example%2Forg%2Frepo%3Ftab%3D1&locale=en-us&dest=x";
    private const string Outlook = "https://eur01.safelinks.protection.outlook.com/?url=https%3A%2F%2Fdocs.example.com%2Fa%3Ftoken%3DSECRET&data=05%7Cabc&reserved=0";

    private static HistoryRecord Sanitize(string raw)
    {
        Assert.True(HistoryUrlSanitizer.TryPrepare(raw, removeSensitiveData: true, out var record), raw);
        return record;
    }

    [Theory]
    [InlineData("https://login.example/callback?token=SECRET#frag")]
    [InlineData(Teams)]
    [InlineData(Outlook)]
    [InlineData("http://a.example:8080/x?y=1")]
    public void FilterOffKeepsTheLinkUnchanged(string raw)
    {
        Assert.True(HistoryUrlSanitizer.TryPrepare(raw, removeSensitiveData: false, out var record));
        Assert.Equal(new HistoryRecord(HistoryEntryKind.Full, raw), record);
    }

    [Theory]
    [InlineData("https://docs.example.com/")]
    [InlineData("https://docs.example.com")]
    [InlineData("https://docs.example.com/a/b/c.html")]
    [InlineData("https://Docs.Example.com/Case/Kept")]
    [InlineData("https://docs.example.com/a%20b/%D1%84")]
    public void LinksWithoutQueryOrFragmentAreKeptAsTheyWere(string raw)
    {
        Assert.Equal(new HistoryRecord(HistoryEntryKind.Full, raw), Sanitize(raw));
    }

    [Theory]
    [InlineData("https://docs.example.com/a?x=1", "https://docs.example.com/a")]
    [InlineData("https://docs.example.com/a?x=1&x=2&x=3", "https://docs.example.com/a")]
    [InlineData("https://docs.example.com/a?", "https://docs.example.com/a")]
    [InlineData("https://docs.example.com?x=1", "https://docs.example.com/")]
    [InlineData("https://docs.example.com/a%20b/%D1%84?q=%D1%84%20x", "https://docs.example.com/a%20b/%D1%84")]
    [InlineData("https://docs.example.com/p?next=https%3A%2F%2Fother.example%2F%3Fa%3D1", "https://docs.example.com/p")]
    public void QueryParametersAreRemovedWhateverTheirNames(string raw, string expected)
    {
        Assert.Equal(new HistoryRecord(HistoryEntryKind.Sanitized, expected), Sanitize(raw));
    }

    [Theory]
    [InlineData("https://login.example/oauth2/authorize?client_id=abc&redirect_uri=https%3A%2F%2Fapp.example%2Fcb&state=S&code_challenge=C", "https://login.example/oauth2/authorize")]
    [InlineData("https://app.example/cb?code=SECRET-CODE&state=S", "https://app.example/cb")]
    [InlineData("https://app.example/cb#access_token=SECRET&token_type=bearer", "https://app.example/cb")]
    [InlineData("https://sso.example/saml2?SAMLRequest=fZJNT8Mw&RelayState=abc", "https://sso.example/saml2")]
    [InlineData("https://sso.example/login?jwt=eyJhbGciOiJIUzI1NiJ9.e30.SECRET", "https://sso.example/login")]
    public void OAuthAndSsoSecretsAreRemoved(string raw, string expected)
    {
        var record = Sanitize(raw);
        Assert.Equal(new HistoryRecord(HistoryEntryKind.Sanitized, expected), record);
        Assert.DoesNotContain("SECRET", record.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://app.example/#/inbox/123", "https://app.example/")]
    [InlineData("https://app.example/mail/#!/thread?id=SECRET", "https://app.example/mail/")]
    [InlineData("https://app.example/doc#section-2", "https://app.example/doc")]
    [InlineData("https://app.example/doc?x=1#y", "https://app.example/doc")]
    [InlineData("https://app.example/doc#", "https://app.example/doc")]
    public void FragmentsAndSpaRoutesAreRemoved(string raw, string expected)
    {
        Assert.Equal(new HistoryRecord(HistoryEntryKind.Sanitized, expected), Sanitize(raw));
    }

    [Theory]
    [InlineData("https://user:password@docs.example.com/a")]
    [InlineData("https://user@docs.example.com/a?x=1")]
    [InlineData("https://:pw@docs.example.com/")]
    public void LinksWithEmbeddedCredentialsAreNeverSaved(string raw)
    {
        // UrlPolicy refuses them, so they are never opened; history saves nothing either way.
        Assert.False(UrlPolicy.TryParse(raw, out _));
        Assert.False(HistoryUrlSanitizer.TryPrepare(raw, removeSensitiveData: true, out _));
        Assert.False(HistoryUrlSanitizer.TryPrepare(raw, removeSensitiveData: false, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("not a url")]
    [InlineData("ftp://files.example/a")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("https://docs.example.com/a b?x=1")]
    [InlineData("https://docs.example.com/a\\b?x=1")]
    [InlineData("https://docs.example.com/\"?x=1")]
    [InlineData("https:///nohost?x=1")]
    public void MalformedLinksAreNotSaved(string? raw)
    {
        Assert.False(HistoryUrlSanitizer.TryPrepare(raw, removeSensitiveData: true, out _));
        Assert.False(HistoryUrlSanitizer.TryPrepare(raw, removeSensitiveData: false, out _));
    }

    [Theory]
    [InlineData("https://docs.example.com:443/a?x=1", "https://docs.example.com/a")]
    [InlineData("http://docs.example.com:80/a?x=1", "http://docs.example.com/a")]
    [InlineData("https://docs.example.com:8443/a?x=1", "https://docs.example.com:8443/a")]
    [InlineData("http://127.0.0.1:8080/a?x=1", "http://127.0.0.1:8080/a")]
    [InlineData("http://[::1]:8080/a?x=1", "http://[::1]:8080/a")]
    [InlineData("https://[2001:db8::1]/a#b", "https://[2001:db8::1]/a")]
    public void PortsAndIpAddressesSurvive(string raw, string expected)
    {
        Assert.Equal(new HistoryRecord(HistoryEntryKind.Sanitized, expected), Sanitize(raw));
    }

    [Fact]
    public void InternationalizedHostsStayTheSameHost()
    {
        var record = Sanitize("https://bücher.example/katalog?id=SECRET");
        Assert.Equal(HistoryEntryKind.Sanitized, record.Kind);
        Assert.DoesNotContain("SECRET", record.Value, StringComparison.Ordinal);
        Assert.True(UrlPolicy.TryParse(record.Value, out var saved));
        Assert.Equal("xn--bcher-kva.example", saved.IdnHost);
        Assert.Equal("/katalog", saved.AbsolutePath);
    }

    [Fact]
    public void ResultIsAlwaysAValidRouterLinkAndDeterministic()
    {
        string[] samples =
        [
            "https://docs.example.com/a/./b/../c?x=1",
            "HTTPS://DOCS.EXAMPLE.COM/A?X=1",
            "https://docs.example.com/%2e%2e/x?y",
            "https://docs.example.com/a;b=c?x=1",
        ];
        foreach (string raw in samples)
        {
            var first = Sanitize(raw);
            Assert.Equal(first, Sanitize(raw));
            Assert.True(UrlPolicy.TryParse(first.Value, out var saved), raw);
            Assert.Empty(saved.Query);
            Assert.Empty(saved.Fragment);
            Assert.Empty(saved.UserInfo);
        }
    }

    [Theory]
    [InlineData(Teams, "github.example")]
    [InlineData(Outlook, "docs.example.com")]
    public void SafeLinksKeepOnlyTheVerifiedDestinationHost(string raw, string host)
    {
        var record = Sanitize(raw);
        Assert.Equal(new HistoryRecord(HistoryEntryKind.SafeLinkMetadata, host), record);

        // Neither the wrapper nor an openable form of the wrapped address is saved.
        Assert.DoesNotContain("safelinks", record.Value, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("://", record.Value, StringComparison.Ordinal);
        Assert.False(UrlPolicy.TryParse(record.Value, out _));
    }

    [Theory]
    [InlineData("https://eur01.safelinks.protection.outlook.com/?data=05%7Cabc")]
    [InlineData("https://eur01.safelinks.protection.outlook.com/?url=javascript%3Aalert(1)")]
    [InlineData("https://eur01.safelinks.protection.outlook.com/?url=%E0%A4%A")]
    [InlineData("https://eur01.safelinks.protection.outlook.com/?url=https%3A%2F%2F10.0.0.1%2Fa")]
    [InlineData("https://eur01.safelinks.protection.outlook.com/?url=https%3A%2F%2F%5B2001%3Adb8%3A%3A1%5D%2Fa")]
    [InlineData("https://eur01.safelinks.protection.outlook.com/?url=https%3A%2F%2Fnam02.safelinks.protection.outlook.com%2F%3Furl%3Dhttps%253A%252F%252Fa.example")]
    [InlineData("https://eur01.safelinks.protection.outlook.com/?url=https%3A%2F%2Fxn--80ak6aa92e.com%2F")]
    [InlineData("https://eur01.safelinks.protection.outlook.com/")]
    [InlineData("https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?locale=en-us")]
    [InlineData("https://teams.public.onecdn.static.microsoft/evergreen-assets/safelinks/2/atp-safelinks.html?url=https%3A%2F%2Fuser%3Apw%40a.example%2F")]
    public void SafeLinksWithoutAVerifiableDestinationAreNotSaved(string raw)
    {
        Assert.False(HistoryUrlSanitizer.TryPrepare(raw, removeSensitiveData: true, out _));

        // The link itself is still valid and opens unchanged; only history skips it.
        Assert.True(UrlPolicy.TryParse(raw, out _));
    }
}

using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Windows.Localization;
using ChromeUrlRouter.Windows.Settings;

namespace ChromeUrlRouter.Windows.Tests;

public sealed class SettingsLogicTests
{
    private static readonly RouterConfiguration Config = ConfigJson.Parse("""
        {"schemaVersion":4,"defaultTarget":"Ask","rules":[
          {"domain":"example.com","target":"Personal","scope":"Exact"},
          {"domain":"work.example.org","target":"Work","scope":"Subdomains"},
          {"domain":"hr.example.org","target":"Work","scope":"Exact"},
          {"domain":"orphan.example","target":"Ask","scope":"Exact"}],
         "profiles":[{"id":"Personal","name":"Personal","color":"#375C41"},{"id":"Work","name":"Office","color":"#005C96","dataDirectory":"Chrome-Work"}]}
        """);

    [Theory]
    [InlineData(null, "*", 4)]
    [InlineData("", "Work", 2)]
    [InlineData("EXAMPLE.ORG", "*", 2)]
    [InlineData("offi", "*", 2)]
    [InlineData("ask", "*", 1)]
    [InlineData("hr", "Personal", 0)]
    [InlineData("  work  ", "Work", 1)]
    public void FiltersByTextAndProfile(string? query, string profile, int expected)
    {
        Assert.Equal(expected, RuleFilter.Apply(Config, query, profile, "Ask every time").Count);
    }

    [Fact]
    public void CountsRulesPerProfile()
    {
        Assert.Equal(2, RuleFilter.CountFor(Config, "Work"));
        Assert.Equal(0, RuleFilter.CountFor(Config, "Nobody"));
    }

    [Theory]
    [InlineData(0, "0 rules", "0 правил")]
    [InlineData(1, "1 rule", "1 правило")]
    [InlineData(2, "2 rules", "2 правила")]
    [InlineData(4, "4 rules", "4 правила")]
    [InlineData(5, "5 rules", "5 правил")]
    [InlineData(11, "11 rules", "11 правил")]
    [InlineData(12, "12 rules", "12 правил")]
    [InlineData(21, "21 rules", "21 правило")]
    [InlineData(22, "22 rules", "22 правила")]
    [InlineData(25, "25 rules", "25 правил")]
    public void RuleCountUsesPluralRules(int count, string en, string uk)
    {
        Assert.Equal(en, UiStrings.RuleCount("en", count));
        Assert.Equal(uk, UiStrings.RuleCount("uk", count));
    }
}

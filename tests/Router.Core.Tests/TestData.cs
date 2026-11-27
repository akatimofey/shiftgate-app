using ChromeUrlRouter.Core.Configuration;

namespace ChromeUrlRouter.Core.Tests;

/// <summary>Synthetic, neutral fixtures. "Work" and "TestProfile" are named profile IDs with their own data folders.</summary>
internal static class TestData
{
    public const string Client = "client-0123456789abcdef0123456789abcdef";
    public const string ArchivedClient = "client-fedcba9876543210fedcba9876543210";

    /// <summary>Personal + Work profiles JSON fragment used by the V-cases.</summary>
    public const string P3 =
        "\"profiles\":[{\"id\":\"Personal\",\"name\":\"Personal\",\"color\":\"#375C41\"},{\"id\":\"Work\",\"name\":\"Work\",\"color\":\"#005C96\",\"dataDirectory\":\"Chrome-Work\"}]";

    /// <summary>Harness "G" configuration: generic routing incl. IDN, archived client and a rule without scope.</summary>
    public const string GenericJson = """
        {
          "schemaVersion": 4,
          "defaultTarget": "Ask",
          "rules": [
            { "domain": "example.com", "target": "Personal", "scope": "Subdomains" },
            { "domain": "deep.example.com", "target": "Work", "scope": "Exact" },
            { "domain": "client.example", "target": "client-0123456789abcdef0123456789abcdef", "scope": "Exact" },
            { "domain": "old.example", "target": "client-fedcba9876543210fedcba9876543210", "scope": "Subdomains" },
            { "domain": "xn--e1afmkfd.xn--p1ai", "target": "Work", "scope": "Subdomains" },
            { "domain": "legacy.example", "target": "TestProfile" }
          ],
          "profiles": [
            { "id": "Personal", "name": "Personal", "color": "#375C41", "archived": false, "locked": true },
            { "id": "Work", "name": "Work", "color": "#005C96", "archived": false, "locked": true, "dataDirectory": "Chrome-Work" },
            { "id": "TestProfile", "name": "Test Profile", "color": "#A6192D", "archived": false, "dataDirectory": "Chrome-TestProfile" },
            { "id": "client-0123456789abcdef0123456789abcdef", "name": "Client A", "color": "#123456", "archived": false },
            { "id": "client-fedcba9876543210fedcba9876543210", "name": "Client B", "color": "#654321", "archived": true }
          ]
        }
        """;

    public static RouterConfiguration Generic => ConfigJson.Parse(GenericJson);

    /// <summary>The routing cases of the original self-test, with neutral profiles and synthetic domains.</summary>
    public static RouterConfiguration SelfTestConfig() => ConfigJson.Parse("""
        {"schemaVersion":4,"defaultTarget":"Ask","rules":[
          {"domain":"work.example","target":"Work"},
          {"domain":"client.example.net","target":"TestProfile"},
          {"domain":"special.client.example.net","target":"Personal"}],
         "profiles":[
          {"id":"Personal","name":"Personal","color":"#375C41","locked":true},
          {"id":"Work","name":"Work","color":"#005C96","locked":true,"dataDirectory":"Chrome-Work"},
          {"id":"TestProfile","name":"Test Profile","color":"#A6192D","dataDirectory":"Chrome-TestProfile"}]}
        """);

    public static string? FindRepositoryFile(params string[] relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ChromeUrlRouter.slnx")))
        {
            dir = dir.Parent;
        }

        if (dir is null)
        {
            return null;
        }

        string path = Path.Combine([dir.FullName, .. relative]);
        return File.Exists(path) ? path : null;
    }
}

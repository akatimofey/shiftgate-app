namespace ChromeUrlRouter.Core.Configuration;

/// <param name="Configuration">The configuration as read.</param>
/// <param name="RequiresSave">Always false since OD-2: there is nothing to migrate, so nothing is written.</param>
public sealed record SeedMergeResult(RouterConfiguration Configuration, bool RequiresSave);

/// <summary>
/// Installer step <c>--merge-seed</c>, kept for the CLI contract and its exit codes: the configuration must parse as
/// schema 4 and is left untouched. Configurations of the earlier private builds (schema 0, 2 and 3) are rejected by
/// <see cref="ConfigJson.Parse"/> (fail closed), and seed.json is never read.
/// </summary>
public static class SeedMerger
{
    /// <param name="originalJson">Current config.json text.</param>
    /// <param name="readSeedJson">Not called any more; kept so that callers keep one signature.</param>
    /// <exception cref="ConfigException">The configuration is invalid or of an earlier schema; nothing must be written.</exception>
    public static SeedMergeResult Merge(string originalJson, Func<string> readSeedJson)
    {
        ArgumentNullException.ThrowIfNull(readSeedJson);
        return new SeedMergeResult(ConfigJson.Parse(originalJson), RequiresSave: false);
    }
}

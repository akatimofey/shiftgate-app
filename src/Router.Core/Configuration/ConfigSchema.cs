namespace ChromeUrlRouter.Core.Configuration;

/// <summary>
/// Configuration schema versions understood by the router.
/// Schema 4 has the profile lock and the readable data folder. It is the only schema the router reads; files of the
/// earlier private builds (schema 0, 2 and 3) are rejected as invalid, never migrated (OD-2).
/// </summary>
public static class ConfigSchema
{
    /// <summary>Schema written by v0.5 and later; the only one accepted.</summary>
    public const int Current = 4;
}

using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Windows.Routing;

public enum CommandKind
{
    /// <summary>One valid http/https URL: route it.</summary>
    Route,

    /// <summary>No arguments or <c>--settings</c>.</summary>
    Settings,

    /// <summary><c>--self-test</c>: installer check, no UI.</summary>
    SelfTest,

    /// <summary><c>--merge-seed</c>: installer migration, no UI.</summary>
    MergeSeed,

    /// <summary><c>--package-self-test</c>: MSI check of this build, independent of user data, no UI (v0.7 M3).</summary>
    PackageSelfTest,

    /// <summary><c>--init-config</c>: MSI creates the minimal configuration when none exists, no UI (v0.7 M3).</summary>
    InitConfig,

    /// <summary><c>--legacy-check</c>: MSI refuses to take over a handler that uses another configuration, no UI (v0.7 M4).</summary>
    LegacyCheck,

    /// <summary><c>--version</c>: prints the product version to standard output, no UI (F5).</summary>
    Version,

    /// <summary>One http/https link longer than <see cref="UrlPolicy.MaxLength"/>: refused with its own message (F11).</summary>
    UrlTooLong,

    /// <summary>Anything else: refused (the argument is never interpreted as a command or switch).</summary>
    Invalid,
}

public sealed record RouterCommand(CommandKind Kind, string? Url);

/// <summary>Process exit codes. 0/1/2 are the v0.3.1 contract used by installers (decision D9).</summary>
public static class ExitCodes
{
    public const int Success = 0;

    /// <summary>Interactive routing failed; the user was told why.</summary>
    public const int RoutingFailed = 1;

    /// <summary>An installer command (<c>--self-test</c>, <c>--package-self-test</c>, <c>--legacy-check</c>, <c>--init-config</c>, <c>--merge-seed</c>) failed.</summary>
    public const int CommandFailed = 2;
}

/// <summary>Port of the argument handling in v0.3.1 Router.Main.</summary>
public static class CommandLine
{
    public const string SelfTestSwitch = "--self-test";
    public const string MergeSeedSwitch = "--merge-seed";
    public const string SettingsSwitch = "--settings";
    public const string VersionSwitch = "--version";
    public const string PackageSelfTestSwitch = "--package-self-test";
    public const string InitConfigSwitch = "--init-config";
    public const string LegacyCheckSwitch = "--legacy-check";

    public static RouterCommand Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Count == 1 && args[0] == SelfTestSwitch)
        {
            return new RouterCommand(CommandKind.SelfTest, null);
        }

        if (args.Count == 1 && args[0] == MergeSeedSwitch)
        {
            return new RouterCommand(CommandKind.MergeSeed, null);
        }

        if (args.Count == 1 && args[0] == VersionSwitch)
        {
            return new RouterCommand(CommandKind.Version, null);
        }

        if (args.Count == 1 && args[0] == PackageSelfTestSwitch)
        {
            return new RouterCommand(CommandKind.PackageSelfTest, null);
        }

        if (args.Count == 1 && args[0] == InitConfigSwitch)
        {
            return new RouterCommand(CommandKind.InitConfig, null);
        }

        if (args.Count == 1 && args[0] == LegacyCheckSwitch)
        {
            return new RouterCommand(CommandKind.LegacyCheck, null);
        }

        if (args.Count == 0 || (args.Count == 1 && args[0] == SettingsSwitch))
        {
            return new RouterCommand(CommandKind.Settings, null);
        }

        if (args.Count == 1 && UrlPolicy.TryParse(args[0], out _))
        {
            return new RouterCommand(CommandKind.Route, args[0]);
        }

        if (args.Count == 1 && UrlPolicy.IsTooLong(args[0]))
        {
            return new RouterCommand(CommandKind.UrlTooLong, null);
        }

        return new RouterCommand(CommandKind.Invalid, null);
    }

    /// <summary>Installer commands never show UI and report failures only through the exit code.</summary>
    public static bool IsHeadless(CommandKind kind) => kind is CommandKind.SelfTest or CommandKind.MergeSeed or CommandKind.Version or CommandKind.PackageSelfTest or CommandKind.InitConfig or CommandKind.LegacyCheck;
}

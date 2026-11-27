namespace ChromeUrlRouter.Windows.Shell;

/// <summary>What a .lnk file actually contains, read back from disk.</summary>
public sealed record ShortcutInfo(
    string TargetPath,
    string Arguments,
    string WorkingDirectory,
    string IconPath,
    int IconIndex,
    string Description,
    string? AppUserModelId);

/// <summary>What the router writes into a managed shortcut. Every path is absolute.</summary>
public sealed record ShortcutSpec(
    string TargetPath,
    string Arguments,
    string WorkingDirectory,
    string IconPath,
    string Description,
    string AppUserModelId)
{
    /// <summary>True when the file on disk holds exactly this specification.</summary>
    public bool IsSatisfiedBy(ShortcutInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return SamePath(info.TargetPath, TargetPath)
            && info.Arguments == Arguments
            && SamePath(info.WorkingDirectory, WorkingDirectory)
            && SamePath(info.IconPath, IconPath)
            && info.IconIndex == 0
            && info.Description == Description
            && info.AppUserModelId == AppUserModelId;
    }

    internal static bool SamePath(string? a, string? b) =>
        string.Equals(ChromeCommandLine.NormalizeDirectory(a) ?? a, ChromeCommandLine.NormalizeDirectory(b) ?? b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Health of an environment shortcut (desktop, Start menu or the pinned copy).</summary>
public enum ShortcutHealth
{
    /// <summary>No shortcut for this environment was found.</summary>
    NotDetected,

    /// <summary>Opens the right environment with the right identity and icon.</summary>
    Healthy,

    /// <summary>Still opens the right environment, but something cosmetic or recommended differs (icon, folder).</summary>
    Drift,

    /// <summary>Could open another environment, group with another one or run with unexpected switches.</summary>
    CriticalDrift,
}

public enum ShortcutFinding
{
    TargetMismatch,
    DataDirectoryMissing,
    DataDirectoryMismatch,
    DataDirectoryDuplicate,
    ProfileDirectoryMissing,
    ProfileDirectoryMismatch,
    UnexpectedArgument,
    AppUserModelIdMissing,
    AppUserModelIdMismatch,
    IconMismatch,
    WorkingDirectoryMismatch,
}

/// <param name="ChromePath">The verified chrome.exe.</param>
/// <param name="DataDirectory">The environment's absolute user-data-dir.</param>
/// <param name="AppUserModelId">The identity verified on the environment's real window; null while not yet verified.</param>
/// <param name="IconPath">The managed icon; null when any icon is acceptable.</param>
public sealed record ExpectedShortcut(string ChromePath, string DataDirectory, string? AppUserModelId, string? IconPath)
{
    public const string ProfileDirectory = "Default";
}

public sealed record ShortcutEvaluation(ShortcutHealth Health, IReadOnlyList<ShortcutFinding> Findings);

/// <summary>
/// Compares a shortcut semantically with what the environment needs. Arguments are parsed the way Chrome reads them,
/// so quoting differences do not matter. Chrome itself adds <c>--source-shortcut-location</c> to shortcuts it
/// maintains; that switch is accepted. Critical: another chrome.exe, a missing, different or repeated
/// user-data-dir, another profile, any other switch or positional argument (it could change what is opened or how
/// safely), a missing or different identity. Drift: no --profile-directory (Chrome then uses its last profile,
/// usually Default; older hand-made shortcuts look like this), another icon or start folder.
/// </summary>
public static class ShortcutEvaluator
{
    private static readonly HashSet<string> ToleratedSwitches = new(StringComparer.Ordinal) { "source-shortcut-location" };

    public static ShortcutEvaluation Evaluate(ShortcutInfo? info, ExpectedShortcut expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (info is null)
        {
            return new ShortcutEvaluation(ShortcutHealth.NotDetected, []);
        }

        var findings = new List<ShortcutFinding>();
        if (!ShortcutSpec.SamePath(info.TargetPath, expected.ChromePath))
        {
            findings.Add(ShortcutFinding.TargetMismatch);
        }

        var arguments = ChromeCommandLine.Parse(CommandLineArguments.Split(info.Arguments));
        var dataDirectories = arguments.Where(a => a.SwitchName == "user-data-dir").ToArray();
        if (dataDirectories.Length == 0)
        {
            findings.Add(ShortcutFinding.DataDirectoryMissing);
        }
        else if (dataDirectories.Length > 1)
        {
            findings.Add(ShortcutFinding.DataDirectoryDuplicate);
        }
        else if (!string.Equals(ChromeCommandLine.NormalizeDirectory(dataDirectories[0].Value), ChromeCommandLine.NormalizeDirectory(expected.DataDirectory), StringComparison.OrdinalIgnoreCase))
        {
            findings.Add(ShortcutFinding.DataDirectoryMismatch);
        }

        var profiles = arguments.Where(a => a.SwitchName == "profile-directory").ToArray();
        if (profiles.Length == 0)
        {
            findings.Add(ShortcutFinding.ProfileDirectoryMissing);
        }
        else if (profiles.Length > 1 || !string.Equals(profiles[0].Value, ExpectedShortcut.ProfileDirectory, StringComparison.OrdinalIgnoreCase))
        {
            findings.Add(ShortcutFinding.ProfileDirectoryMismatch);
        }

        if (arguments.Any(a => !a.IsSwitch || (a.SwitchName is not ("user-data-dir" or "profile-directory") && !ToleratedSwitches.Contains(a.SwitchName!))))
        {
            findings.Add(ShortcutFinding.UnexpectedArgument);
        }

        if (expected.AppUserModelId is not null)
        {
            if (string.IsNullOrEmpty(info.AppUserModelId))
            {
                findings.Add(ShortcutFinding.AppUserModelIdMissing);
            }
            else if (!string.Equals(info.AppUserModelId, expected.AppUserModelId, StringComparison.Ordinal))
            {
                findings.Add(ShortcutFinding.AppUserModelIdMismatch);
            }
        }

        if (expected.IconPath is not null && (!ShortcutSpec.SamePath(info.IconPath, expected.IconPath) || info.IconIndex != 0))
        {
            findings.Add(ShortcutFinding.IconMismatch);
        }

        string chromeFolder = Path.GetDirectoryName(expected.ChromePath) ?? string.Empty;
        if (!ShortcutSpec.SamePath(info.WorkingDirectory, chromeFolder))
        {
            findings.Add(ShortcutFinding.WorkingDirectoryMismatch);
        }

        var health = findings.Count == 0 ? ShortcutHealth.Healthy
            : findings.Any(IsCritical) ? ShortcutHealth.CriticalDrift
            : ShortcutHealth.Drift;
        return new ShortcutEvaluation(health, findings);
    }

    /// <summary>True when the shortcut targets chrome.exe with exactly this environment's user-data-dir.</summary>
    public static bool BelongsTo(ShortcutInfo info, string chromePath, string dataDirectory)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (!ShortcutSpec.SamePath(info.TargetPath, chromePath))
        {
            return false;
        }

        var dirs = ChromeCommandLine.Parse(CommandLineArguments.Split(info.Arguments)).Where(a => a.SwitchName == "user-data-dir").ToArray();
        return dirs.Length >= 1 && dirs.All(d => string.Equals(ChromeCommandLine.NormalizeDirectory(d.Value), ChromeCommandLine.NormalizeDirectory(dataDirectory), StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsCritical(ShortcutFinding finding) => finding is not (ShortcutFinding.ProfileDirectoryMissing or ShortcutFinding.IconMismatch or ShortcutFinding.WorkingDirectoryMismatch);
}

/// <summary>The command line of a managed environment shortcut.</summary>
public static class EnvironmentShortcut
{
    /// <summary><c>--user-data-dir="&lt;dir&gt;" --profile-directory=Default</c>, quoted with the Windows rules.</summary>
    public static string Arguments(string dataDirectory)
    {
        string? normalized = ChromeCommandLine.NormalizeDirectory(dataDirectory) ?? throw new ArgumentException("The data directory must be an absolute path.", nameof(dataDirectory));
        return CommandLineArguments.Quote("--user-data-dir=" + normalized) + " --profile-directory=" + ExpectedShortcut.ProfileDirectory;
    }

    /// <summary>File name for "Chrome &lt;name&gt;.lnk": characters Windows does not allow in names are replaced.</summary>
    public static string FileName(string profileName)
    {
        ArgumentNullException.ThrowIfNull(profileName);
        var invalid = Path.GetInvalidFileNameChars();
        string clean = new(("Chrome " + profileName.Trim()).Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
        return clean.TrimEnd('.', ' ') + ".lnk";
    }
}

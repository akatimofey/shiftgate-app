using System.Text.RegularExpressions;

namespace ChromeUrlRouter.Core.Profiles;

/// <summary>
/// Profile identifiers. <see cref="Personal"/> is the standard Chrome profile and the only identifier built into the
/// product. Profiles created in Settings get a stable <c>client-</c> + 32 lowercase hex characters ID that never changes
/// when renamed. A configuration may also carry a <em>named</em> ID (ASCII letters and digits, starting with a letter,
/// for example one written by an earlier version); such a profile must name its own data folder (schema 4
/// <c>dataDirectory</c>), so the product never derives a Chrome directory from a name. IDs are also folder and file
/// names (history, icons), so they are restricted to characters that are safe there and compared case-insensitively.
/// </summary>
public static partial class ProfileIds
{
    /// <summary>Route target meaning "show the chooser". Not a profile ID and not allowed as a profile name.</summary>
    public const string Ask = "Ask";

    public const string Personal = "Personal";

    public const string ClientPrefix = "client-";

    public const int MaxNamedIdLength = 40;

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static bool IsClient(string? id) => id is not null && ClientIdRegex().IsMatch(id);

    /// <summary>
    /// A named ID: 1..40 ASCII letters and digits starting with a letter; not <see cref="Ask"/> or
    /// <see cref="Personal"/> in any letter case, and not a Windows reserved device name.
    /// </summary>
    public static bool IsNamed(string? id) =>
        id is not null
        && NamedIdRegex().IsMatch(id)
        && !string.Equals(id, Ask, StringComparison.OrdinalIgnoreCase)
        && !string.Equals(id, Personal, StringComparison.OrdinalIgnoreCase)
        && !WindowsReservedNames.Contains(id);

    /// <summary>Every ID the router accepts in configuration: Personal, a client ID or a named ID.</summary>
    public static bool IsKnownFormat(string? id) => id == Personal || IsClient(id) || IsNamed(id);

    public static string NewClientId() => ClientPrefix + Guid.NewGuid().ToString("N");

    [GeneratedRegex(@"\Aclient-[a-f0-9]{32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ClientIdRegex();

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9]{0,39}\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamedIdRegex();
}

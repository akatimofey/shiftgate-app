using System.Text.RegularExpressions;
using ChromeUrlRouter.Core.Configuration;

namespace ChromeUrlRouter.Core.Profiles;

/// <summary>
/// Chrome user-data-dir of each profile, relative to %LOCALAPPDATA%, as path segments (the Windows layer combines them).
/// Personal uses the standard Chrome folder; a client without a folder name uses the ID-based layout. Any other profile
/// carries its folder name in the configuration (schema 4 <c>dataDirectory</c>), chosen at creation or written by an
/// earlier version: it is accepted only as a single "Chrome-&lt;letters and digits&gt;[-n]" folder directly under
/// %LOCALAPPDATA%\Google and never a reserved name, so configuration still cannot point Chrome at an arbitrary
/// directory or at another environment (decision D8, SECURITY.md). Named profile IDs must carry a folder name; the
/// product never derives a folder from a name. Existing directories are never renamed or moved.
/// </summary>
public static partial class ProfileStorage
{
    public const string ClientFolderPrefix = "Chrome-";

    private const int MaxNameCharacters = 40;

    private static readonly IReadOnlyList<string> PersonalSegments = Array.AsReadOnly<string>(["Google", "Chrome", "User Data"]);
    /// <summary>The folder of the ID-based client layout; never usable as a readable folder name.</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase) { "Chrome-Clients" };

    /// <summary>Folder of a profile known by ID alone: Personal, or a client without a readable folder name.</summary>
    /// <exception cref="ArgumentException">Any other ID (a named profile needs its <c>dataDirectory</c>).</exception>
    public static IReadOnlyList<string> GetRelativeDataDirectory(string id)
    {
        return id switch
        {
            ProfileIds.Personal => PersonalSegments,
            _ when ProfileIds.IsClient(id) => ["Google", "Chrome-Clients", id],
            _ => throw new ArgumentException("Invalid browser target.", nameof(id)),
        };
    }

    /// <summary>The folder of a profile: its readable folder when it has one, otherwise the ID-based path.</summary>
    /// <exception cref="ArgumentException">Unknown ID, a named profile without a folder, or an invalid folder.</exception>
    public static IReadOnlyList<string> GetRelativeDataDirectory(BrowserProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.DataDirectory is null)
        {
            return GetRelativeDataDirectory(profile.Id);
        }

        if (!AcceptsDataDirectory(profile.Id) || !IsValidClientFolder(profile.DataDirectory))
        {
            throw new ArgumentException("Invalid client data folder.", nameof(profile));
        }

        return ["Google", profile.DataDirectory];
    }

    /// <summary>Profiles that may carry a readable folder: clients and named profiles, never Personal.</summary>
    public static bool AcceptsDataDirectory(string? id) => ProfileIds.IsClient(id) || ProfileIds.IsNamed(id);

    /// <summary>Named profiles have no folder fixed in code, so their folder must be in the configuration.</summary>
    public static bool RequiresDataDirectory(string? id) => ProfileIds.IsNamed(id);

    /// <summary>"Chrome-" + 1..40 ASCII letters or digits, optional "-2".."-999"; not reserved.</summary>
    public static bool IsValidClientFolder(string? folder) =>
        folder is not null && ClientFolderRegex().IsMatch(folder) && !Reserved.Contains(folder);

    /// <summary>
    /// A readable folder for a new client from its name ("Just Test" gives "Chrome-JustTest"), numbered when the name
    /// is taken by another profile or exists on disk. Names without ASCII letters or digits give "Chrome-Client".
    /// </summary>
    public static string NewClientFolder(string name, Func<string, bool> isTaken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(isTaken);
        string letters = new(name.Where(char.IsAsciiLetterOrDigit).Take(MaxNameCharacters).ToArray());
        string baseName = ClientFolderPrefix + (letters.Length > 0 ? letters : "Client");
        for (int n = 1; n < 1000; n++)
        {
            string candidate = n == 1 ? baseName : baseName + "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (IsValidClientFolder(candidate) && !isTaken(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("No free client folder name.");
    }

    [GeneratedRegex(@"\AChrome-[A-Za-z0-9]{1,40}(-[1-9][0-9]{0,2})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ClientFolderRegex();
}

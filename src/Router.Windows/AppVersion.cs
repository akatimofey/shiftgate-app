using System.Reflection;

namespace ChromeUrlRouter.Windows;

/// <summary>
/// F5: the product version, from Directory.Build.props (VersionPrefix/VersionSuffix). The same value is in the EXE
/// version resource (ProductVersion, without the build suffix here) and is printed by <c>--version</c>, so an
/// installer can check what is installed without hashing files.
/// </summary>
public static class AppVersion
{
    /// <summary>For example "0.4.0-dev". The source revision suffix ("+&lt;commit&gt;") is not included.</summary>
    public static string Current { get; } = Read();

    /// <summary>The first 8 characters of the source commit ("+&lt;commit&gt;" suffix), or null when the build has none.</summary>
    public static string? SourceRevision { get; } = ReadRevision();

    private static string? ReadRevision()
    {
        string? informational = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        int plus = informational?.IndexOf('+', StringComparison.Ordinal) ?? -1;
        if (informational is null || plus < 0 || plus + 1 >= informational.Length)
        {
            return null;
        }

        string revision = informational[(plus + 1)..];
        return revision.Length > 8 ? revision[..8] : revision;
    }

    private static string Read()
    {
        string? informational = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(informational))
        {
            return typeof(AppVersion).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        }

        int plus = informational.IndexOf('+', StringComparison.Ordinal);
        return plus < 0 ? informational : informational[..plus];
    }
}
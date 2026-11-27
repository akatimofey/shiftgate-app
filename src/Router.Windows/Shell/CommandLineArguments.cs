using System.Text;

namespace ChromeUrlRouter.Windows.Shell;

/// <summary>
/// Windows command-line splitting and quoting (the rules of CommandLineToArgvW / the MSVC runtime), so shortcut
/// arguments and process command lines are compared argument by argument, never as raw text.
/// </summary>
public static class CommandLineArguments
{
    /// <summary>Splits an argument string (no program name), e.g. the Arguments of a shortcut.</summary>
    public static IReadOnlyList<string> Split(string? arguments)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(arguments))
        {
            return result;
        }

        int i = 0;
        while (i < arguments.Length)
        {
            while (i < arguments.Length && IsSpace(arguments[i]))
            {
                i++;
            }

            if (i >= arguments.Length)
            {
                break;
            }

            var current = new StringBuilder();
            bool quoted = false;
            while (i < arguments.Length && (quoted || !IsSpace(arguments[i])))
            {
                int backslashes = 0;
                while (i < arguments.Length && arguments[i] == '\\')
                {
                    backslashes++;
                    i++;
                }

                if (i < arguments.Length && arguments[i] == '"')
                {
                    current.Append('\\', backslashes / 2);
                    if (backslashes % 2 == 1)
                    {
                        current.Append('"');
                        i++;
                    }
                    else if (quoted && i + 1 < arguments.Length && arguments[i + 1] == '"')
                    {
                        // "" inside quotes is a literal quote.
                        current.Append('"');
                        i += 2;
                    }
                    else
                    {
                        quoted = !quoted;
                        i++;
                    }
                }
                else
                {
                    current.Append('\\', backslashes);
                    if (i < arguments.Length && (quoted || !IsSpace(arguments[i])))
                    {
                        current.Append(arguments[i]);
                        i++;
                    }
                }
            }

            result.Add(current.ToString());
        }

        return result;
    }

    /// <summary>
    /// Splits a full process command line: the program name follows the simpler argv[0] rule (no backslash escapes),
    /// then the rest is split with <see cref="Split"/>. Returns the program and the arguments.
    /// </summary>
    public static (string Program, IReadOnlyList<string> Arguments) SplitCommandLine(string? commandLine)
    {
        if (string.IsNullOrEmpty(commandLine))
        {
            return (string.Empty, []);
        }

        int i = 0;
        string program;
        if (commandLine[0] == '"')
        {
            int end = commandLine.IndexOf('"', 1);
            program = end < 0 ? commandLine[1..] : commandLine[1..end];
            i = end < 0 ? commandLine.Length : end + 1;
        }
        else
        {
            while (i < commandLine.Length && !IsSpace(commandLine[i]))
            {
                i++;
            }

            program = commandLine[..i];
        }

        return (program, Split(commandLine[i..]));
    }

    /// <summary>Quotes one argument so <see cref="Split"/> (and every Windows program) reads it back unchanged.</summary>
    public static string Quote(string argument)
    {
        ArgumentNullException.ThrowIfNull(argument);
        if (argument.Length > 0 && !argument.Any(ch => IsSpace(ch) || ch == '"'))
        {
            return argument;
        }

        var quoted = new StringBuilder("\"");
        int backslashes = 0;
        foreach (char ch in argument)
        {
            if (ch == '\\')
            {
                backslashes++;
                continue;
            }

            if (ch == '"')
            {
                quoted.Append('\\', (backslashes * 2) + 1);
            }
            else
            {
                quoted.Append('\\', backslashes);
            }

            backslashes = 0;
            quoted.Append(ch);
        }

        quoted.Append('\\', backslashes * 2);
        return quoted.Append('"').ToString();
    }

    private static bool IsSpace(char ch) => ch is ' ' or '\t';
}

/// <summary>A Chromium switch (<c>--name=value</c>) or a positional argument, as Chrome itself reads them.</summary>
public sealed record ChromeArgument(string? SwitchName, string? Value, string Raw)
{
    public bool IsSwitch => SwitchName is not null;
}

/// <summary>
/// How Chromium on Windows reads its command line: switch prefixes "--", "-" and "/", names are case-insensitive,
/// the value follows "=", and a lone "--" ends switch parsing (everything after it is positional).
/// </summary>
public static class ChromeCommandLine
{
    public static IReadOnlyList<ChromeArgument> Parse(IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var result = new List<ChromeArgument>();
        bool switchesEnded = false;
        foreach (string argument in arguments)
        {
            if (!switchesEnded && argument == "--")
            {
                switchesEnded = true;
                continue;
            }

            string? prefix = switchesEnded ? null
                : argument.StartsWith("--", StringComparison.Ordinal) ? "--"
                : argument.Length > 1 && (argument[0] == '-' || argument[0] == '/') ? argument[..1]
                : null;
            if (prefix is null)
            {
                result.Add(new ChromeArgument(null, null, argument));
                continue;
            }

            string body = argument[prefix.Length..];
            int equals = body.IndexOf('=', StringComparison.Ordinal);
            string name = (equals < 0 ? body : body[..equals]).ToLowerInvariant();
            string? value = equals < 0 ? null : body[(equals + 1)..];
            result.Add(new ChromeArgument(name, value, argument));
        }

        return result;
    }

    /// <summary>Normalized absolute directory for comparison (no quotes, no trailing separator).</summary>
    public static string? NormalizeDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            string trimmed = path.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(trimmed))
            {
                return null;
            }

            return Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}

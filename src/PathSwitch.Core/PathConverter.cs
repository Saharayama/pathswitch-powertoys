using System.Text.RegularExpressions;

namespace PathSwitch.Core;

public enum Mode
{
    Windows, GitBash, Wsl, UserProfile, Slash, Backslash, Tilde, Home, Escape, Unescape, Unquote
}

public sealed class ConversionContext
{
    // Use a fixed path-variable allowlist. Never ask
    // the environment for arbitrary names taken from the query.
    internal const string VariableNames = "HOME|USERPROFILE|APPDATA|LOCALAPPDATA|PROGRAMDATA|TEMP|TMP|PROGRAMFILES|SYSTEMROOT|WINDIR|PUBLIC|ONEDRIVE";

    private static readonly string[] AdditionalVariableNames = VariableNames.Split('|')
        .Where(name => name is not ("HOME" or "USERPROFILE")).ToArray();

    private readonly Dictionary<string, string> roots = new(StringComparer.OrdinalIgnoreCase);
    internal string? UserProfile { get; }
    internal string? GitBashHome { get; }

    public ConversionContext(string? userProfile, string? gitBashHome = null,
        Func<string, string?>? readEnvironmentVariable = null)
    {
        UserProfile = PathConverter.NormalizeHome(userProfile);
        GitBashHome = string.IsNullOrWhiteSpace(gitBashHome)
            ? UserProfile
            : PathConverter.NormalizeHome(gitBashHome);

        // Take a single snapshot of the allowed Windows path variables for
        // this query. Tests can supply values without changing process state.
        if (readEnvironmentVariable is not null)
        {
            foreach (var name in AdditionalVariableNames)
            {
                var root = PathConverter.NormalizeHome(readEnvironmentVariable(name));
                if (root is not null) roots.Add(name, root);
            }
        }
    }

    internal string? ResolveVariable(string name)
    {
        if (name.Equals("USERPROFILE", StringComparison.OrdinalIgnoreCase)) return UserProfile;
        if (name.Equals("HOME", StringComparison.OrdinalIgnoreCase)) return GitBashHome;
        return roots.GetValueOrDefault(name);
    }
}

public sealed record Candidate(Mode Mode, string Text, string Preview, int ChangedLines);

// Count the start of each [^\r\n]+ match, even if it contains only spaces.
// The clipboard reader uses the same rule before allocating a managed string.
public struct InputLineCounter
{
    private int lines;
    private bool inLine;

    public bool TryAdd(char unit)
    {
        if (unit is '\r' or '\n') inLine = false;
        else if (!inLine)
        {
            if (lines == PathConverter.MaxInputLines) return false;
            lines++;
            inLine = true;
        }
        return true;
    }
}

public static partial class PathConverter
{
    public const int MaxInputLength = 65_536; // UTF-16 code units across all lines.
    public const int MaxInputLines = 1_024;

    internal static bool IsWithinLimits(ReadOnlySpan<char> text)
    {
        if (text.Length > MaxInputLength) return false;
        var counter = new InputLineCounter();
        foreach (char unit in text)
            if (!counter.TryAdd(unit)) return false;
        return true;
    }

    [GeneratedRegex(@"[^\r\n]+")]
    private static partial Regex Lines();

    [GeneratedRegex(@"^[A-Za-z]:/", RegexOptions.CultureInvariant)]
    private static partial Regex Drive();

    [GeneratedRegex(@"^/(?:(?i:mnt)/)?([A-Za-z])(?=/|$)", RegexOptions.CultureInvariant)]
    private static partial Regex UnixDrive();

    private const string VariableToken = @"(?:%(" + ConversionContext.VariableNames + @")%|\$env:("
        + ConversionContext.VariableNames + @")|\$\{(" + ConversionContext.VariableNames + @")\}|\$("
        + ConversionContext.VariableNames + @"))";

    [GeneratedRegex("^" + VariableToken + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PathVariable();

    private static bool ValidBody(string path) =>
        !path.Contains("//", StringComparison.Ordinal)
        && !path.AsSpan(3).ContainsAny("<>:\"|?*")
        && !path.Any(char.IsControl);

    internal static string? NormalizeHome(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var path = input.Trim().Replace('\\', '/');
        if (!Drive().IsMatch(path) || !ValidBody(path) || LexicalPathConverter.ContainsPathList(path) ||
            path.Split('/').Any(s => s is "." or "..")) return null;
        return path.TrimEnd('/');
    }

    private static string? Resolve(string input, ConversionContext context)
    {
        if (input.Length == 0 || input[0] == '\\')
            return null;

        var path = input.Replace('\\', '/');
        if (path.Contains("//", StringComparison.Ordinal) || LexicalPathConverter.ContainsPathList(path)) return null;

        var separator = path.IndexOf('/');
        var token = separator < 0 ? path : path[..separator];
        var match = PathVariable().Match(token);
        if (token == "~" || match.Success)
        {
            var name = token == "~" ? "HOME" : match.Groups.Cast<Group>()
                .Skip(1).First(g => g.Success).Value;
            var root = context.ResolveVariable(name);
            if (root is null) return null;
            path = root + path[token.Length..];
            if (path.Length == 2) path += "/";
        }

        var unix = UnixDrive().Match(path);
        if (unix.Success)
        {
            var rest = path[unix.Length..];
            path = unix.Groups[1].Value + ":" + (rest.Length == 0 ? "/" : rest);
        }
        if (!Drive().IsMatch(path) || !ValidBody(path)) return null;
        return char.ToUpperInvariant(path[0]) + path[1..];
    }

    private static string? RelativeToHome(string path, string? home)
    {
        if (home is null || !path.StartsWith(home, StringComparison.OrdinalIgnoreCase))
            return null;
        var tail = path[home.Length..];
        if (tail.Length > 0 && tail[0] != '/') return null;

        // Preserve lexical components, but never express a path that traverses
        // above the configured home as a home-relative path.
        int depth = 0;
        foreach (var segment in tail.Split('/'))
        {
            if (segment is "" or ".") continue;
            depth += segment == ".." ? -1 : 1;
            if (depth < 0) return null;
        }
        return tail;
    }

    private static string ConvertLine(string raw, Mode mode, ConversionContext context)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0) return raw;
        int start = raw.Length - raw.TrimStart().Length;
        bool lexical = LexicalPathConverter.IsLexical(mode);
        bool quoted = trimmed.Length >= 2 && (trimmed[0] is '\'' or '"' ||
            (lexical && trimmed[0] == '`')) && trimmed[^1] == trimmed[0];
        var input = quoted ? trimmed[1..^1] : trimmed;
        if (lexical)
        {
            var result = LexicalPathConverter.Convert(input, mode, quoted ? trimmed[0] : null);
            if (result is null) return raw;
            if (quoted && mode != Mode.Unquote) result = trimmed[0] + result + trimmed[^1];
            return raw[..start] + result + raw[(start + trimmed.Length)..];
        }

        var path = Resolve(input, context);
        if (path is null) return raw;

        var drive = char.ToLowerInvariant(path[0]);
        var rest = path[2..];
        var home = RelativeToHome(path, mode == Mode.UserProfile
            ? context.UserProfile : context.GitBashHome);
        string? converted = mode switch
        {
            Mode.Windows => path.Replace('/', '\\'),
            Mode.GitBash => "/" + drive + rest,
            Mode.Wsl => "/mnt/" + drive + rest,
            Mode.UserProfile => home is null ? null : "%userprofile%" + home.Replace('/', '\\'),
            Mode.Tilde => home is null ? null : "~" + home,
            Mode.Home => home is null ? null : "$HOME" + home,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        if (converted is null) return raw;
        if (quoted) converted = trimmed[0] + converted + trimmed[^1];
        return raw[..start] + converted + raw[(start + trimmed.Length)..];
    }

    public static string Convert(string text, Mode mode, ConversionContext context) =>
        IsWithinLimits(text) ? Lines().Replace(text, m => ConvertLine(m.Value, mode, context)) : text;

    public static IReadOnlyList<Candidate> GetCandidates(string text, ConversionContext context,
        IReadOnlySet<Mode>? enabledModes = null) =>
        IsWithinLimits(text) ? GetCandidatesForValidatedInput(text, context, enabledModes) : [];

    internal static IReadOnlyList<Candidate> GetCandidatesForValidatedInput(string text, ConversionContext context,
        IReadOnlySet<Mode>? enabledModes)
    {
        var results = new List<Candidate>();
        foreach (var mode in Enum.GetValues<Mode>())
        {
            if (enabledModes is not null && !enabledModes.Contains(mode)) continue;
            string? preview = null;
            int changed = 0;
            string output = Lines().Replace(text, m =>
            {
                var line = ConvertLine(m.Value, mode, context);
                if (!string.Equals(line, m.Value, StringComparison.Ordinal))
                {
                    preview ??= line;
                    changed++;
                }
                return line;
            });
            if (changed != 0) results.Add(new Candidate(mode, output, preview!, changed));
        }
        return results;
    }
}

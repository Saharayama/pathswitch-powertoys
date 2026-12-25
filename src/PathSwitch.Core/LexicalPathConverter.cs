using System.Text.RegularExpressions;

namespace PathSwitch.Core;

// Separator and quoting operations do not need (and must not consult) a
// resolved Windows path. Recognize plausible path syntax conservatively;
// never resolve a variable, normalize a separator run, or change drive case.
internal static partial class LexicalPathConverter
{
    private const string Variable = @"(?:%[A-Za-z_][A-Za-z0-9_.()-]*%|\$\{(?:env:)?[A-Za-z_][A-Za-z0-9_.()-]*\}|\$env:[A-Za-z_][A-Za-z0-9_.()-]*|\$[A-Za-z_][A-Za-z0-9_]*)";
    private const string Tilde = @"~[A-Za-z0-9_.-]*";

    [GeneratedRegex(@"^(?:" + Variable + @")+(?=/|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VariablePrefix();

    [GeneratedRegex(@"^" + Tilde + @"(?=/|$)", RegexOptions.CultureInvariant)]
    private static partial Regex TildePrefix();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_+.-]*://", RegexOptions.CultureInvariant)]
    private static partial Regex Url();

    [GeneratedRegex(@"^/{2,}[?.]/+", RegexOptions.CultureInvariant)]
    private static partial Regex Device();

    [GeneratedRegex(@";[ \t]*[""'\x60]?(?:[a-z]:/|/|(?:" + Variable + "|" + Tilde + @")(?=/|$))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PathList();

    internal static bool ContainsPathList(string normalized) => PathList().IsMatch(normalized);

    internal static bool IsLexical(Mode mode) => mode is Mode.Slash or Mode.Backslash
        or Mode.Escape or Mode.Unescape or Mode.Unquote;

    private static bool LooksLikePath(string input, bool quoted)
    {
        if (input.Length == 0 || input[0] is '\'' or '"' or '`'
            || input.AsSpan().ContainsAny("<>\"|?*") || input.Any(char.IsControl) || Url().IsMatch(input))
            return false;

        var path = input.Replace('\\', '/');
        if (Device().IsMatch(path) || ContainsPathList(path)) return false;

        // An absolute or drive-relative Windows path. Its drive colon is the
        // only permitted colon; this also rejects commands and ADS syntax.
        if (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':')
            return path.Length > 2 && !path.AsSpan(2).Contains(':');

        // Variables are recognized syntactically, including names not on the
        // expansion allowlist. They are never evaluated by lexical modes.
        var variable = VariablePrefix().Match(path);
        if (variable.Success)
            return !path.AsSpan(variable.Length).Contains(':');

        if (path.Contains(':')) return false;
        if (path.StartsWith("//", StringComparison.Ordinal))
        {
            // Both ordinary UNC and escaped UNC have a server and a share.
            // Empty components between them are tolerated for literal edits.
            return path.Split('/', StringSplitOptions.RemoveEmptyEntries).Length >= 2;
        }

        // Native Unix paths, single-separator root-relative Windows paths,
        // home-relative paths and explicitly relative paths.
        if (path[0] == '/' || TildePrefix().IsMatch(path) ||
            path.StartsWith("./", StringComparison.Ordinal) || path.StartsWith("../", StringComparison.Ordinal))
            return true;

        // General relative paths may contain whitespace when quoted. Without
        // an explicit root or quotes, require a separator and no whitespace
        // so that prose and common command lines are not treated as paths.
        if (path.Contains('/')) return quoted || !path.Any(char.IsWhiteSpace);

        // For Q, allow a quoted standalone filename with an extension/dotfile, or a
        // dot directory. An arbitrary quoted word/sentence is not a path.
        if (!quoted) return false;
        if (path is "." or "..") return true;
        int dot = path.LastIndexOf('.');
        return dot >= 0 && dot < path.Length - 1 && !path[(dot + 1)..].Any(char.IsWhiteSpace);
    }

    private static bool AmbiguousUncPrefix(string input)
    {
        if (!input.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        int count = 2;
        while (count < input.Length && input[count] == '\\') count++;
        // Exactly two is ordinary UNC or escaped root-relative syntax.
        // An odd leading run cannot have come from escaping a UNC prefix.
        return count == 2 || count % 2 != 0;
    }

    internal static string? Convert(string input, Mode mode, char? quote)
    {
        // Refuse ambiguous multiple quote pairs instead of stripping a pair
        // from a compound command or a list. Preserve unquoted apostrophes.
        if (quote.HasValue && input.Contains(quote.Value)) return null;
        if (!LooksLikePath(input, quote.HasValue)) return null;

        return mode switch
        {
            Mode.Slash => input.Replace('\\', '/'),
            Mode.Backslash => input.Replace('/', '\\'),
            Mode.Escape => input.Replace("\\", "\\\\", StringComparison.Ordinal),
            Mode.Unescape => AmbiguousUncPrefix(input)
                ? null : input.Replace("\\\\", "\\", StringComparison.Ordinal),
            Mode.Unquote => quote.HasValue ? input : null,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }
}

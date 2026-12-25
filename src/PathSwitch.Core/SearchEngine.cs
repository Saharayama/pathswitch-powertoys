namespace PathSwitch.Core;

public sealed record ClipboardSnapshot(string Text, uint Sequence);
public enum CommitStatus { Success, ClipboardChanged, Unavailable, QueryChanged }

public interface IClipboard
{
    ClipboardSnapshot? Read();
    CommitStatus Write(string text, uint? expectedSequence);
}

public sealed record SearchResult(Candidate Candidate, uint? ExpectedSequence, string QueryTextDisplay);

public sealed class SearchEngine(IClipboard clipboard)
{
    private static bool IsDelimiter(char c) => c is ' ' or '\t';

    public IReadOnlyList<SearchResult> Search(string? raw, string? actionKeyword, ConversionContext context,
        IReadOnlySet<Mode>? enabledModes = null)
    {
        if (string.IsNullOrWhiteSpace(raw) || string.IsNullOrWhiteSpace(actionKeyword)
            || actionKeyword == "*" || enabledModes is { Count: 0 }) return [];
        raw = raw.TrimStart();
        if (!raw.StartsWith(actionKeyword, StringComparison.OrdinalIgnoreCase)) return [];
        var input = raw[actionKeyword.Length..];
        // With the default backslash keyword, an unseparated UNC/rooted
        // input is ambiguous: stripping the first slash changes its meaning.
        // A delimiter or an explicit selector permits an intact rooted path.
        if (actionKeyword == @"\" && input.StartsWith('\\')) return [];
        // One delimiter belongs to the keyword. Further spaces are path text.
        if (input.Length > 0 && IsDelimiter(input[0])) input = input[1..];

        // Keep the original suffix for host autocomplete. The host adds its
        // own action keyword; a clipboard-only query uses a nonempty space.
        string display = string.IsNullOrWhiteSpace(input) ? " " : input;
        int tokenStart = 0;
        while (tokenStart < input.Length && IsDelimiter(input[tokenStart])) tokenStart++;
        if (tokenStart < input.Length
            && char.IsAsciiLetter(input[tokenStart])
            && (tokenStart + 1 == input.Length || IsDelimiter(input[tokenStart + 1])))
        {
            // A standalone ASCII letter is a selector. A drive letter followed
            // by ':' is a path, never a selector. Unknown/disabled selectors
            // cannot fall back to another mode or to an unrelated clipboard.
            var option = PluginPreferences.FindShortcut(input[tokenStart]);
            if (option is null || (enabledModes is not null && !enabledModes.Contains(option.Mode)))
                return [];
            enabledModes = new HashSet<Mode> { option.Mode };
            input = input[(tokenStart + 1)..];
            if (input.Length > 0 && IsDelimiter(input[0])) input = input[1..];
        }

        uint? sequence = null;
        if (string.IsNullOrWhiteSpace(input))
        {
            var snapshot = clipboard.Read();
            if (snapshot is null) return [];
            input = snapshot.Text;
            sequence = snapshot.Sequence;
        }
        return PathConverter.GetCandidates(input, context, enabledModes)
            .Select(candidate => new SearchResult(candidate, sequence, display)).ToArray();
    }

    public CommitStatus Commit(SearchResult result) =>
        clipboard.Write(result.Candidate.Text, result.ExpectedSequence);
}

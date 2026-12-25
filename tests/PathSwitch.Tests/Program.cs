using System.Text.Json;
using PathSwitch.Core;

int assertions = 0;
var errors = new List<string>();
var standard = new ConversionContext(@"C:\Users\Alice");
var custom = new ConversionContext(@"C:\Users\Alice", @"D:\Dev Home");

void Equal<T>(T expected, T actual, string name)
{
    assertions++;
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        errors.Add($"{name}: expected {JsonSerializer.Serialize(expected)}, actual {JsonSerializer.Serialize(actual)}");
}
void Conversion(string input, Mode mode, string expected, ConversionContext? context = null) =>
    Equal(expected, PathConverter.Convert(input, mode, context ?? standard), $"{mode}: {JsonSerializer.Serialize(input)}");
void Unchanged(string input, ConversionContext? context = null)
{
    foreach (var mode in Enum.GetValues<Mode>()) Conversion(input, mode, input, context);
    Equal(0, PathConverter.GetCandidates(input, context ?? standard).Count, "no candidates: " + input);
}

Mode[] semanticModes = [Mode.Windows, Mode.GitBash, Mode.Wsl, Mode.UserProfile, Mode.Tilde, Mode.Home];
void SemanticUnchanged(string input, ConversionContext? context = null)
{
    foreach (var mode in semanticModes) Conversion(input, mode, input, context);
    Equal(false, PathConverter.GetCandidates(input, context ?? standard).Any(c => semanticModes.Contains(c.Mode)),
        "no semantic candidates: " + input);
}

var path = @"C:\Users\Alice\日本語\two  spaces";
Conversion(path, Mode.Windows, path);
Conversion(path, Mode.GitBash, "/c/Users/Alice/日本語/two  spaces");
Conversion(path, Mode.Wsl, "/mnt/c/Users/Alice/日本語/two  spaces");
Conversion(path, Mode.UserProfile, @"%userprofile%\日本語\two  spaces");
Conversion(path, Mode.Slash, "C:/Users/Alice/日本語/two  spaces");
Conversion(path, Mode.Tilde, "~/日本語/two  spaces");
Conversion(path, Mode.Home, "$HOME/日本語/two  spaces");
Conversion(path, Mode.Escape, @"C:\\Users\\Alice\\日本語\\two  spaces");
Equal(7, PathConverter.GetCandidates(path, standard).Count, "exclude unchanged, preserve distinct modes");
Equal(7, PathConverter.GetCandidates("C:/Users/Alice/a", standard).Count, "unchanged slash and escape");
// Backslash is literal separator replacement, not Windows path resolution.
Conversion(path, Mode.Backslash, path);
Conversion("c:/Users/Alice/a", Mode.Backslash, @"c:\Users\Alice\a");
Conversion("/mnt/c/Users/Alice/a", Mode.Backslash, @"\mnt\c\Users\Alice\a");
Conversion("/c/Users/Alice/a", Mode.Backslash, @"\c\Users\Alice\a");
Conversion("~/a/b", Mode.Backslash, @"~\a\b");
Conversion("$HOME/a/b", Mode.Backslash, @"$HOME\a\b");
Conversion("%USERPROFILE%/a/b", Mode.Backslash, @"%USERPROFILE%\a\b");
Conversion(@"C:\Users/Alice\file/", Mode.Backslash, @"C:\Users\Alice\file\");
Conversion("  \"C:/Users/Alice/a b/\"\t", Mode.Backslash, "  \"C:\\Users\\Alice\\a b\\\"\t");
Conversion("'D:/one  two/'", Mode.Backslash, "'D:\\one  two\\'");
Conversion("C:/a/./b/../", Mode.Backslash, @"C:\a\.\b\..\");
Conversion("/D", Mode.Backslash, @"\D");
Conversion("D:/", Mode.Backslash, @"D:\");
Conversion("C:/a\r\n\r\nnot a path\n/mnt/d/日本語\r", Mode.Backslash, "C:\\a\r\n\r\nnot a path\n\\mnt\\d\\日本語\r");
Equal(false, PathConverter.GetCandidates(path, standard).Any(x => x.Mode == Mode.Backslash), "backslash omitted on unchanged Windows input");
Equal(true, PathConverter.GetCandidates("C:/a", standard).Any(x => x.Mode == Mode.Backslash), "backslash and Windows kept as distinct modes");

Conversion("c:/Users/Alice/a", Mode.Windows, @"C:\Users\Alice\a");
Conversion(@"d:\FiLe\MiXeD/", Mode.GitBash, "/d/FiLe/MiXeD/");
Conversion("/D/FiLe/MiXeD/", Mode.Wsl, "/mnt/d/FiLe/MiXeD/");
Conversion("/MNT/D/FiLe/MiXeD/", Mode.Windows, @"D:\FiLe\MiXeD\");
Conversion("/d", Mode.Windows, @"D:\");
Conversion("/mnt/D", Mode.GitBash, "/d/");
Conversion(@"D:\", Mode.Wsl, "/mnt/d/");
Conversion("D:/", Mode.Windows, @"D:\");
Conversion("  \"C:\\Users\\Alice\\a  b\\\"\t", Mode.GitBash, "  \"/c/Users/Alice/a  b/\"\t");
Conversion("'C:/Users/Alice/a b'", Mode.Windows, "'C:\\Users\\Alice\\a b'");
Conversion("C:/Users/Alice/O'Brien", Mode.Tilde, "~/O'Brien");
Conversion("C:/Users/Alice/a -b", Mode.Tilde, "~/a -b");
Conversion("\"C:/Users/Alice/a \"", Mode.Windows, "\"C:\\Users\\Alice\\a \"");
Conversion(@"C:\Users\Alice\a\..\.\b\", Mode.Tilde, "~/a/.././b/");
Conversion(@"C:\Users\Alice\a\..\..\b", Mode.Home, @"C:\Users\Alice\a\..\..\b");
Conversion(@"C:\Users\Alice\..\b", Mode.UserProfile, @"C:\Users\Alice\..\b");
Conversion(@"C:\Users\Alice2\a", Mode.UserProfile, @"C:\Users\Alice2\a");
Conversion(@"C:\Users\Other\a", Mode.Tilde, @"C:\Users\Other\a");
Conversion(@"c:\users\ALICE\CaSe", Mode.Home, "$HOME/CaSe");
Conversion(@"C:\Users\Alice", Mode.UserProfile, "%userprofile%");
Conversion(@"C:\Users\Alice\", Mode.Tilde, "~/");
Conversion(@"D:\Dev Home\a", Mode.Tilde, "~/a", custom);
Conversion(@"D:\Dev Home\a", Mode.UserProfile, @"D:\Dev Home\a", custom);
Conversion(@"C:\Users\Alice\a", Mode.Home, @"C:\Users\Alice\a", custom);
Conversion("$HOME/a", Mode.Windows, @"D:\Dev Home\a", custom);
Conversion("%USERPROFILE%/a", Mode.Windows, @"C:\Users\Alice\a", custom);
Conversion("~", Mode.Windows, @"D:\Dev Home", custom);
Conversion("~", Mode.Windows, @"D:\", new("C:/Users/Alice", @"D:\"));
Conversion("D:/x", Mode.Tilde, "~/x", new("C:/Users/Alice", @"D:\"));
Conversion(@"C:\Users\Alice\a", Mode.Tilde, "~/a", new("C:/Users/Alice", "  "));
Conversion(@"C:\Users\Alice\a", Mode.Tilde, @"C:\Users\Alice\a", new("C:/Users/Alice", "relative/home"));
Conversion(@"C:\Users\Alice\a", Mode.Tilde, @"C:\Users\Alice\a", new(null));
Conversion("/c/a", Mode.Windows, @"C:\a", new(null));
Unchanged("~", new(null));
SemanticUnchanged("$HOME/a", new("C:/Users/Alice", "invalid"));
Conversion("$HOME/a", Mode.Backslash, @"$HOME\a", new("C:/Users/Alice", "invalid"));
foreach (var variable in new[] { "%HOME%", "$HOME", "${HOME}", "$env:HOME", "%home%", "$home" })
    Conversion(variable + "/a", Mode.Windows, @"D:\Dev Home\a", custom);
foreach (var variable in new[] { "%USERPROFILE%", "$USERPROFILE", "${USERPROFILE}", "$env:USERPROFILE", "%userprofile%" })
    Conversion(variable + @"\a", Mode.Wsl, "/mnt/c/Users/Alice/a", custom);

// Supported environment variables. Supply
// deterministic Windows values, including paths on a redirected drive.
var envRoots = new Dictionary<string, string>(StringComparer.Ordinal)
{
    ["APPDATA"] = @"C:\Users\Alice\AppData\Roaming",
    ["LOCALAPPDATA"] = @"C:\Users\Alice\AppData\Local",
    ["PROGRAMDATA"] = @"C:\ProgramData",
    ["TEMP"] = @"C:\Users\Alice\AppData\Local\Temp",
    ["TMP"] = @"D:\Temp",
    ["PROGRAMFILES"] = @"C:\Program Files",
    ["SYSTEMROOT"] = @"C:\Windows",
    ["WINDIR"] = @"C:\Windows",
    ["PUBLIC"] = @"C:\Users\Public",
    ["ONEDRIVE"] = @"D:\Cloud Files",
    ["NOT_ALLOWED"] = @"Z:\fake-test-value",
    ["HOME"] = @"Z:\must-not-override-home",
    ["USERPROFILE"] = @"Z:\must-not-override-profile",
};
var requestedNames = new List<string>();
var environment = new ConversionContext(@"C:\Users\Alice", @"D:\Dev Home", key =>
{
    requestedNames.Add(key);
    return envRoots.GetValueOrDefault(key);
});
string[] expectedNames = ["APPDATA", "LOCALAPPDATA", "PROGRAMDATA", "TEMP", "TMP", "PROGRAMFILES", "SYSTEMROOT", "WINDIR", "PUBLIC", "ONEDRIVE"];
Equal(true, expectedNames.Order().SequenceEqual(requestedNames.Order()), "read only allowed names once");
Conversion(@"%appdata%\code", Mode.Windows, @"C:\Users\Alice\AppData\Roaming\code", environment);
Conversion(@"%appdata%\code", Mode.GitBash, "/c/Users/Alice/AppData/Roaming/code", environment);
Conversion(@"%appdata%\code", Mode.Wsl, "/mnt/c/Users/Alice/AppData/Roaming/code", environment);
Conversion(@"%appdata%\code", Mode.UserProfile, @"%userprofile%\AppData\Roaming\code", environment);
Conversion(@"%appdata%\code", Mode.Slash, "%appdata%/code", environment);
Conversion("%appdata%/code", Mode.Backslash, @"%appdata%\code", environment);
Conversion(@"%appdata%\code", Mode.Escape, @"%appdata%\\code", environment);
Conversion(@"%appdata%\code", Mode.Home, @"%appdata%\code", environment);
Conversion(@"%appdata%\code", Mode.Tilde, @"%appdata%\code", environment);
Conversion(@"%appdata%", Mode.Windows, @"C:\Users\Alice\AppData\Roaming", environment);
Conversion(@"%appdata%\", Mode.Windows, @"C:\Users\Alice\AppData\Roaming\", environment);
Conversion("%APPDATA%/日本語/😀", Mode.Wsl, "/mnt/c/Users/Alice/AppData/Roaming/日本語/😀", environment);
Conversion("  \"\u0024{appdata}/code  project/\"  ", Mode.Windows, "  \"C:\\Users\\Alice\\AppData\\Roaming\\code  project\\\"  ", environment);
Conversion("$env:home/a", Mode.Windows, @"D:\Dev Home\a", environment);
Conversion("%userprofile%/a", Mode.Windows, @"C:\Users\Alice\a", environment);

foreach (string name in expectedNames)
{
    string root = envRoots[name];
    string canonical = root.Replace('\\', '/');
    string drive = char.ToLowerInvariant(root[0]).ToString();
    foreach (var token in new[] { $"%{name}%", $"%{name.ToLowerInvariant()}%", "$" + name,
        "$env:" + name.ToLowerInvariant(), "\u0024{" + name.ToLowerInvariant() + "}" })
    {
        string input = token + @"\file  name\";
        Conversion(input, Mode.Windows, root + @"\file  name\", environment);
        Conversion(input, Mode.GitBash, "/" + drive + canonical[2..] + "/file  name/", environment);
        Conversion(input, Mode.Wsl, "/mnt/" + drive + canonical[2..] + "/file  name/", environment);
        Conversion(input, Mode.Slash, token + "/file  name/", environment);
        Conversion(token + "/file  name/", Mode.Backslash, input, environment);
        Conversion(input, Mode.Escape, token + @"\\file  name\\", environment);
        Conversion(token, Mode.Windows, root, environment);
        // Lists beginning with a Windows path or variable path stay unchanged.
        Unchanged("C:/item;" + token + "/file", environment);
        Unchanged(input + ";D:/other", environment);
    }
}
Equal(expectedNames.Length, requestedNames.Count, "queries do not re-read environment or expand arbitrary variables");
SemanticUnchanged(@"%NOT_ALLOWED%\a", environment);
SemanticUnchanged("$NOT_ALLOWED/a", environment);
SemanticUnchanged("$env:NOT_ALLOWED/a", environment);
SemanticUnchanged("\u0024{NOT_ALLOWED}/a", environment);
SemanticUnchanged("%APPDATA_EXTRA%/a", environment);
SemanticUnchanged("%appdata%/a", standard); // no environment provider: deterministic and unresolved
SemanticUnchanged("%APPDATA%/a", new(@"C:\Users\Alice", null, _ => null));
SemanticUnchanged("%APPDATA%/a", new(@"C:\Users\Alice", null, _ => ""));
foreach (string invalidRoot in new[] { "C:relative", @"\rooted", @"\\server\share", @"\\?\C:\device",
    "/mnt/c/dir", "file:///C:/root", "D:/x//y", "D:/x/../y", "D:/x;C:/foo", "D:/x; /c/foo",
    "%USERPROFILE%/AppData/Roaming", "C:/bad?name" })
    SemanticUnchanged("%APPDATA%/a", new(@"C:\Users\Alice", null, _ => invalidRoot));
var rootDrive = new ConversionContext(@"C:\Users\Alice", null, name => name == "APPDATA" ? @"D:\" : null);
Conversion("%APPDATA%", Mode.Windows, @"D:\", rootDrive);
Conversion("%APPDATA%/a", Mode.Wsl, "/mnt/d/a", rootDrive);
var redirected = new ConversionContext(@"C:\Users\Alice", @"D:\Dev Home", name => name == "APPDATA" ? @"D:\Roaming" : null);
Conversion(@"%appdata%\code", Mode.Windows, @"D:\Roaming\code", redirected);
Conversion(@"%appdata%\code", Mode.GitBash, "/d/Roaming/code", redirected);
Conversion(@"%appdata%\code", Mode.UserProfile, @"%appdata%\code", redirected);
Conversion(@"%appdata%\code", Mode.Home, @"%appdata%\code", redirected);
var envClipboard = new FakeClipboard { Text = @"%appdata%\code", Sequence = 500 };
var envSearch = new SearchEngine(envClipboard);
var envPreview = envSearch.Search(@"\w", @"\", environment).Single();
Equal(@"C:\Users\Alice\AppData\Roaming\code", envPreview.Candidate.Text, "clipboard environment variable selector");
Equal<uint?>(500, envPreview.ExpectedSequence, "environment clipboard sequence");
Equal(0, envClipboard.Writes, "environment preview never copies");
var envDirect = envSearch.Search(@"\g %AppData%\code", @"\", environment).Single();
Equal("/c/Users/Alice/AppData/Roaming/code", envDirect.Candidate.Text, "direct environment selector");
Equal<uint?>(null, envDirect.ExpectedSequence, "direct environment input");
Equal(1, envClipboard.Reads, "direct environment input does not read clipboard");
var envBackslash = envSearch.Search(@"\b %APPDATA%/code", @"\", environment).Single();
Equal(@"%APPDATA%\code", envBackslash.Candidate.Text, "B keeps variable syntax");
Equal(CommitStatus.Success, envSearch.Commit(envDirect), "environment selector explicit commit");
Equal("/c/Users/Alice/AppData/Roaming/code", envClipboard.Text, "environment selector copies resolved path");

// Old rejected inputs are still excluded from semantic conversion.
foreach (var input in new[] {
    @"relative\path", @"C:relative", @"\rooted", @"\\server\share\a", "//server/share/a",
    "/home/alice/a", "/mnt/wsl/path", @"C:\\a", "/c//a", "/mnt/c//a",
    "%TEMP%/foo", "$OTHER/foo", "~alice/a"
}) SemanticUnchanged(input);

// Invalid, ambiguous, or non-path text must not produce candidates even
// for lexical modes. The URL guard intentionally includes C://.
foreach (var invalid in new[] {
    "", "   ", "\r\n\r\n", "file.txt", "C:relative", "C:", "ordinary text",
    @"\\?\C:\long", @"\\.\PhysicalDrive0", "//?/C:/long", "//./PhysicalDrive0",
    @"\\\\.\\PhysicalDrive0", "https://example.org/a", "file:///C:/Users/Alice",
    "C://a", "C:/x;D:/y", "C:/x; /d/y", @"C:\x;%USERPROFILE%\y",
    "C:/x; $HOME/y", "C:/x; '/mnt/c/y'", "C:/x;/home/alice/y", "C:/x;%UNKNOWN%/y",
    "C:/bad|file", "C:/bad:name", "C:/bad<file", "C:/bad*file", "C:/bad\tfile", "C:/bad\0file",
    "K:/x", "\"C:/unclosed", "C:/unclosed\"", "C:/x\"y\"", "\"C:/a\" \"D:/b\"",
    "'a/b' 'c/d'", "my notes about a/b path", "\"not a path\"", "\u0060ordinary words\u0060"
}) Unchanged(invalid);

// Relative, native Linux, UNC, root-relative paths, repeated separators and
// arbitrary variable references are eligible for literal transforms only.
foreach (var (slash, back) in new (string, string)[] {
    ("../src/main.c", @"..\src\main.c"), ("./src/main.c", @".\src\main.c"),
    ("src/main.c", @"src\main.c"), ("C:src/main.c", @"C:src\main.c"),
    ("/home/alice/src/main.c", @"\home\alice\src\main.c"),
    ("/usr/local/bin/git", @"\usr\local\bin\git"),
    ("//server/share/a", @"\\server\share\a"),
    ("//wsl.localhost/Ubuntu-26.04/home/alice", @"\\wsl.localhost\Ubuntu-26.04\home\alice"),
    ("/mnt/c/Users/Alice/src", @"\mnt\c\Users\Alice\src"),
    ("/c/Users/Alice/src", @"\c\Users\Alice\src"),
    ("%MY_PROJECT%/src/main.c", @"%MY_PROJECT%\src\main.c"),
    ("%PROGRAMFILES(X86)%/a", @"%PROGRAMFILES(X86)%\a"),
    ("%HOMEDRIVE%%HOMEPATH%/a", @"%HOMEDRIVE%%HOMEPATH%\a"),
    ("$UNKNOWN/src", @"$UNKNOWN\src"), ("$env:UNKNOWN/src", @"$env:UNKNOWN\src"),
    ("\u0024{UNKNOWN}/src", "\u0024{UNKNOWN}\\src"), ("\u0024{env:APPDATA}/src", "\u0024{env:APPDATA}\\src"),
    ("~other/src", @"~other\src"), ("C:/a//b", @"C:\a\\b"),
    ("/mnt//c/a", @"\mnt\\c\a"),
    ("\"relative folder/日本語/😀.c\"", "\"relative folder\\日本語\\😀.c\"")
})
{
    Conversion(slash, Mode.Backslash, back);
    Conversion(back, Mode.Slash, slash);
    Conversion(PathConverter.Convert(slash, Mode.Backslash, standard), Mode.Slash, slash);
    Conversion(PathConverter.Convert(back, Mode.Slash, standard), Mode.Backslash, back);
    Conversion(slash, Mode.Backslash, back, new(null));
}

// Deliberately unresolved variables must not block literal transformations.
foreach (var c in new[] { standard, environment, new ConversionContext(null),
    new ConversionContext(@"C:\Users\Alice", null, _ => @"\\server\share"),
    new ConversionContext(@"C:\Users\Alice", null, _ => @"D:\a\..\b") })
{
    Conversion("%UNDEFINED%/a", Mode.Backslash, @"%UNDEFINED%\a", c);
    Conversion(@"%UNDEFINED%\a", Mode.Slash, "%UNDEFINED%/a", c);
    Conversion(@"%UNDEFINED%\a", Mode.Escape, @"%UNDEFINED%\\a", c);
    Conversion(@"%UNDEFINED%\\a", Mode.Unescape, @"%UNDEFINED%\a", c);
}

foreach (var input in new[] { @"C:\Users\Alice\a", @"C:\", @"..\src\日本語.c", @"src\main.c",
    @"%APPDATA%\code", @"%UNKNOWN%\code", @"$env:UNKNOWN\x", @"\\server\share\x",
    @"\\wsl.localhost\Ubuntu-26.04\home\alice", @"C:\a\\b",
    "  \"C:\\Users\\Alice\\a b\\\"\t", "C:\\a\r\n\r\n..\\b",
    "'C:\\Users\\Alice\\a b'", "\u0060C:\\Users\\Alice\\a b\u0060" })
{
    var escaped = PathConverter.Convert(input, Mode.Escape, standard);
    Equal(true, escaped != input, "E produces escaped output " + input);
    Conversion(escaped, Mode.Unescape, input);
    Equal(true, PathConverter.GetCandidates(escaped, standard).Any(c => c.Mode == Mode.Unescape),
        "U appears after escaping " + input);
}
Conversion(@"\\server\share\a", Mode.Unescape, @"\\server\share\a");
Conversion(@"\\server\\share\\a", Mode.Unescape, @"\\server\\share\\a");
Conversion(@"\\\server\share\a", Mode.Unescape, @"\\\server\share\a");
Conversion(@"\\root\\file", Mode.Unescape, @"\\root\\file"); // ambiguous UNC: don't guess
Conversion(@"C:\a\\b", Mode.Unescape, @"C:\a\b");
Conversion("  \"C:/Users/Alice/a b\"\t", Mode.Unquote, "  C:/Users/Alice/a b\t");
Conversion("'../src/a.c'", Mode.Unquote, "../src/a.c");
Conversion("\u0060/home/alice/file\u0060", Mode.Unquote, "/home/alice/file");
Conversion("\"file name.txt\"", Mode.Unquote, "file name.txt");
Conversion("\".bashrc\"", Mode.Unquote, ".bashrc");
Conversion("\".gitignore\"", Mode.Unquote, ".gitignore");
Conversion("\"%UNDEFINED%\\a\"", Mode.Unquote, @"%UNDEFINED%\a");
Conversion("\"C:/Users/Alice/O'Brien\"", Mode.Unquote, "C:/Users/Alice/O'Brien");
Conversion("'C:/Users/Alice/O'Brien'", Mode.Unquote, "'C:/Users/Alice/O'Brien'");
Conversion("\"https://example.org/a\"", Mode.Unquote, "\"https://example.org/a\"");
Conversion("\"C:/a\" \"D:/b\"", Mode.Unquote, "\"C:/a\" \"D:/b\"");
Conversion(" \"C:/a\"\r\n\r\nplain text\n'../b'\r", Mode.Unquote, " C:/a\r\n\r\nplain text\n../b\r");
Conversion("\u0060C:/Users/Alice/a\u0060", Mode.Backslash, "\u0060C:\\Users\\Alice\\a\u0060");
Conversion("\u0060C:/Users/Alice/a\u0060", Mode.Windows, "\u0060C:/Users/Alice/a\u0060");
Equal(2, PathConverter.GetCandidates(" \"C:/a\"\r\n\r\nplain text\n'../b'\r", standard)
    .Single(c => c.Mode == Mode.Unquote).ChangedLines, "Q multiline changed line count");

string mixed = "  C:\\Users\\Alice\\a\r\n\r\nnot a path\n\"D:/b c\"\r /mnt/e/x\n";
string expected = "  /c/Users/Alice/a\r\n\r\nnot a path\n\"/d/b c\"\r /e/x\n";
Conversion(mixed, Mode.GitBash, expected);
var multi = PathConverter.GetCandidates(mixed, standard).Single(x => x.Mode == Mode.GitBash);
Equal(expected, multi.Text, "multi copy full text");
Equal("  /c/Users/Alice/a", multi.Preview, "first changed line");
Equal(3, multi.ChangedLines, "mixed changed count");
var firstUnchanged = PathConverter.GetCandidates("/c/foo\nD:/bar", standard)
    .Single(x => x.Mode == Mode.GitBash);
Equal("/d/bar", firstUnchanged.Preview, "skip unchanged first line");
Equal(1, firstUnchanged.ChangedLines, "changed lines only");

foreach (char drive in "ABCDEFGHIJKLMNOPQRSTUVWXYZ")
foreach (string tail in new[] { "", "a", "MiXeD", "日本語/😀/💻", "one  two/./three/../", "a'b/", "a;b" })
{
    string lower = char.ToLowerInvariant(drive).ToString();
    string win = drive + @":\" + tail.Replace('/', '\\');
    string bash = "/" + lower + "/" + tail;
    string wsl = "/mnt/" + lower + "/" + tail;
    Conversion(win, Mode.GitBash, bash);
    Conversion(win, Mode.Wsl, wsl);
    Conversion(bash, Mode.Windows, win);
    Conversion(wsl, Mode.Windows, win);
    Conversion(bash, Mode.Wsl, wsl);
    Conversion(wsl, Mode.GitBash, bash);
}

var clipboard = new FakeClipboard { Text = path, Sequence = 7 };
var search = new SearchEngine(clipboard);
Equal(0, search.Search("C:/path", "", standard).Count, "global query disabled");
Equal(0, search.Search("C:/path", "*", standard).Count, "wildcard query disabled");
Equal(0, search.Search("bad", "psw", standard).Count, "invalid keyword");
Equal(0, clipboard.Reads, "no implicit clipboard reads");
var fromClipboard = search.Search("psw", "psw", standard);
Equal(7, fromClipboard.Count, "clipboard default");
Equal(1, clipboard.Reads, "clipboard read once per query");
Equal(0, clipboard.Writes, "query never writes");
Equal<uint?>(7, fromClipboard[0].ExpectedSequence, "clipboard generation captured");
var git = fromClipboard.Single(x => x.Candidate.Mode == Mode.GitBash);
clipboard.Sequence++;
Equal(CommitStatus.ClipboardChanged, search.Commit(git), "stale clipboard rejected");
Equal(path, clipboard.Text, "stale commit preserves clipboard");
clipboard.Sequence = 10;
var fresh = search.Search("custom", "custom", standard).Single(x => x.Candidate.Mode == Mode.GitBash);
Equal(CommitStatus.Success, search.Commit(fresh), "fresh clipboard commit");
Equal("/c/Users/Alice/日本語/two  spaces", clipboard.Text, "copy selected result");
var reads = clipboard.Reads;
var direct = search.Search("NEW C:/a  b  ", "new", standard).Single(x => x.Candidate.Mode == Mode.Windows);
Equal(@"C:\a  b  ", direct.Candidate.Text, "raw search text preserved");
Equal<uint?>(null, direct.ExpectedSequence, "direct input does not depend on clipboard");
Equal("  C:\\a", search.Search("new   C:/a", "new", standard).Single(x => x.Candidate.Mode == Mode.Windows).Candidate.Text, "preserve spaces after single keyword delimiter");
Equal(0, search.Search("new invalid", "new", standard).Count, "no fallback for invalid direct text");
Equal(reads, clipboard.Reads, "direct input never reads clipboard");
clipboard.Sequence++;
Equal(CommitStatus.Success, search.Commit(direct), "direct conversion copies despite change");
Equal(@"C:\a  b  ", clipboard.Text, "direct output");
clipboard.Unavailable = true;
Equal(0, search.Search("new ", "new", standard).Count, "no clipboard text");
Equal(CommitStatus.Unavailable, search.Commit(direct), "write failure");

// The package manifest is the only default keyword source; the search engine
// must still accept user-configured keywords via the host-supplied action keyword.
using (var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "plugin.json"))))
{
    var metadata = manifest.RootElement;
    Equal(@"\", metadata.GetProperty("ActionKeyword").GetString(), "default activation keyword");
    Equal(false, metadata.GetProperty("IsGlobal").GetBoolean(), "global search remains off");
    Equal(typeof(PathConverter).Assembly.GetName().Version?.ToString(3),
        metadata.GetProperty("Version").GetString(), "assembly and manifest versions agree");
    Equal("904F77205D29487282D5416C2B00E1AF", metadata.GetProperty("ID").GetString(), "keep plugin identity on upgrades");
}

var newClipboard = new FakeClipboard { Text = path, Sequence = 20 };
var newSearch = new SearchEngine(newClipboard);
const string keyword = @"\";
Equal(7, newSearch.Search(keyword, keyword, standard).Count, "backslash opens clipboard");
Equal(7, newSearch.Search(keyword + "   ", keyword, standard).Count, "backslash plus whitespace opens clipboard");
Equal(2, newClipboard.Reads, "clipboard once for each explicit empty query");
Equal(@"C:\a", newSearch.Search(@"\ C:/a", keyword, standard).Single(x => x.Candidate.Mode == Mode.Windows).Candidate.Text, "backslash with Windows direct input");
Equal(@"C:\a", newSearch.Search(@"\C:/a", keyword, standard).Single(x => x.Candidate.Mode == Mode.Windows).Candidate.Text, "backslash without delimiter");
Equal(@"C:\a  b", newSearch.Search(@"\ /c/a  b", keyword, standard).Single(x => x.Candidate.Mode == Mode.Windows).Candidate.Text, "backslash with Git Bash direct input");
Equal(@"C:\a", newSearch.Search(@"\ /mnt/c/a", keyword, standard).Single(x => x.Candidate.Mode == Mode.Windows).Candidate.Text, "backslash with WSL direct input");
Equal(@"C:\Users\Alice\a", newSearch.Search(@"\ ~/a", keyword, standard).Single(x => x.Candidate.Mode == Mode.Windows).Candidate.Text, "backslash with tilde direct input");
Equal(@"C:\Users\Alice\a", newSearch.Search(@"\ $HOME/a", keyword, standard).Single(x => x.Candidate.Mode == Mode.Windows).Candidate.Text, "backslash with HOME direct input");
Equal(@"C:\Users\Alice\a", newSearch.Search(@"\ %USERPROFILE%\a", keyword, standard).Single(x => x.Candidate.Mode == Mode.Windows).Candidate.Text, "backslash with USERPROFILE direct input");
Equal(0, newSearch.Search(@"\ invalid", keyword, standard).Count, "backslash invalid input no clipboard fallback");
Equal(0, newSearch.Search(@"\\server\share", keyword, standard).Count, "UNC-like raw prefix never converted");
Equal("//server/share", newSearch.Search(@"\ \\server\share", keyword, standard)
    .Single(x => x.Candidate.Mode == Mode.Slash).Candidate.Text, "explicit UNC input retains full prefix");
Equal("/mnt/c/x", newSearch.Search(@"\s \mnt\c\x", keyword, standard).Single().Candidate.Text,
    "explicit selector permits root-relative input");
Equal(0, newSearch.Search("// learn.microsoft.com", keyword, standard).Count, "URI-handler input does not match PathSwitch keyword");
Equal(2, newClipboard.Reads, "direct and unrelated queries never read clipboard");
Equal(0, newClipboard.Writes, "new prefix never copies during preview");
var suffixDirect = newSearch.Search(@"\ C:/a  b", keyword, standard).Single(x => x.Candidate.Mode == Mode.Windows);
Equal("C:/a  b", suffixDirect.QueryTextDisplay, "host autocomplete suffix excludes keyword");
var rebuiltDirect = newSearch.Search(keyword + " " + suffixDirect.QueryTextDisplay, keyword, standard)
    .Single(x => x.Candidate.Mode == Mode.Windows);
Equal(suffixDirect.Candidate, rebuiltDirect.Candidate, "host autocomplete adds keyword exactly once");
var suffixClipboard = newSearch.Search(keyword, keyword, standard).First();
Equal(" ", suffixClipboard.QueryTextDisplay, "clipboard autocomplete avoids fallback to result title");
var rebuiltClipboard = newSearch.Search((keyword + " " + suffixClipboard.QueryTextDisplay).Trim(), keyword, standard).First();
Equal(suffixClipboard.Candidate, rebuiltClipboard.Candidate, "host autocomplete preserves clipboard-only query");


var options = PluginPreferences.ModeOptions;
Equal(11, options.Count, "one setting per mode");
Equal(11, options.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count(), "unique persistent setting keys");
Equal(true, options.Select(o => o.Mode).SequenceEqual(Enum.GetValues<Mode>()), "preserve mode order");
Equal(true, PluginPreferences.Default.EnabledModes.SetEquals(Enum.GetValues<Mode>()), "fresh install enables all modes");
Equal(true, PluginPreferences.FromOptions([]).EnabledModes.SetEquals(Enum.GetValues<Mode>()), "empty saved settings enable all");

string shortcutOrder = new string(options.Select(o => o.Shortcut).ToArray());
Equal("WGLPSBTHEUQ", shortcutOrder, "fixed access-key mapping and relative order");
Equal(11, options.Select(o => o.Shortcut).Distinct().Count(), "unique access keys");
Equal("B · Backslash (\\)", PluginPreferences.Option(Mode.Backslash).DisplayTitle, "visible B access key");
foreach (var option in options)
{
    Equal(option, PluginPreferences.FindShortcut(option.Shortcut), "uppercase shortcut " + option.Shortcut);
    Equal(option, PluginPreferences.FindShortcut(char.ToLowerInvariant(option.Shortcut)), "lowercase shortcut " + option.Shortcut);
    Equal($"{option.Shortcut} · {option.Title}", option.DisplayTitle, "label shows shortcut " + option.Shortcut);
}
var partialThreeMissing = PluginPreferences.FromOptions(options.Where(o => o.Mode is not (Mode.Backslash or Mode.Unescape or Mode.Unquote))
    .Select(o => new SettingValue(o.Key, o.Mode != Mode.GitBash && o.Mode != Mode.Slash))
    .Append(new SettingValue(PluginPreferences.HomeKey, false, @"D:\Dev Home")));
Equal(true, partialThreeMissing.EnabledModes.Contains(Mode.Backslash), "missing B defaults to enabled");
Equal(false, partialThreeMissing.EnabledModes.Contains(Mode.GitBash), "explicit Git Bash false retained (three missing)");
Equal(false, partialThreeMissing.EnabledModes.Contains(Mode.Slash), "explicit Slash false retained (three missing)");
Equal(@"D:\Dev Home", partialThreeMissing.GitBashHome, "configured home retained (three missing)");

var partialTwoMissing = PluginPreferences.FromOptions(options.Where(o => o.Mode is not (Mode.Unescape or Mode.Unquote))
    .Select(o => new SettingValue(o.Key, o.Mode != Mode.GitBash && o.Mode != Mode.Escape))
    .Append(new SettingValue(PluginPreferences.HomeKey, false, @"D:\Dev Home")));
Equal(true, partialTwoMissing.EnabledModes.Contains(Mode.Unescape), "missing U defaults to enabled");
Equal(true, partialTwoMissing.EnabledModes.Contains(Mode.Unquote), "missing Q defaults to enabled");
Equal(false, partialTwoMissing.EnabledModes.Contains(Mode.GitBash), "explicit Git Bash false retained (two missing)");
Equal(false, partialTwoMissing.EnabledModes.Contains(Mode.Escape), "explicit Escape false retained (two missing)");
Equal(@"D:\Dev Home", partialTwoMissing.GitBashHome, "configured home retained (two missing)");

var migrated = PluginPreferences.FromOptions([new(PluginPreferences.HomeKey, false, @"D:\Dev Home")]);
Equal(@"D:\Dev Home", migrated.GitBashHome, "preserve old home setting on upgrade");
Equal(11, migrated.EnabledModes.Count, "missing visibility options default to enabled on upgrade");
var partial = PluginPreferences.FromOptions([
    new("ShowGitBash", false), new("ShowWsl", true), new("UnknownFutureKey", false),
    new(PluginPreferences.HomeKey, false, @"D:\Dev Home")
]);
Equal(false, partial.EnabledModes.Contains(Mode.GitBash), "explicit false retained");
Equal(true, partial.EnabledModes.Contains(Mode.Wsl), "explicit true retained");
Equal(10, partial.EnabledModes.Count, "missing and unknown visibility keys handled");
Equal(@"D:\Dev Home", partial.GitBashHome, "visibility updates preserve configured home");
var reenabled = PluginPreferences.FromOptions([new("ShowGitBash", true)]);
Equal(true, reenabled.EnabledModes.Contains(Mode.GitBash), "re-enabled option appears");
Equal(false, partial.EnabledModes.Contains(Mode.GitBash), "previous settings snapshot immutable");

const string full = "\"C:\\Users\\Alice\\a  b\"\r\nC:/Users/Alice/c d\r\nC:\\\\Users\\\\Alice\\\\escaped";
var complete = PathConverter.GetCandidates(full, standard);
Equal(11, complete.Count, "fixture produces every mode");
// Shortcut syntax, separate path/clipboard sources, no side effects on queries.
var shortcutClipboard = new FakeClipboard { Text = full, Sequence = 50 };
var shortcutSearch = new SearchEngine(shortcutClipboard);
foreach (var option in options)
{
    var expectedCandidate = complete.Single(c => c.Mode == option.Mode);
    string upper = option.Shortcut.ToString();
    string lower = upper.ToLowerInvariant();
    foreach (var prefix in new[] { upper, lower, " " + upper, "  " + lower + " " })
    {
        int readsBefore = shortcutClipboard.Reads;
        var one = shortcutSearch.Search(keyword + prefix, keyword, standard);
        Equal(1, one.Count, "clipboard selector " + prefix);
        Equal(expectedCandidate, one.Single().Candidate, "clipboard candidate " + prefix);
        Equal<uint?>(50, one.Single().ExpectedSequence, "clipboard sequence " + prefix);
        Equal(readsBefore + 1, shortcutClipboard.Reads, "selector reads clipboard once " + prefix);
    }
    foreach (var prefix in new[] { upper, lower, " " + upper, "\t" + lower })
    {
        int readsBefore = shortcutClipboard.Reads;
        var one = shortcutSearch.Search(keyword + prefix + " " + full, keyword, standard);
        Equal(1, one.Count, "direct selector " + prefix);
        Equal(expectedCandidate, one.Single().Candidate, "direct candidate " + prefix);
        Equal<uint?>(null, one.Single().ExpectedSequence, "direct source no sequence " + prefix);
        Equal(readsBefore, shortcutClipboard.Reads, "selector direct no clipboard " + prefix);
    }
    var filtered = shortcutSearch.Search(keyword + lower, keyword, standard).Single();
    Equal(lower, filtered.QueryTextDisplay, "filtered query suffix " + lower);
    var rebuilt = shortcutSearch.Search(keyword + " " + filtered.QueryTextDisplay, keyword, standard).Single();
    Equal(filtered.Candidate, rebuilt.Candidate, "autocomplete preserves clipboard selector " + lower);
    var directFiltered = shortcutSearch.Search(keyword + lower + " " + full, keyword, standard).Single();
    var directRebuilt = shortcutSearch.Search(keyword + " " + directFiltered.QueryTextDisplay, keyword, standard).Single();
    Equal(directFiltered.Candidate, directRebuilt.Candidate, "autocomplete preserves direct selector " + lower);
}
Equal(0, shortcutClipboard.Writes, "all shortcut previews are side-effect free");
Equal("/mnt/c/Users/Alice/a", shortcutSearch.Search("pswL C:/Users/Alice/a", "psw", standard).Single().Candidate.Text,
    "shortcuts obey customized keyword");
Equal(@"C:\a", shortcutSearch.Search("new W /c/a", "new", standard).Single().Candidate.Text,
    "custom keyword with space and shortcut");
Equal("  /c/a  b", shortcutSearch.Search(@"\g   C:/a  b", keyword, standard).Single().Candidate.Text,
    "selector removes only one delimiter and preserves other leading spaces");
Equal("/c/a  b", shortcutSearch.Search("\\g\tC:/a  b", keyword, standard).Single().Candidate.Text, "tab delimiter");
Equal("/c/a", shortcutSearch.Search(@"\g C:/a", keyword, standard).Single().Candidate.Text, "explicit Git Bash");
Equal(@"\mnt\c\a", shortcutSearch.Search(@"\b /mnt/c/a", keyword, standard).Single().Candidate.Text, "B does literal replacement");
Equal(@"C:\a", shortcutSearch.Search(@"\w /mnt/c/a", keyword, standard).Single().Candidate.Text, "W resolves Windows drive");
int unknownReads = shortcutClipboard.Reads;
foreach (var invalid in new[] { @"\x", @"\X C:/a", @"\ss", @"\s relative",
    @"\s /home/alice", @"\b https://example.org", @"\b C:relative", @"\b \\server\share", @"\Ｗ"})
    Equal(0, shortcutSearch.Search(invalid, keyword, standard).Count, "unknown or invalid selector: " + invalid);
Equal(unknownReads, shortcutClipboard.Reads, "invalid/unknown selector never falls back to clipboard");
foreach (char drive in "ABCDEFGHIJKLMNOPQRSTUVWXYZ")
{
    foreach (char letter in new[] { drive, char.ToLowerInvariant(drive) })
    {
        string inputPath = letter + ":/hello";
        int before = shortcutClipboard.Reads;
        var directDrive = shortcutSearch.Search(keyword + inputPath, keyword, standard);
        Equal(true, PathConverter.GetCandidates(inputPath, standard).SequenceEqual(directDrive.Select(r => r.Candidate)),
            "direct drive not mistaken for selector " + letter);
        Equal(before, shortcutClipboard.Reads, "drive input does not read clipboard " + letter);
        var selectedDrive = shortcutSearch.Search(keyword + "w " + inputPath, keyword, standard).Single();
        Equal(drive + @":\hello", selectedDrive.Candidate.Text, "selector with drive " + letter);
    }
}

// An enabled selector for an unchanged conversion must return no result.
int unchangedReads = shortcutClipboard.Reads;
Equal(0, shortcutSearch.Search(@"\s C:/unchanged", keyword, standard).Count, "unchanged slash selector no result");
Equal(0, shortcutSearch.Search(@"\b C:\unchanged", keyword, standard).Count, "unchanged backslash selector no result");
Equal(0, shortcutSearch.Search(@"\w C:\unchanged", keyword, standard).Count, "unchanged Windows selector no result");
Equal(unchangedReads, shortcutClipboard.Reads, "unchanged direct input never falls back");
var clipChange = shortcutSearch.Search(keyword + "b", keyword, standard).Single();
shortcutClipboard.Sequence++;
Equal(CommitStatus.ClipboardChanged, shortcutSearch.Commit(clipChange), "selector clipboard change rejected");
Equal(full, shortcutClipboard.Text, "stale clipboard untouched");
var selectedNew = shortcutSearch.Search(keyword + "b", keyword, standard).Single();
Equal(CommitStatus.Success, shortcutSearch.Commit(selectedNew), "B copies only on explicit commit");
Equal(selectedNew.Candidate.Text, shortcutClipboard.Text, "B copies full multiline result");
var directNew = shortcutSearch.Search(@"\s C:\foo", keyword, standard).Single();
shortcutClipboard.Sequence++;
Equal(CommitStatus.Success, shortcutSearch.Commit(directNew), "direct selector independent of clipboard");
Equal("C:/foo", shortcutClipboard.Text, "direct selector copies exact result");

var visibilityClipboard = new FakeClipboard { Text = full, Sequence = 30 };
var visibilitySearch = new SearchEngine(visibilityClipboard);
for (int mask = 0; mask < (1 << options.Count); mask++)
{
    var saved = options.Select((option, bit) => new SettingValue(option.Key, (mask & (1 << bit)) != 0))
        .Append(new SettingValue(PluginPreferences.HomeKey, false, @"D:\Dev Home")).ToArray();
    var current = PluginPreferences.FromOptions(saved);
    var expectedModes = options.Where((_, bit) => (mask & (1 << bit)) != 0).Select(x => x.Mode).ToArray();
    var expectedCandidates = complete.Where(c => expectedModes.Contains(c.Mode)).ToArray();
    Equal(true, current.EnabledModes.SetEquals(expectedModes), $"stored settings subset {mask}");
    Equal(@"D:\Dev Home", current.GitBashHome, $"home unaffected subset {mask}");
    Equal(true, expectedCandidates.SequenceEqual(PathConverter.GetCandidates(full, standard, current.EnabledModes)),
        $"filter only changes candidate visibility {mask}");

    int readsBefore = visibilityClipboard.Reads;
    var directResults = visibilitySearch.Search(keyword + " " + full, keyword, standard, current.EnabledModes);
    Equal(true, expectedCandidates.SequenceEqual(directResults.Select(r => r.Candidate)), $"direct result subset {mask}");
    Equal(true, directResults.All(r => r.ExpectedSequence is null), $"direct source retained {mask}");
    Equal(readsBefore, visibilityClipboard.Reads, $"direct mode never reads clipboard {mask}");

    var clipboardResults = visibilitySearch.Search(keyword, keyword, standard, current.EnabledModes);
    Equal(true, expectedCandidates.SequenceEqual(clipboardResults.Select(r => r.Candidate)), $"clipboard subset {mask}");
    Equal(true, clipboardResults.All(r => r.ExpectedSequence == 30), $"clipboard guard retained {mask}");
    Equal(readsBefore + (mask == 0 ? 0 : 1), visibilityClipboard.Reads, $"no clipboard read if all off {mask}");
    foreach (var option in options)
    {
        var expectedForMode = expectedCandidates.Where(c => c.Mode == option.Mode).ToArray();
        int selectorReads = visibilityClipboard.Reads;
        var selectedDirect = visibilitySearch.Search(keyword + option.Shortcut + " " + full, keyword, standard, current.EnabledModes);
        Equal(true, expectedForMode.SequenceEqual(selectedDirect.Select(r => r.Candidate)), $"direct selector {option.Shortcut} subset {mask}");
        Equal(true, selectedDirect.All(r => r.ExpectedSequence is null), $"direct selector source {option.Shortcut} subset {mask}");
        Equal(selectorReads, visibilityClipboard.Reads, $"direct selector does not read clipboard {option.Shortcut} subset {mask}");
        var selectedClipboard = visibilitySearch.Search(keyword + option.Shortcut, keyword, standard, current.EnabledModes);
        Equal(true, expectedForMode.SequenceEqual(selectedClipboard.Select(r => r.Candidate)), $"clipboard selector {option.Shortcut} subset {mask}");
        Equal(true, selectedClipboard.All(r => r.ExpectedSequence == 30), $"clipboard selector sequence {option.Shortcut} subset {mask}");
        Equal(selectorReads + expectedForMode.Length, visibilityClipboard.Reads, $"disabled selector does not read clipboard {option.Shortcut} subset {mask}");
    }
}
Equal(0, visibilityClipboard.Writes, "visibility queries never write clipboard");
var onlyWindows = PluginPreferences.FromOptions(options.Select(o => new SettingValue(o.Key, o.Mode == Mode.Windows)));
Equal(0, visibilitySearch.Search(@"\ C:\already", keyword, standard, onlyWindows.EnabledModes).Count,
    "enabled mode still omitted when unchanged");
Equal(11, visibilitySearch.Search(keyword, keyword, standard, PluginPreferences.Default.EnabledModes).Count,
    "re-enable all options on next query");
var selectedGit = visibilitySearch.Search(keyword, keyword, standard, partial.EnabledModes);
Equal(true, selectedGit.All(r => r.Candidate.Mode != Mode.GitBash), "disabled mode not actionable");
var enabledWsl = selectedGit.Single(r => r.Candidate.Mode == Mode.Wsl);
Equal(CommitStatus.Success, visibilitySearch.Commit(enabledWsl), "enabled candidate copies normally");
Equal(enabledWsl.Candidate.Text, visibilityClipboard.Text, "copy keeps multiline content");

// Late results and actions: exercise the same guard used by Main.Query and Commit.
var guard = new QueryGuard();
var guardedClipboard = new FakeClipboard { Text = @"C:\a", Sequence = 60 };
var guardedSearch = new SearchEngine(guardedClipboard);
long oldTicket = guard.Begin(100)!.Value;
var oldCandidate = guardedSearch.Search(keyword, keyword, standard).Single(x => x.Candidate.Mode == Mode.GitBash);
long currentTicket = guard.Begin(101)!.Value;
var currentCandidate = guardedSearch.Search(keyword + "s", keyword, standard).Single();
Equal(false, guard.IsCurrent(oldTicket), "superseded query is stale");
Equal(true, guard.IsCurrent(currentTicket), "new query remains current");
Equal<long?>(null, guard.Begin(100), "out-of-order host generation rejected");
Equal(true, guard.IsCurrent(currentTicket), "late old generation cannot invalidate new result");
Equal(CommitStatus.QueryChanged, guard.Commit(oldTicket, () => guardedSearch.Commit(oldCandidate)), "stale action rejected");
Equal(0, guardedClipboard.Writes, "stale action never invokes clipboard");
Equal(CommitStatus.Success, guard.Commit(currentTicket, () => guardedSearch.Commit(currentCandidate)), "current action copies");
Equal("C:/a", guardedClipboard.Text, "current selected shortcut copied");
Equal(CommitStatus.QueryChanged, guard.Commit(currentTicket, () => guardedSearch.Commit(currentCandidate)), "duplicate action rejected");
Equal(1, guardedClipboard.Writes, "successful action cannot execute twice");
long emptyTicket = guard.Begin(102)!.Value;
var emptyCandidate = guardedSearch.Search(@"\w invalid", keyword, standard);
Equal(0, emptyCandidate.Count, "new invalid query has no result");
Equal(false, guard.IsCurrent(currentTicket), "empty results invalidate previous candidate");
long sameGen = guard.Begin(102)!.Value;
Equal(false, guard.IsCurrent(emptyTicket), "new call on same generation supersedes prior call");
Equal(true, guard.IsCurrent(sameGen), "latest call on same generation is current");
int applied = 0;
guard.Invalidate(() => applied++);
Equal(1, applied, "settings update applied");
Equal(false, guard.IsCurrent(sameGen), "settings change invalidates result");
Equal(CommitStatus.QueryChanged, guard.Commit(sameGen, () => guardedSearch.Commit(currentCandidate)), "obsolete settings prevent copy");
Equal(1, guardedClipboard.Writes, "obsolete settings do not write clipboard");
long newTicket = guard.Begin(103)!.Value;
var guardedCandidate = guardedSearch.Search(keyword + "w", keyword, standard).Single();
guardedClipboard.Sequence++;
Equal(CommitStatus.ClipboardChanged, guard.Commit(newTicket, () => guardedSearch.Commit(guardedCandidate)), "query guard still honors clipboard sequence");
Equal("C:/a", guardedClipboard.Text, "clipboard content unchanged after failed guarded action");
long retryTicket = guard.Begin(104)!.Value;
var retry = guardedSearch.Search(@"\w C:/retry", keyword, standard).Single();
guardedClipboard.Unavailable = true;
Equal(CommitStatus.Unavailable, guard.Commit(retryTicket, () => guardedSearch.Commit(retry)), "write failure reported");
Equal(true, guard.IsCurrent(retryTicket), "unavailable write permits retry");
guardedClipboard.Unavailable = false;
Equal(CommitStatus.Success, guard.Commit(retryTicket, () => guardedSearch.Commit(retry)), "retry current result");
Equal(@"C:\retry", guardedClipboard.Text, "retry copies correct text");

int compatibilityStart = assertions;
var vectors = JsonSerializer.Deserialize<CompatibilityVector[]>(
    File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "compatibility.json")))!;
foreach (var v in vectors)
    Conversion(v.Input, Enum.Parse<Mode>(v.Mode), v.Expected, new(v.Profile, v.Home, name => v.Environment?.GetValueOrDefault(name)));
Console.WriteLine($"Regression vectors: {assertions - compatibilityStart} assertions.");
if (args.Contains("--windows-clipboard"))
{
    if (!OperatingSystem.IsWindows())
    {
        Console.Error.WriteLine("--windows-clipboard requires Windows and will overwrite the current clipboard.");
        return 2;
    }
    var native = new PathSwitch.Run.NativeClipboard();
    const string seed = "C:\\a  b\r\nD:\\日本語";
    Equal(CommitStatus.Success, native.Write(seed, null), "native write");
    var saved = native.Read();
    Equal<string?>(seed, saved?.Text, "native read exact UTF-16 and CRLF");
    if (saved is not null)
    {
        Equal(CommitStatus.Success, native.Write("changed", null), "native change");
        Equal(CommitStatus.ClipboardChanged, native.Write("stale", saved.Sequence), "native stale sequence guard");
        Equal<string?>("changed", native.Read()?.Text, "native stale write leaves clipboard alone");
        var changed = native.Read();
        if (changed is not null)
        {
            Equal(CommitStatus.Success, native.Write(seed, changed.Sequence), "native guarded write");
            Equal<string?>(seed, native.Read()?.Text, "native guarded write result");
        }
    }
}
Console.WriteLine($"PathSwitch: {assertions - errors.Count}/{assertions} assertions passed.");
foreach (var error in errors) Console.Error.WriteLine(error);
return errors.Count == 0 ? 0 : 1;

sealed record CompatibilityVector(string Input, string Mode, string Expected, string Profile, string Home,
    Dictionary<string, string>? Environment = null);
sealed class FakeClipboard : IClipboard
{
    public string Text = "";
    public uint Sequence;
    public int Reads;
    public int Writes;
    public bool Unavailable;
    public ClipboardSnapshot? Read()
    {
        Reads++;
        return Unavailable ? null : new(Text, Sequence);
    }
    public CommitStatus Write(string text, uint? expectedSequence)
    {
        Writes++;
        if (Unavailable) return CommitStatus.Unavailable;
        if (expectedSequence.HasValue && Sequence != expectedSequence.Value) return CommitStatus.ClipboardChanged;
        Text = text;
        Sequence++;
        return CommitStatus.Success;
    }
}

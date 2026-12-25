using System.Collections.Frozen;

namespace PathSwitch.Core;

// Stable keys are part of the settings format; never derive them from labels.
public sealed record ModeOption(Mode Mode, string Key, string Title, char Shortcut)
{
    public string DisplayTitle => $"{Shortcut} · {Title}";
}
public sealed record SettingValue(string Key, bool Value, string? TextValue = null);

public sealed class PluginPreferences
{
    public const string HomeKey = "GitBashHome";

    public static IReadOnlyList<ModeOption> ModeOptions { get; } = Array.AsReadOnly(new[]
    {
        new ModeOption(Mode.Windows, "ShowWindows", "Windows", 'W'),
        new ModeOption(Mode.GitBash, "ShowGitBash", "Git Bash", 'G'),
        new ModeOption(Mode.Wsl, "ShowWsl", "WSL", 'L'),
        new ModeOption(Mode.UserProfile, "ShowUserProfile", "%userprofile%", 'P'),
        new ModeOption(Mode.Slash, "ShowSlash", "Slash (/)", 'S'),
        new ModeOption(Mode.Backslash, "ShowBackslash", @"Backslash (\)", 'B'),
        new ModeOption(Mode.Tilde, "ShowTilde", "Tilde (~)", 'T'),
        new ModeOption(Mode.Home, "ShowHome", "$HOME", 'H'),
        new ModeOption(Mode.Escape, "ShowEscape", "Backslash escape", 'E'),
        new ModeOption(Mode.Unescape, "ShowUnescape", "Backslash unescape", 'U'),
        new ModeOption(Mode.Unquote, "ShowUnquote", "Unquote", 'Q'),
    });

    public static PluginPreferences Default { get; } = FromOptions(null);

    public string? GitBashHome { get; }
    public IReadOnlySet<Mode> EnabledModes { get; }

    private PluginPreferences(string? gitBashHome, IReadOnlySet<Mode> enabledModes)
    {
        GitBashHome = gitBashHome;
        EnabledModes = enabledModes;
    }

    // PowerToys supplies a settings snapshot. Missing keys (including on upgrade
    // from older versions) use the default. Explicit false is distinct from a missing key.
    public static PluginPreferences FromOptions(IEnumerable<SettingValue>? options)
    {
        var enabled = Enum.GetValues<Mode>().ToHashSet();
        string? home = null;
        if (options is not null)
        {
            foreach (var option in options)
            {
                if (option.Key == HomeKey)
                {
                    home = option.TextValue;
                    continue;
                }
                var mode = ModeOptions.FirstOrDefault(m => m.Key == option.Key);
                if (mode is null) continue;
                if (option.Value) enabled.Add(mode.Mode);
                else enabled.Remove(mode.Mode);
            }
        }
        return new PluginPreferences(home, enabled.ToFrozenSet());
    }

    public static ModeOption Option(Mode mode) => ModeOptions.Single(option => option.Mode == mode);

    public static ModeOption? FindShortcut(char key) =>
        ModeOptions.FirstOrDefault(option => option.Shortcut == char.ToUpperInvariant(key));
}

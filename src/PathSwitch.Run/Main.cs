using System.Windows.Controls;
using Microsoft.PowerToys.Settings.UI.Library;
using PathSwitch.Core;
using Wox.Plugin;

namespace PathSwitch.Run;

public sealed class Main : IPlugin, ISettingProvider
{
    public static string PluginID => "904F77205D29487282D5416C2B00E1AF";
    public string Name => "PathSwitch";
    public string Description => "Convert paths to Windows, Git Bash, WSL, and home-relative formats.";

    private const string IconPath = "Images/pathswitch.png";
    private readonly SearchEngine engine = new(new NativeClipboard());
    private readonly QueryGuard guard = new();
    private PluginInitContext? context;
    private PluginPreferences preferences = PluginPreferences.Default;

    public void Init(PluginInitContext context) => this.context = context;

    public IEnumerable<PluginAdditionalOption> AdditionalOptions
    {
        get
        {
            foreach (var option in PluginPreferences.ModeOptions)
            {
                yield return new PluginAdditionalOption
                {
                    Key = option.Key,
                    PluginOptionType = PluginAdditionalOption.AdditionalOptionType.Checkbox,
                    DisplayLabel = "Show " + option.Title,
                    Value = true,
                };
            }
            yield return new PluginAdditionalOption
            {
                Key = PluginPreferences.HomeKey,
                PluginOptionType = PluginAdditionalOption.AdditionalOptionType.Textbox,
                DisplayLabel = "Git Bash home directory",
                DisplayDescription = "Absolute Windows path for ~ and $HOME. Leave blank to use USERPROFILE.",
                PlaceholderText = @"C:\Users\username",
                TextValue = "",
            };
        }
    }

    public void UpdateSettings(PowerLauncherPluginSettings settings)
    {
        var updated = PluginPreferences.FromOptions(settings.AdditionalOptions?
            .Select(o => new SettingValue(o.Key, o.Value, o.TextValue)));
        guard.Invalidate(() => Volatile.Write(ref preferences, updated));
    }

    public Control CreateSettingPanel() =>
        new Label { Content = "Use the PowerToys Run plugin settings to configure PathSwitch." };

    public List<Result> Query(Query query)
    {
        if (guard.Begin(query.QueryGeneration) is not long ticket) return [];
        // Keep the home and visibility configuration from one immutable
        // snapshot, even if settings are updated concurrently with a query.
        var snapshot = Volatile.Read(ref preferences);
        var conversionContext = new ConversionContext(
            Environment.GetEnvironmentVariable("USERPROFILE"),
            snapshot.GitBashHome,
            Environment.GetEnvironmentVariable);
        var results = engine.Search(query.RawUserQuery, query.ActionKeyword, conversionContext, snapshot.EnabledModes)
            .Select(result => BuildResult(result, ticket)).ToList();
        return guard.IsCurrent(ticket) ? results : [];
    }

    private Result BuildResult(SearchResult result, long ticket)
    {
        var candidate = result.Candidate;
        var option = PluginPreferences.Option(candidate.Mode);
        string preview = candidate.Preview;
        if (candidate.ChangedLines > 1) preview += $"  ({candidate.ChangedLines} lines changed)";
        return new Result
        {
            Title = option.DisplayTitle,
            SubTitle = preview,
            IcoPath = IconPath,
            QueryTextDisplay = result.QueryTextDisplay,
            HistoryTitle = option.Title,
            Score = 1000 - (int)candidate.Mode,
            DisableUsageBasedScoring = true,
            Action = _ => Commit(result, ticket),
        };
    }

    private bool Commit(SearchResult result, long ticket)
    {
        var status = guard.Commit(ticket, () => engine.Commit(result));
        if (status == CommitStatus.Success) return true;
        context?.API.ShowNotification(status switch
        {
            CommitStatus.ClipboardChanged => "PathSwitch: Clipboard changed. Run the query again.",
            CommitStatus.QueryChanged => "PathSwitch: Query or settings changed. Run the query again.",
            _ => "PathSwitch: Could not write to the clipboard."
        });
        return false;
    }
}

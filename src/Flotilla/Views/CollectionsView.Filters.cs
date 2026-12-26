using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Flotilla.Steam;
using Flotilla.UI;

namespace Flotilla.Views;

public partial class CollectionsView
{
    enum TagState { Neutral, Required, Excluded }

    // These are the translated UBOAT tags. Steam can also advertise additional tags at runtime.
    static readonly string[] TranslatedTags =
    [
        "World", "Mission", "Graphics", "Simulation", "Ship", "Crew", "Balance", "Gameplay",
        "Modding Tools", "Radio", "User Interface", "Modding Templates"
    ];

    sealed class TagChoice(string name, string group, uint? dlcId = null) : Observable
    {
        public string Name { get; } = name;
        public uint? DlcId { get; } = dlcId;
        public bool CanFilter { get; set => Set(ref field, value); } = true;
        public string DisplayName => AppLanguage.Text(Name);
        public string Group => AppLanguage.Text(group);
        public bool HasGroup => Group.Length > 0;
        public bool StartsDlcGroup => DlcId is not null && HasGroup;
        public bool Required => State == TagState.Required;
        public bool Excluded => State == TagState.Excluded;
        public string RequireLabel => string.Format(AppLanguage.Text(DlcId is null ? "Require tag {0}" : "Require DLC {0}"), DisplayName);
        public string ExcludeLabel => string.Format(AppLanguage.Text(DlcId is null ? "Exclude tag {0}" : "Exclude DLC {0}"), DisplayName);
        public void RefreshLanguage()
        {
            Raise(nameof(DisplayName));
            Raise(nameof(Group));
            Raise(nameof(RequireLabel));
            Raise(nameof(ExcludeLabel));
        }

        public TagState State
        {
            get;
            set
            {
                if (!Set(ref field, value)) return;
                Raise(nameof(Required));
                Raise(nameof(Excluded));
            }
        }
    }

    readonly Dictionary<string, TagChoice> tagChoices = new(StringComparer.OrdinalIgnoreCase);
    IReadOnlyList<WorkshopCollectionTagGroup> tagGroups = [];
    readonly Dictionary<uint, TagChoice> dlcChoices = [];
    IEnumerable<TagChoice> FilterChoices => tagChoices.Values.Concat(dlcChoices.Values);
    IReadOnlyList<uint> RequiredDlc => dlcChoices.Where(pair => pair.Value.Required).Select(pair => pair.Key).ToList();
    IReadOnlyList<uint> ExcludedDlc => dlcChoices.Where(pair => pair.Value.Excluded).Select(pair => pair.Key).ToList();
    CancellationTokenSource? pendingTagRefresh;
    bool learningTags;
    IReadOnlyList<WorkshopCollectionPage>? expandedPages;

    IReadOnlyList<string> RequiredTags => tags.Concat(tagChoices.Values.Where(choice => choice.Required).Select(choice => choice.Name))
        .Where(tag => !tagChoices.TryGetValue(tag, out var choice) || !choice.Excluded)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    IReadOnlyList<string> ExcludedTags => tagChoices.Values.Where(choice => choice.Excluded).Select(choice => choice.Name).ToList();

    static string? MatchTagLabel(string text, IEnumerable<string> knownTags)
    {
        var candidates = knownTags as IReadOnlyCollection<string> ?? knownTags.ToList();
        var canonical = candidates.FirstOrDefault(tag => tag.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (canonical is not null) return canonical;
        var localized = candidates.Where(tag => AppLanguage.Text(tag).Equals(text, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        if (localized.Count > 0) return localized.Count == 1 ? localized[0] : null;
        var aliases = candidates.Where(tag => AppLanguage.MatchesTranslation(tag, text)).Take(2).ToList();
        return aliases.Count == 1 ? aliases[0] : null;
    }

    IReadOnlyList<string> ResolveTypedTags(IReadOnlyList<string> typed)
    {
        var known = tagChoices.Keys.Concat(TranslatedTags).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return typed.Select(tag => MatchTagLabel(tag, known) ?? tag).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    void RememberTags(IReadOnlyList<WorkshopCollectionTagGroup>? groups)
    {
        if (groups is not { Count: > 0 }) return;
        var next = groups.SelectMany(group => group.Tags).ToHashSet(StringComparer.OrdinalIgnoreCase);
        tagGroups = groups;
        if (!next.SetEquals(tagChoices.Keys)) PopulateTags();
    }

    void RememberDlc(IReadOnlyList<WorkshopCollectionDlc>? dlc)
    {
        if (dlc is null) return;
        var changed = false;
        foreach (var item in dlc)
        {
            if (dlcChoices.ContainsKey(item.AppId)) continue;
            dlcChoices.Add(item.AppId, new TagChoice(item.Name, dlcChoices.Count == 0 ? "Required DLC" : "", item.AppId));
            changed = true;
        }
        if (changed) ShowTagChoices();
    }

    void UpdateDlcAvailability()
    {
        foreach (var choice in dlcChoices.Values) choice.CanFilter = owner is null;
        DlcScopeHint.Visibility = dlcChoices.Count > 0 && owner is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    void PopulateTags()
    {
        var previous = tagChoices.Values.Where(choice => choice.State != TagState.Neutral)
            .ToDictionary(choice => choice.Name, choice => choice.State, StringComparer.OrdinalIgnoreCase);
        tagChoices.Clear();
        foreach (var group in tagGroups)
        {
            var heading = group.Name;
            foreach (var tag in group.Tags)
            {
                if (tagChoices.ContainsKey(tag)) continue;
                var choice = new TagChoice(tag, heading) { State = previous.GetValueOrDefault(tag) };
                tagChoices.Add(tag, choice);
                heading = "";
            }
        }
        ShowTagChoices();
    }

    void ShowTagChoices()
    {
        TagChoices.ItemsSource = FilterChoices.ToList();
        UpdateDlcAvailability();
        UpdateTagsButton();
        if (TagChoices.Items.Count > 0) TagsFeedback.Text = "";
    }

    void UpdateTagsButton()
    {
        var count = FilterChoices.Count(choice => choice.State != TagState.Neutral && choice.CanFilter);
        TagsButton.Content = count == 0 ? AppLanguage.Text("Tags") : $"{AppLanguage.Text("Tags")} ({count:N0})";
        System.Windows.Automation.AutomationProperties.SetName(TagsButton, (string)TagsButton.Content);
    }

    async void OnTags(object sender, RoutedEventArgs e)
    {
        if (TagsButton.IsChecked != true || tagChoices.Count > 0 || learningTags) return;
        learningTags = true;
        TagsFeedback.Text = AppLanguage.Text("Reading Workshop collections…");
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        try
        {
            var first = await source.BrowseAsync("", 1, request.Token);
            RememberTags(first.TagGroups);
            RememberDlc(first.Dlc);
            if (TagChoices.Items.Count == 0) TagsFeedback.Text = AppLanguage.Text("Steam did not return collection tags.");
        }
        catch (Exception error) when (IsLookupError(error))
        {
            TagsFeedback.Text = AppLanguage.Text("Steam did not return collection tags.");
        }
        finally { learningTags = false; }
    }

    void OnTagPanelKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        TagsButton.IsChecked = false;
        TagsButton.Focus();
        e.Handled = true;
    }

    void OnTagChoice(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { DataContext: TagChoice { CanFilter: true } choice } button) return;
        var state = Equals(button.Tag, "require") ? TagState.Required : TagState.Excluded;
        choice.State = choice.State == state ? TagState.Neutral : state;
        QueueTagRefresh();
    }

    void OnClearTags(object sender, RoutedEventArgs e)
    {
        foreach (var choice in FilterChoices) choice.State = TagState.Neutral;
        QueueTagRefresh();
    }

    async void QueueTagRefresh()
    {
        UpdateTagsButton();
        if (directCollectionId is not null) return;
        pendingTagRefresh?.Cancel();
        using var debounce = new CancellationTokenSource();
        pendingTagRefresh = debounce;
        try
        {
            await Task.Delay(350, debounce.Token);
            await FindAsync();
        }
        catch (OperationCanceledException) { }
        finally { if (pendingTagRefresh == debounce) pendingTagRefresh = null; }
    }
}

using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Media;
using Flotilla.Mods;
using Flotilla.Steam;
using Flotilla.Text;

namespace Flotilla.UI;

public enum TileState { Available, Queued, Installing, Installed, Outdated, Subscribed, Failed }

public sealed record Fact(string Label, string Value);

public sealed class ModTile : Observable
{
    static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    static readonly SteamProfiles Profiles = new(Web.Client);

    readonly LazyImage thumbnail;
    readonly LazyImage preview;
    readonly LazyImage blur;
    string? summary;
    string? author;
    bool lookingUp;
    bool attemptedCreators;
    string? creatorLookupStatus;
    IReadOnlyList<WorkshopCreator>? creators;
    bool favourite;

    public ModTile(WorkshopItem item)
    {
        Item = item;
        thumbnail = new LazyImage(Images.Sized(item.PreviewUrl, 512), 480, () => Raise(nameof(Thumbnail)));
        preview = new LazyImage(item.PreviewUrl, 900, () => Raise(nameof(Preview)));
        blur = new LazyImage(Images.Sized(item.PreviewUrl, 512), 40, () => Raise(nameof(Blur)));
    }

    public WorkshopItem Item { get; private set; }
    public ulong Id => Item.Id;
    public string Title => Item.Title;
    static CultureInfo DisplayCulture => CultureInfo.GetCultureInfo(AppLanguage.Current.Code);
    public string Subscribers => Item.Subscribers.ToString("N0", DisplayCulture);
    public string SubscribersLong => Item.Subscribers == 1 ? AppLanguage.Text("1 subscriber")
        : string.Format(DisplayCulture, AppLanguage.Text("{0:N0} subscribers"), Item.Subscribers);
    public string Updated => string.Format(AppLanguage.Text("Updated {0}"), Ago(Item.Updated));
    public string Size => FormatSize(Item.Size);
    public string? Tag => Item.Tags.FirstOrDefault();
    public IReadOnlyList<string> Tags => Item.Tags;
    public ImageSource? Thumbnail => thumbnail.Value;
    public ImageSource? Preview => preview.Value;
    public ImageSource? Blur => blur.Value;

    public string CardTitle => GameLog.SplitTitle(Title).Title;
    public string? MadeFor => GameLog.SplitTitle(Title).Version;
    public bool MadeForOther => MadeFor is { } made && game is { } have && !GameLog.Supports([made], have);
    public string? MadeForTip => MadeFor is not { } made ? null
        : game is null ? string.Format(AppLanguage.Text("Made for UBOAT {0}."), made)
        : MadeForOther ? string.Format(AppLanguage.Text("Made for UBOAT {0}. You have {1}, so it may not work."), made, game)
        : string.Format(AppLanguage.Text("Made for UBOAT {0}, the version you have."), made);

    internal void RefreshLanguage()
    {
        Raise(nameof(MadeForTip));
        Raise(nameof(VoteSummary));
        Raise(nameof(UpdateNote));
        Raise(nameof(Updated));
        Raise(nameof(Subscribers));
        Raise(nameof(SubscribersLong));
        Raise(nameof(Action));
        Raise(nameof(Facts));
    }

    string? game;

    public void ShowGame(string? version)
    {
        if (game == version) return;
        game = version;
        Raise(nameof(MadeForOther));
        Raise(nameof(MadeForTip));
    }

    public string Summary => summary ??= Shorten(Spaces.Replace(BBCode.Parse(Item.Description).Prose, " ").Trim(), 190);

    public static event Action<ModTile>? FavouriteChanged;

    public bool IsFavourite
    {
        get => favourite;
        set
        {
            if (!Set(ref favourite, value)) return;
            FavouriteChanged?.Invoke(this);
        }
    }

    public void LoadFavourite(bool value) => Set(ref favourite, value, nameof(IsFavourite));

    public VoteCount? Votes { get; private set; }
    public bool? MyVote { get; private set; }
    public bool HasVotes => Votes is { Total: >= 3 };
    public string VoteBadge => Votes is { } v ? $"{v.Percent}%" : "";
    public bool VotesMostlyBroken => Votes is { Total: >= 3, Percent: < 60 };
    public string VoteSummary => Votes switch
    {
        null or { Total: 0 } => AppLanguage.Text("No one has said yet. Be the first."),
        { Total: 1 } v => AppLanguage.Text(v.Works == 1 ? "1 sailor says it works." : "1 sailor says it's broken."),
        var v => string.Format(AppLanguage.Text("{0} of {1} sailors say it works ({2}%)."), v.Works, v.Total, v.Percent),
    };
    public bool VotedWorks => MyVote == true;
    public bool VotedBroken => MyVote == false;

    public void ShowVotes(VoteCount? votes, bool? mine)
    {
        Votes = votes;
        MyVote = mine;
        foreach (var name in new[] { nameof(Votes), nameof(MyVote), nameof(HasVotes), nameof(VoteBadge), nameof(VotesMostlyBroken), nameof(VoteSummary), nameof(VotedWorks), nameof(VotedBroken) })
            Raise(name);
    }

    public bool HasAuthor => Item.Creator != 0;

    public IReadOnlyList<WorkshopCreator> Creators
    {
        get
        {
            if (!attemptedCreators && !lookingUp && creators is null && HasAuthor) _ = LoadCreatorsAsync();
            return creators ?? (HasAuthor ? [new WorkshopCreator(Item.Creator, author ?? "this author")] : []);
        }
    }

    public bool HasCreator(ulong id) => Item.Creator == id || creators?.Any(c => c.Id == id) == true;

    public void ShowCreators(IEnumerable<WorkshopCreator> people)
    {
        creators = people.DistinctBy(c => c.Id).Select((c, i) => c with { Separator = i == 0 ? "" : ", " }).ToList();
        author = string.Join(", ", creators.Select(c => c.Name));
        Raise(nameof(Creators)); Raise(nameof(Author));
    }

    public string Author
    {
        get
        {
            if (author is null && !attemptedCreators && !lookingUp && HasAuthor) _ = LoadCreatorsAsync();
            return author ?? "this author";
        }
    }

    public string? CreatorLookupStatus => creatorLookupStatus;
    public bool CanRefreshCreators => !lookingUp;

    public async Task LoadCreatorsAsync(bool fresh = false)
    {
        if (lookingUp || !HasAuthor || (!fresh && creators is { Count: > 1 })) return;
        attemptedCreators = true;
        lookingUp = true;
        creatorLookupStatus = "Checking Steam's creator list…";
        Raise(nameof(CreatorLookupStatus)); Raise(nameof(CanRefreshCreators));
        try
        {
            var people = await WorkshopCreators.Shared.GetAsync(Id, fresh);
            if (people is { Count: > 0 }) ShowCreators(people);
            else if (author is null) author = await Profiles.NameAsync(Item.Creator);
            creatorLookupStatus = WorkshopCreators.Shared.Error(Id);
        }
        finally
        {
            lookingUp = false;
            Raise(nameof(CreatorLookupStatus)); Raise(nameof(CanRefreshCreators));
            Raise(nameof(Author)); Raise(nameof(Creators));
        }
    }

    public TileState State { get; private set; }
    public double Progress { get; private set; }
    public string? Error { get; private set; }

    public bool CanInstall => State is TileState.Available or TileState.Installed or TileState.Outdated or TileState.Failed;
    public bool IsInstalling => State is TileState.Queued or TileState.Installing;
    public bool ShowsUpdate => State is TileState.Outdated || IsInstalling;
    public string? UpdateNote => State == TileState.Outdated
        ? string.Format(AppLanguage.Text("A newer version came out {0}."), Ago(Item.Updated)) : null;

    public string Action => State switch
    {
        TileState.Queued => "Waiting to install",
        TileState.Installing => Progress > 0
            ? string.Format(DisplayCulture, AppLanguage.Text("Installing {0:0}%"), Progress * 100)
            : "Installing",
        TileState.Installed => "Reinstall",
        TileState.Outdated => "Update",
        TileState.Subscribed => AppLanguage.Text("Installed through Steam"),
        TileState.Failed => "Try again",
        _ => "Install",
    };

    public string? Badge => State switch
    {
        TileState.Installed or TileState.Subscribed => "Installed",
        TileState.Outdated => "Update",
        TileState.Queued => "Queued",
        TileState.Installing => Progress > 0 ? $"{Progress * 100:0}%" : "Installing",
        TileState.Failed => "Failed",
        _ => null,
    };

    public IReadOnlyList<Fact> Facts =>
    [
        new("Size", Size),
        new("Updated", Item.Updated.ToLocalTime().ToString("d", DisplayCulture)),
        new("Published", Item.Created.ToLocalTime().ToString("d", DisplayCulture)),
        new("Subscribers", Subscribers),
        new("Workshop ID", Id.ToString()),
    ];

    public bool Matches(string query) =>
        query.Length == 0
        || Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || Item.Tags.Any(tag => tag.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || AppLanguage.Text(tag).Contains(query, StringComparison.CurrentCultureIgnoreCase));

    public void Refresh(WorkshopItem item)
    {
        Item = item;
        summary = null;
        if (author is null) lookingUp = false;
        Raise(string.Empty);
    }

    public void Queue() => Become(TileState.Queued);

    public void Downloading(double progress)
    {
        Progress = progress;
        Become(TileState.Installing);
    }

    public void Finish() => Become(TileState.Installed);

    public void Fail(string reason)
    {
        Error = $"Couldn't install: {reason.TrimEnd('.')}.";
        Become(TileState.Failed);
    }

    public void Settle(bool subscribed, bool installed, bool outdated)
    {
        if (IsInstalling) return;

        if (subscribed) Become(TileState.Subscribed);
        else if (installed) Become(outdated ? TileState.Outdated : TileState.Installed);
        else if (State != TileState.Failed) Become(TileState.Available);
    }

    void Become(TileState state)
    {
        if (state == State && state is not (TileState.Installing or TileState.Failed)) return;

        if (state != TileState.Installing) Progress = 0;
        if (state != TileState.Failed) Error = null;
        State = state;
        Raise(string.Empty);
    }

    static string Shorten(string text, int length)
    {
        if (text.Length <= length) return text;
        var cut = text.LastIndexOf(' ', length);
        return text[..(cut > length / 2 ? cut : length)].TrimEnd(',', '.', ';', ':', '-') + "…";
    }

    static string Ago(DateTime utc)
    {
        var days = (int)(DateTime.UtcNow - utc).TotalDays;
        return days switch
        {
            < 1 => AppLanguage.Text("today"),
            1 => AppLanguage.Text("yesterday"),
            < 7 => string.Format(AppLanguage.Text("{0} days ago"), days),
            < 14 => AppLanguage.Text("last week"),
            < 31 => string.Format(AppLanguage.Text("{0} weeks ago"), days / 7),
            < 62 => AppLanguage.Text("last month"),
            < 365 => string.Format(AppLanguage.Text("{0} months ago"), days / 30),
            _ => utc.ToLocalTime().ToString("MMM yyyy", CultureInfo.GetCultureInfo(AppLanguage.Current.Code)),
        };
    }

    static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.0} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.00} GB",
    };
}

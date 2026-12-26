using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Flotilla.Mods;
using Flotilla.Steam;
using Flotilla.UI;

namespace Flotilla.Views;

public partial class CollectionsView : UserControl
{
    sealed record CollectionMod(int Position, string Name, string Key, ulong? WorkshopId, bool IsInstalled)
    {
        public string Availability => AppLanguage.Text(IsInstalled ? "Installed" : "Missing on this PC");
        public bool CanInstall => !IsInstalled && WorkshopId is > 0;
    }

    sealed class BrowseRow(WorkshopCollectionCard card) : Observable
    {
        public ulong Id => card.Id;
        public string Title => card.Title;
        public string OwnerName => card.OwnerName;
        public ulong OwnerId => card.OwnerId;
        public string Description => card.Description;
        public IReadOnlyList<ulong>? MemberIds { get; set; }
        public bool IsTracked { get; set => Set(ref field, value); }
        public bool IsComplete { get; set => Set(ref field, value); }
        public string SubscriptionCount { get; set => Set(ref field, value); } = "";

        public void UpdateSubscriptionStatus(IReadOnlySet<ulong> tracked, IReadOnlySet<ulong>? subscribed)
        {
            IsTracked = tracked.Contains(Id);
            IsComplete = CollectionMembership.AllSubscribed(MemberIds, subscribed);
            SubscriptionCount = CollectionMembership.Describe(MemberIds, subscribed);
        }
    }

    readonly WorkshopCollections source = new(Web.Client);
    readonly SteamProfiles profiles = new(Web.Client);
    CancellationTokenSource? browsing;
    CancellationTokenSource? opening;
    WorkshopCollectionPage? page;
    (WorkshopCollectionPage Page, List<BrowseRow> Rows)? defaultFirstPage;
    bool searchHadText;
    IReadOnlyList<BrowseRow> browseRows = [];
    ICollectionView? browseView;
    WorkshopCollection? current;
    ulong? directCollectionId;
    WorkshopCollectionCard? personalPreview;
    CollectionOwner? owner;
    readonly Dictionary<ulong, CollectionOwner> curators = [];
    IReadOnlyList<string> tags = [];
    DateTimeOffset retryAfter;
    bool changingCollection;
    string search = "";
    Library Library => (Library)DataContext;

    public event Action<WorkshopCollection>? SaveProfileRequested;
    public event Action<WorkshopCollection>? ShareRequested;
    public event Action<ModTile>? ModOpened;
    public event Action<ulong>? ShowInstalledRequested;

    public CollectionsView()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshLanguage();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) TagsButton.IsChecked = false;
        };
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is Library old)
            {
                old.InstalledRenumbered -= UpdateAvailability;
                old.PropertyChanged -= OnLibraryChanged;
            }
            if (e.NewValue is Library library)
            {
                library.InstalledRenumbered += UpdateAvailability;
                library.PropertyChanged += OnLibraryChanged;
            }
        };
    }

    public Task LoadBrowseAsync() => page is null && browsing is null && directCollectionId is null ? BrowseAsync(1) : Task.CompletedTask;
    public async Task RefreshAsync()
    {
        var selection = current;
        var personal = personalPreview;
        var steamCollections = Library.RefreshSteamCollectionsAsync();
        var direct = directCollectionId;
        var previousPage = page?.Page ?? 1;
        var rebuildExpanded = expandedPages is not null;
        expandedPages = null;
        var refreshed = direct is { } id
            ? await OpenDirectCollectionAsync(id)
            : await BrowseAsync(previousPage, rebuildExpanded);
        await steamCollections;
        if (direct is null && refreshed && selection is not null && current?.Id == selection.Id)
            refreshed = await PreviewAsync(selection.Id, personal: personal);
        if (refreshed && browseView?.IsEmpty != true) Feedback.Text = AppLanguage.Text("Collections refreshed.");
    }
    public void FocusSearch() => BrowseQuery.Focus();
    void UpdateAvailability()
    {
        if (IsVisible || Library.SavedCollections.Count > 0) Library.RefreshCollectionSubscriptions();
        if (IsVisible) Render();
    }

    void OnLibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Library.CollectionSubscriptions))
        {
            UpdateBadges();
            UpdatePreviewSubscriptions();
        }
        else if (e.PropertyName == nameof(Library.SavedCollectionsInDisplayOrder))
        {
            UpdateBadges();
            UpdatePreviewSubscriptions();
        }
    }

    void UpdateBadges()
    {
        var subscribed = Library.CollectionSubscriptions;
        var tracked = Library.SavedCollections.Select(collection => collection.Id).ToHashSet();
        foreach (var row in browseRows) row.UpdateSubscriptionStatus(tracked, subscribed);
        ApplySubscriptionFilter();
    }

    void ApplySubscriptionFilter()
    {
        browseView?.Refresh();
        if (browseView?.IsEmpty == true && browseRows.Count > 0)
            Feedback.Text = AppLanguage.Text("All collections on this page were added to Flotilla.");
        else if (Feedback.Text == AppLanguage.Text("All collections on this page were added to Flotilla."))
            Feedback.Text = "";
    }

    public async Task<WorkshopCollection?> OpenSteamCollectionAsync(WorkshopCollectionCard card)
    {
        if (directCollectionId is not null) BrowseQuery.Clear();
        Results.UnselectAll();
        return await PreviewAsync(card.Id, ownerName: card.OwnerName, personal: card) ? current : null;
    }

    public void ShowSaved(WorkshopCollection saved)
    {
        if (directCollectionId is not null) BrowseQuery.Clear();
        opening?.Cancel();
        opening = null;
        Results.UnselectAll();
        Feedback.Text = "";
        Show(saved);
    }

    public async Task UpdateSavedAsync(WorkshopCollection saved)
    {
        ShowSaved(saved);
        await PreviewAsync(saved.Id, updateSaved: true);
    }

    public void RemoveSaved(WorkshopCollection saved)
    {
        if (changingCollection || Library.Busy) return;
        if (MessageBox.Show(Window.GetWindow(this), AppLanguage.Text("Remove this collection from the sidebar? Its mods will stay subscribed."),
                AppLanguage.Text("Remove collection"), MessageBoxButton.OKCancel, MessageBoxImage.Question,
                MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        try
        {
            Library.ForgetCollection(saved);
            ShowCollectionFeedback(AppLanguage.Text("Collection removed from the sidebar."));
        }
        catch (Exception error) when (IsCollectionActionError(error)) { ShowCollectionFeedback(error.Message, warning: true); }
    }

    public async Task RemoveWithReviewAsync(WorkshopCollection collection)
    {
        if (changingCollection || Library.Busy) return;
        changingCollection = true;
        try
        {
            ShowCollectionFeedback(AppLanguage.Text("Checking collection subscriptions…"));
            var rows = await Library.ReviewCollectionRemovalAsync(collection);
            var review = new CollectionRemovalWindow(collection.Title, rows) { Owner = Window.GetWindow(this) };
            if (review.ShowDialog() != true) return;
            var report = await Library.RemoveCollectionModsAsync(collection, review.SelectedMods);
            ShowCollectionFeedback(report, warning: Library.SavedCollections.Any(saved => saved.Id == collection.Id));
        }
        catch (Exception error) when (IsCollectionActionError(error)) { ShowCollectionFeedback(error.Message, warning: true); }
        finally
        {
            changingCollection = false;
            Render();
        }
    }

    void ShowCollectionFeedback(string message, bool warning = false)
    {
        Render();
        Feedback.Text = message;
        if (warning) Library.Status.Warn(message);
        else Library.Status.Say(message);
    }

    public void RefreshLanguage()
    {
        BrowseQuery.Tag = AppLanguage.Text(ByOwner.IsChecked == true ? "Known curator or Steam profile link" : "Search collections by name, tag, or Steam profile link");
        foreach (var choice in FilterChoices) choice.RefreshLanguage();
        UpdateTagsButton();
        if (DataContext is Library) UpdateBadges();
        if (IsLoaded) Render();
    }

    async Task<bool> BrowseAsync(int number, bool rebuildExpanded = false)
    {
        if (IsThrottled()) return false;
        browsing?.Cancel();
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        browsing = request;
        UpdateDlcAvailability();
        UpdateTagsButton();
        var included = RequiredTags;
        var excluded = ExcludedTags;
        var requiredDlc = RequiredDlc;
        var excludedDlc = ExcludedDlc;
        var isDefaultFirstPage = number == 1 && owner is null && search.Length == 0 &&
            included.Count == 0 && excluded.Count == 0 && requiredDlc.Count == 0 && excludedDlc.Count == 0;
        Feedback.Text = AppLanguage.Text("Reading Workshop collections…");
        PreviousPage.IsEnabled = NextPage.IsEnabled = false;
        try
        {
            WorkshopCollectionPage result;
            if (expandedPages is { } cached)
            {
                result = cached[Math.Clamp(number, 1, cached.Count) - 1];
            }
            else if (owner is { } selected)
            {
                result = await source.BrowseOwnerAsync(selected, number, request.Token, included, excluded);
            }
            else
            {
                var keyword = search;
                result = await source.BrowseAsync(keyword, rebuildExpanded ? 1 : number, request.Token, included, excluded, requiredDlc, excludedDlc);
                if (browsing != request) return false;
                RememberTags(result.TagGroups);
                RememberDlc(result.Dlc);
                var exactTag = tags.Count == 0 && (number == 1 || rebuildExpanded)
                    ? MatchTagLabel(keyword, tagChoices.Keys)
                    : null;
                if (exactTag is not null && !excluded.Contains(exactTag, StringComparer.OrdinalIgnoreCase) &&
                    !included.Contains(exactTag, StringComparer.OrdinalIgnoreCase))
                {
                    using var expansion = CancellationTokenSource.CreateLinkedTokenSource(request.Token);
                    expansion.CancelAfter(TimeSpan.FromSeconds(12));
                    try
                    {
                        var combined = await source.ExpandSearchAsync(keyword, result, exactTag, included, excluded, expansion.Token, requiredDlc, excludedDlc);
                        if (browsing != request) return false;
                        expandedPages = combined;
                        result = combined[Math.Clamp(number, 1, combined.Count) - 1];
                    }
                    catch (Exception error) when (IsLookupError(error) && !request.IsCancellationRequested)
                    {
                        // Keep Steam's keyword results available if its extra tag lookup fails.
                    }
                }
            }
            if (browsing != request) return false;
            var rows = result.Items.Select(item => new BrowseRow(item)).ToList();
            if (isDefaultFirstPage) defaultFirstPage = (result, rows);
            ShowBrowsePage(result, rows);
            await CheckMembershipAsync(rows, request.Token);
            return browsing == request;
        }
        catch (Exception error) when (IsLookupError(error))
        {
            if (browsing == request)
                ReportLookupError(error);
            return false;
        }
        finally
        {
            if (browsing == request)
            {
                browsing = null;
                UpdatePageButtons();
            }
        }
    }

    void ShowBrowsePage(WorkshopCollectionPage result, List<BrowseRow> rows)
    {
        page = result;
        foreach (var row in rows) RememberCurator(row.OwnerId, row.OwnerName);
        browseRows = rows;
        browseView = CreateBrowseView(rows);
        Results.ItemsSource = browseView;
        PageNumber.Text = $"{result.Page:N0} / {result.TotalPages:N0}";
        Feedback.Text = result.Items.Count == 0 ? AppLanguage.Text("No collections found.") : "";
        Library.RefreshCollectionSubscriptions();
        UpdateBadges();
    }

    void UpdatePageButtons()
    {
        PreviousPage.IsEnabled = page is { Page: > 1 };
        NextPage.IsEnabled = page is not null && page.Page < page.TotalPages;
    }

    ListCollectionView CreateBrowseView(System.Collections.IList rows)
    {
        var view = new ListCollectionView(rows);
        view.Filter = item => directCollectionId is not null || HideSubscribed.IsChecked != true ||
            item is BrowseRow { IsTracked: false };
        return view;
    }

    async Task CheckMembershipAsync(IReadOnlyList<BrowseRow> rows, CancellationToken cancel)
    {
        if (rows.Count == 0) return;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            var membership = await source.ReadMembershipAsync(rows.Select(row => row.Id), deadline.Token);
            if (deadline.IsCancellationRequested) return;
            foreach (var row in rows) row.MemberIds = membership.GetValueOrDefault(row.Id);
            UpdateBadges();
        }
        catch (Exception error) when (IsLookupError(error))
        {
            // A failed membership check leaves the badge off without hiding the browse results.
        }
    }

    async Task<bool> PreviewAsync(ulong id, bool updateSaved = false, string? ownerName = null,
        WorkshopCollectionCard? personal = null)
    {
        if (IsThrottled()) return false;
        opening?.Cancel();
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        opening = request;
        Actions.IsEnabled = false;
        Feedback.Text = AppLanguage.Text("Reading the collection…");
        try
        {
            var collection = personal?.RequiresSteamAccount == true
                ? null
                : await source.ReadAsync(id, request.Token);
            if (collection is null && personal is { OwnerId: > 0 })
                collection = await SteamDirectImport.ReadOwnedCollectionAsync(id, personal.OwnerId);
            if (opening != request) return false;
            if (collection is null)
            {
                Feedback.Text = AppLanguage.Text(personal is null
                    ? "This link does not open a public UBOAT Workshop collection."
                    : "Steam did not return this collection’s mod list. Open it in Steam to view it.");
                return false;
            }
            else
            {
                ownerName ??= current is { } previous && previous.Id == id ? previous.OwnerName : null;
                if (!string.IsNullOrWhiteSpace(ownerName)) collection = collection with { OwnerName = ownerName };
                Show(collection, personal);
                Feedback.Text = "";
                if (updateSaved)
                {
                    try
                    {
                        Library.UpdateCollectionSnapshot(collection);
                        ShowCollectionFeedback(AppLanguage.Text("Collection saved."));
                    }
                    catch (Exception error) when (IsCollectionActionError(error))
                    { ShowCollectionFeedback(error.Message, warning: true); }
                }
                return true;
            }
        }
        catch (Exception error) when (IsLookupError(error))
        {
            if (opening == request)
                ReportLookupError(error);
            return false;
        }
        finally
        {
            if (opening == request)
            {
                opening = null;
                Actions.IsEnabled = true;
            }
        }
    }

    static bool IsLookupError(Exception error) =>
        error is HttpRequestException or IOException or InvalidDataException or JsonException or OperationCanceledException;

    bool IsThrottled()
    {
        var seconds = Math.Ceiling((retryAfter - DateTimeOffset.UtcNow).TotalSeconds);
        if (seconds <= 0) return false;
        Feedback.Text = string.Format(AppLanguage.Text("Steam is limiting requests. Try again in about {0:N0} seconds."), seconds);
        return true;
    }

    void ReportLookupError(Exception error)
    {
        if (error is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests })
        {
            retryAfter = DateTimeOffset.UtcNow.AddSeconds(30);
            IsThrottled();
        }
        else Feedback.Text = string.Format(AppLanguage.Text("Could not refresh the page: {0}"), error.Message);
    }

    void RememberCurator(ulong id, string? name)
    {
        if (id > 0 && !string.IsNullOrWhiteSpace(name))
            curators[id] = new("profiles/" + id.ToString(CultureInfo.InvariantCulture), name);
    }

    void Show(WorkshopCollection collection, WorkshopCollectionCard? personal = null)
    {
        personalPreview = personal;
        current = collection;
        RememberCurator(collection.OwnerId, collection.OwnerName);
        Actions.IsEnabled = true;
        Render();
        if (collection.OwnerId == 0 || string.IsNullOrEmpty(collection.OwnerName)) _ = LoadCuratorAsync(collection);
    }

    async Task LoadCuratorAsync(WorkshopCollection collection)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        try
        {
            var id = collection.OwnerId > 0 ? collection.OwnerId : await source.ReadOwnerIdAsync(collection.Id, deadline.Token);
            if (id == 0 || !ReferenceEquals(current, collection)) return;
            var name = await profiles.NameAsync(id).WaitAsync(deadline.Token);
            if (!ReferenceEquals(current, collection)) return;
            current = collection with { OwnerId = id, OwnerName = name ?? "" };
            RememberCurator(id, name);
            Render();
        }
        catch (Exception error) when (IsLookupError(error)) { }
    }

    void Render()
    {
        if (current is not { } collection)
        {
            CollectionName.Text = AppLanguage.Text("Select a collection to preview it");
            return;
        }
        CollectionName.Text = collection.Title;
        CollectionCurator.Visibility = collection.OwnerId > 0 ? Visibility.Visible : Visibility.Collapsed;
        var curator = string.IsNullOrWhiteSpace(collection.OwnerName)
            ? collection.OwnerId.ToString(System.Globalization.CultureInfo.InvariantCulture) : collection.OwnerName;
        CollectionCurator.Content = string.Format(AppLanguage.Text("Curated by {0}"), curator);
        var description = Flotilla.Text.BBCode.Parse(collection.Description ?? "").Prose.Trim();
        CollectionDescription.Text = description.Replace('\n', ' ');
        CollectionDescription.ToolTip = description.Length > 500 ? description[..497] + "…" : description;
        CollectionDescription.Visibility = description.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var installed = Library.Installed
            .Where(mod => mod.Source != ModSource.Missing && mod.Folder.WorkshopId is > 0)
            .Select(mod => mod.Folder.WorkshopId!.Value).ToHashSet();
        var rows = collection.Mods.Select((mod, index) =>
        {
            var found = mod.WorkshopId is { } id && installed.Contains(id);
            return new CollectionMod(index + 1, mod.Name, mod.Key, mod.WorkshopId, found);
        }).ToList();
        var present = rows.Count(row => row.IsInstalled);
        CollectionSummary.Text = $"{AppLanguage.Text("Installed")} {present:N0}  ·  {AppLanguage.Text("Missing on this PC")} {rows.Count - present:N0}";
        UpdatePreviewSubscriptions();
        Mods.ItemsSource = rows;
        Actions.Visibility = Visibility.Visible;
        SaveProfileButton.IsEnabled = rows.Count > 0;
        ShareButton.IsEnabled = rows.Count > 0 && Sailors.Enabled;
        var saved = Library.SavedCollections.FirstOrDefault(item => item.Id == collection.Id);
        var subscribed = CollectionMembership.AllSubscribed(collection.Mods.Select(mod => mod.WorkshopId ?? 0).ToList(),
            Library.CollectionSubscriptions);
        SaveCollectionButton.Content = AppLanguage.Text(saved is null ? "Subscribe to collection" : "Subscribe to missing mods");
        SaveCollectionButton.Visibility = personalPreview is not null || saved is not null && subscribed
            ? Visibility.Collapsed : Visibility.Visible;
        SaveCollectionButton.IsEnabled = rows.Count > 0 && !changingCollection;
        ReviewRemovalButton.Visibility = RemoveCollectionButton.Visibility = personalPreview is not null || saved is null
            ? Visibility.Collapsed : Visibility.Visible;
    }

    void UpdatePreviewSubscriptions()
    {
        var subscribed = Library.CollectionSubscriptions;
        var members = current?.Mods.Select(mod => mod.WorkshopId ?? 0).ToList();
        var text = CollectionMembership.Describe(members, subscribed);
        CollectionSubscriptionCount.Text = text;
        CollectionSubscriptionCount.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    async Task<bool> OpenDirectCollectionAsync(ulong id)
    {
        var changed = directCollectionId != id;
        directCollectionId = id;
        browsing?.Cancel();
        browsing = null;
        expandedPages = null;
        OwnerChoices.ItemsSource = null;
        OwnerChoices.Visibility = Visibility.Collapsed;
        if (changed)
        {
            if (current is not null) ClearPreview();
            page = null;
            browseRows = [];
            browseView = null;
            Results.ItemsSource = null;
        }
        PageNumber.Text = "";
        PreviousPage.IsEnabled = NextPage.IsEnabled = false;
        if (!await PreviewAsync(id) || directCollectionId != id || current is not { } collection) return false;

        var card = new WorkshopCollectionCard(id, collection.Title, collection.Description, collection.Mods.Count,
            collection.OwnerName, collection.OwnerId);
        var row = new BrowseRow(card)
        {
            MemberIds = collection.Mods.Select(mod => mod.WorkshopId ?? 0).ToList()
        };
        ShowBrowsePage(new WorkshopCollectionPage([card], 1, 1), [row]);
        PageNumber.Text = "";
        UpdatePageButtons();
        return true;
    }

    void ClearPreview()
    {
        opening?.Cancel();
        opening = null;
        current = null;
        personalPreview = null;
        CollectionCurator.Visibility = CollectionDescription.Visibility = CollectionSubscriptionCount.Visibility =
            Actions.Visibility = Visibility.Collapsed;
        CollectionSummary.Text = "";
        Mods.ItemsSource = null;
        Render();
    }

    void LeaveDirectCollection()
    {
        if (directCollectionId is not { } previous) return;
        directCollectionId = null;
        if (current is null || current.Id == previous) ClearPreview();
    }

    async Task FindAsync(bool restoreDefault = false)
    {
        var byOwner = ByOwner.IsChecked == true;
        var (query, filters, exactOwner, collectionId) = WorkshopCollections.ParseBrowseInput(BrowseQuery.Text, byOwner);
        if (collectionId is { } id)
        {
            await OpenDirectCollectionAsync(id);
            return;
        }

        LeaveDirectCollection();
        expandedPages = null;
        tags = ResolveTypedTags(filters);
        owner = exactOwner;
        OwnerChoices.ItemsSource = null;
        OwnerChoices.Visibility = Visibility.Collapsed;
        search = byOwner || owner is not null ? "" : query;
        UpdateDlcAvailability();
        UpdateTagsButton();
        if (restoreDefault && RequiredTags.Count == 0 && ExcludedTags.Count == 0 &&
            RequiredDlc.Count == 0 && ExcludedDlc.Count == 0 && defaultFirstPage is { } cached)
        {
            browsing?.Cancel();
            browsing = null;
            ShowBrowsePage(cached.Page, cached.Rows);
            UpdatePageButtons();
            return;
        }
        if (!byOwner || query.Length == 0 || owner is not null)
        {
            await BrowseAsync(1);
            return;
        }

        browsing?.Cancel();
        browsing = null;
        page = null;
        browseRows = [];
        browseView = null;
        PageNumber.Text = "";
        Results.ItemsSource = null;
        PreviousPage.IsEnabled = NextPage.IsEnabled = false;
        foreach (var saved in Library.SavedCollections) RememberCurator(saved.OwnerId, saved.OwnerName);
        var owners = WorkshopCollections.FindKnownOwners(query, curators.Values);
        switch (owners.Count)
        {
            case 0:
                Feedback.Text = AppLanguage.Text("No matching UBOAT curator. Paste their Steam profile link or SteamID.");
                break;
            case 1:
                owner = owners[0];
                await BrowseAsync(1);
                break;
            default:
                OwnerChoices.ItemsSource = owners;
                OwnerChoices.Visibility = Visibility.Visible;
                Feedback.Text = AppLanguage.Text("Choose a Steam owner");
                break;
        }
    }

    async void OnFind(object sender, RoutedEventArgs e) => await FindAsync();
    async void OnPrevious(object sender, RoutedEventArgs e) => await BrowseAsync((page?.Page ?? 2) - 1);
    async void OnNext(object sender, RoutedEventArgs e) => await BrowseAsync((page?.Page ?? 1) + 1);

    void OnClearSearch(object sender, RoutedEventArgs e)
    {
        BrowseQuery.Clear();
        BrowseQuery.Focus();
    }

    async void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox input) return;
        var hasText = !string.IsNullOrWhiteSpace(input.Text);
        var cleared = searchHadText && !hasText;
        searchHadText = hasText;
        if (cleared && IsLoaded && DataContext is Library)
            await FindAsync(restoreDefault: true);
    }

    async void OnOwnerMode(object sender, RoutedEventArgs e)
    {
        RefreshLanguage();
        if (ByOwner.IsChecked != true || BrowseQuery.Text.Trim().Length == 0) await FindAsync();
        else BrowseQuery.Focus();
    }

    void OnHideSubscribed(object sender, RoutedEventArgs e) => ApplySubscriptionFilter();

    async void OnOwnerChoice(object sender, SelectionChangedEventArgs e)
    {
        if (OwnerChoices.SelectedItem is not CollectionOwner selected) return;
        owner = selected;
        await BrowseAsync(1);
    }

    async void OnFindKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await FindAsync();
    }

    async void OnSelection(object sender, SelectionChangedEventArgs e)
    {
        if (Results.SelectedItem is BrowseRow card && (directCollectionId != card.Id || current?.Id != card.Id))
            await PreviewAsync(card.Id, ownerName: card.OwnerName);
    }

    async void OnCurator(object sender, RoutedEventArgs e)
    {
        if (current is not { OwnerId: > 0 } collection) return;
        var id = collection.OwnerId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var name = string.IsNullOrWhiteSpace(collection.OwnerName) ? id : collection.OwnerName;
        LeaveDirectCollection();
        expandedPages = null;
        ByOwner.IsChecked = true;
        BrowseQuery.Text = $"https://steamcommunity.com/profiles/{id}" +
            string.Concat(tags.Select(tag => $" tag:{tag}"));
        RefreshLanguage();
        OwnerChoices.ItemsSource = null;
        OwnerChoices.Visibility = Visibility.Collapsed;
        owner = new CollectionOwner("profiles/" + id, name);
        search = "";
        await BrowseAsync(1);
    }

    void OnWorkshop(object sender, RoutedEventArgs e)
    {
        if (current is { } collection) Shell.Open(WorkshopCollections.ItemPage(collection.Id));
    }

    void OnSaveProfile(object sender, RoutedEventArgs e)
    {
        if (current is { Mods.Count: > 0 } collection) SaveProfileRequested?.Invoke(collection);
    }

    void OnShare(object sender, RoutedEventArgs e)
    {
        if (current is { Mods.Count: > 0 } collection) ShareRequested?.Invoke(collection);
    }

    void OnModMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: CollectionMod row, ContextMenu: { } menu }) return;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            item.CommandParameter = row;
            item.IsEnabled = item.Tag is "install" ? row.CanInstall : row.WorkshopId is > 0;
            if (item.Tag is "installed")
                item.Visibility = row.IsInstalled && row.WorkshopId is > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    static CollectionMod? ModOf(object sender) => (sender as MenuItem)?.CommandParameter as CollectionMod;

    async void OnOpenMod(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender)?.WorkshopId is { } id) await OpenModAsync(id);
    }

    void OnShowInInstalled(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is { IsInstalled: true, WorkshopId: { } id }) ShowInstalledRequested?.Invoke(id);
    }

    async void OnModDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && sender is ListBoxItem { DataContext: CollectionMod { WorkshopId: { } id } })
            await OpenModAsync(id);
    }

    async Task OpenModAsync(ulong id)
    {
        if (await FindModAsync(id) is { } tile) ModOpened?.Invoke(tile);
    }

    async void OnInstallMod(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is { CanInstall: true, WorkshopId: { } id } && await FindModAsync(id) is { } tile)
            Library.Install(tile);
    }

    void OnModWorkshop(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender)?.WorkshopId is { } id) Shell.OpenInSteam(id);
    }

    async Task<ModTile?> FindModAsync(ulong id)
    {
        var tile = await Library.TileForAsync(id);
        if (tile is null) Feedback.Text = AppLanguage.Text("Steam did not provide details for this mod.");
        return tile;
    }

    async void OnSaveCollection(object sender, RoutedEventArgs e)
    {
        if (changingCollection || Library.Busy || current is not { } collection) return;
        if (MessageBox.Show(Window.GetWindow(this), AppLanguage.Text("Steam will subscribe to missing mods in this collection. Your active setup will stay as it is."),
                AppLanguage.Text("Subscribe to collection"), MessageBoxButton.OKCancel, MessageBoxImage.Question,
                MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        changingCollection = true;
        Render();
        ShowCollectionFeedback(AppLanguage.Text("Subscribing to collection mods…"));
        try
        {
            var report = await Library.SubscribeCollectionAsync(collection);
            ShowCollectionFeedback(report);
        }
        catch (Exception error) when (IsCollectionActionError(error)) { ShowCollectionFeedback(error.Message, warning: true); }
        finally
        {
            changingCollection = false;
            Render();
        }
    }

    void OnRemoveCollection(object sender, RoutedEventArgs e)
    {
        if (current is { } collection) RemoveSaved(collection);
    }

    async void OnReviewRemoval(object sender, RoutedEventArgs e)
    {
        if (current is { } collection) await RemoveWithReviewAsync(collection);
    }

    static bool IsCollectionActionError(Exception error) =>
        error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
            or System.ComponentModel.Win32Exception or HttpRequestException or OperationCanceledException;
}

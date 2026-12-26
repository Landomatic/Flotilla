using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Flotilla.Mods;
using Flotilla.UI;

namespace Flotilla;

public partial class MainWindow : Window
{
    sealed record TourStep(string Icon, string Title, string Body, string[] Tips, string Page = "browse");

    static readonly TourStep[] Tour =
    [
        new("IconSonar", "Welcome to Flotilla",
            "Flotilla finds, installs and organises your UBOAT mods. It also helps you copy profiles, match a friend's setup and keep downloads in the right place. Take a quick look around, or bring this tour back later with F1.",
            [
                "Switching mods or applying a profile saves the changes straight away. Play UBOAT starts the game; it isn't an Apply button.",
                "Close UBOAT and its launcher before changing mods. Flotilla reminds you if you forget.",
            ]),
        new("IconBrowse", "Find mods in Browse",
            "Browse helps you find mods on the UBOAT Workshop. Some unlisted mods won't appear here, but a shared list can still identify them.",
            [
                "Search by name or tag with Ctrl+F. Click × beside search to clear the text and keep your filters and sort order.",
                "Hover a mod and press the star to save it. The Favourites filter finds them again, and Hide installed shows only what you don't have.",
                "A percentage on a card shows the share of player reports saying it works on your UBOAT version. It's community feedback, not a guarantee.",
            ]),
        new("IconBox", "Every mod has a page",
            "Click a mod to open its page, then press Install. In Settings, choose whether Steam or Flotilla handles the download.",
            [
                "Needs these mods lists known requirements. When automatic requirement installs are on, Flotilla tries to install them and put them first. Click a credited creator's name to browse their work.",
                "Install Workshop mods as Steam subscriptions is on by default. Keep Steam open and signed in. Steam uses its Workshop library, even on another drive.",
                "Turn that setting off for new Flotilla local downloads. Switching either way doesn't convert mods already installed. Some mods still need an account that owns UBOAT or a DLC.",
            ]),
        new("IconInstalled", "Manage them in Installed",
            "Installed shows mods found in your configured Mods folder and Steam Workshop libraries. Mods without their files can also appear as missing.",
            [
                "The gold ring marks the selected state. Hidden disables a mod and hides it from the launcher. Off keeps it listed without loading. On makes it visible and loads it.",
                "Drag the dots even while filtered, or click a mod's number, enter a new position, and press Enter. Positions refer to the full load order.",
                "Double-click a mod to open its page. Right-click it for its folder, its Workshop page, settings and other available actions.",
                "The trash button asks before unsubscribing a Workshop mod. Steam removes its files. View on the Workshop opens its page.",
            ], Page: "installed"),
        new("IconGear", "Warnings, fixes and settings",
            "Flotilla keeps an eye on your mods so you don't have to.",
            [
                "A yellow note can flag a requirement, duplicate enabled copies, or a different game version. With UBOAT Expanded, Flotilla checks the base UBOAT release when it can verify it.",
                "With game-log checking on, a red note shows an error linked to that mod. It doesn't prove the mod caused every problem in your game.",
                "A gear appears when Flotilla finds settings it can read. It opens supported options as switches and boxes; not every mod setting can be edited here.",
            ], Page: "installed"),
        new("IconSearch", "Find just the mods you want",
            "Keep the full list, or use the toggle and Filters to narrow it down. These controls only change what you see.",
            [
                "Hide switched-off mods shows the mods that are on. Filters lets you choose All, On, Off or Hidden, then Local files, Workshop or Missing files. Off means the middle position, not Hidden.",
                "Filters also names the active profile. Clear profile filter removes just that filter. Show all mods clears every filter.",
                "Search checks every installed mod by name or ID, pausing your filters. Click × beside search to resume your filters.",
            ], Page: "installed"),
        new("IconLayers", "Save setups as profiles",
            "A profile remembers which mods are on and their order, so you can keep one setup for a full overhaul and another for a lighter game.",
            [
                "Turn on the mods you want, then press + next to Profiles in the sidebar.",
                "Click a profile to preview its mod list. Nothing changes until you press Switch to this profile. Switching saves straight away and tries to install any missing mods.",
                "Right-click a profile and choose View Profile to see its load order and missing mods. Filter by these mods narrows Installed without switching profiles.",
                "Save your setup before joining a friend, then switch back afterward. The profile's mods turn on and become visible in order; the others turn off and stay installed. Profiles save the enabled list, not a full Hidden/Off snapshot.",
                "A profile saves the enabled list, not a copy of every mod's files. Right-click it to share, update, rename, reorder or delete it.",
            ], Page: "installed"),
        new("IconInstalled", "Hide without uninstalling",
            "Hidden keeps the mod's files and Steam subscription. It stays in Flotilla so you can find it with the Hidden filter and choose Off or On to bring it back.",
            [
                "Steam mods use a separate launcher-visibility flag. Running Steam may need restarting to refresh its cached list; Play UBOAT handles that refresh before launch.",
                "Local mods move to a holding folder outside Mods. Off or On restores the original folder. If that path is occupied, both copies are kept and Flotilla reports the conflict.",
                "More > Open hidden local mods folder opens the holding area. Disable all leaves Hidden mods hidden; turning all mods on brings them back. No hidden or switched-off inventory is added to a current-setup share code.",
            ], Page: "installed"),
        new("IconExport", "Play together",
            "Co-op works best when everyone has exactly the same mods. Flotilla turns your setup into one short code.",
            [
                "Press Share on Installed. You get a code like FLT-8K2QR7, and a link is copied for you to paste into Discord.",
                "A code uploads the shared mod list to Flotilla's existing sharing service. Sharing your current setup includes enabled mods, not your whole disabled library.",
                "Codes don't include mod files. Friends need their own copies of manually installed local mods; your backups and edits aren't sent to them.",
                "Friends press Use a code to compare and match the list. Steam subscriptions use Steam's version; an exact older version may not be available. Settings inside newer codes aren't applied here.",
                "To share a mod list as a file, choose More > Export enabled mods to a file.",
            ], Page: "installed"),
        new("IconDownload", "If an import needs another try",
            "Unresolved Workshop items are listed together, with their names, saved positions and reasons. The requested entries stay saved for later.",
            [
                "Open Workshop checks the item's page. If you can subscribe there, let Steam finish downloading it, then retry matching the setup.",
                "An unavailable page doesn't prove a mod was deleted. Unlisted mods can work when Steam allows access; Flotilla can't bypass private or unavailable items.",
                "Installed > More > Review unresolved imported mods brings the list back. A failed Steam import doesn't silently become a local download.",
            ], Page: "installed"),
        new("IconBox", "Switch local Workshop downloads to Steam",
            "Already have Workshop mods downloaded locally by Flotilla? More > Repair active Workshop installs helps you use Steam copies instead.",
            [
                "The repair gets and checks the Workshop copies first. It switches the active list only when all are ready, keeping the same order and saving a list backup.",
                "If a download or check fails, the repair doesn't switch your active list. You can retry. Steam supplies its current versions.",
                "The old local files are kept, so repair doesn't free disk space. Manually installed mods are left alone.",
            ], Page: "installed"),
        new("IconInstalled", "Hide, disable, enable or clear downloads",
            "Installed > More has Hide all mods, Disable all mods, Turn on all mods and Delete all managed mods. Search and filters don't limit these actions.",
            [
                "Hide all mods disables and hides available mods without unsubscribing; local folders move to the holding area. Disable all mods turns active mods off and leaves Hidden entries hidden. Turn on all mods restores hidden mods and enables available entries. Missing or invalid entries cannot be hidden or enabled.",
                "Delete all managed mods asks first, then unsubscribes Steam mods and sends recorded Flotilla downloads to the Recycle Bin.",
                "Manually installed mods and unrecorded local folders are kept and listed by name. Edits inside a recorded download folder go with that download; a saved profile is not a file backup.",
                "The confirmation and report have Open local mods folder for manual cleanup. Opening it doesn't confirm removal. Cancel is the default choice.",
            ], Page: "installed"),
        new("IconSearch", "When something breaks",
            "Mods change all the time. History and backups can help you get a working setup back.",
            [
                "History remembers earlier setups. Restore tries to match the saved list, but Steam subscriptions use Steam's version and older downloads may no longer be available.",
                "Find a broken mod (in beta) tries smaller groups of mods. Play each test and report whether the problem remains. It helps narrow the suspects, but conflicts can still need manual checking.",
                "Turn on Check the game log in Settings. When UBOAT closes, Flotilla can flag errors it links to mods and offer to save a report. It won't identify every possible problem.",
            ], Page: "installed"),
        new("IconUpdate", "Local backups have limits",
            "The install setting chooses how new installs and imports are handled; it doesn't convert existing mods. Backup behavior follows the installed copy: Flotilla-managed local downloads may have update backups; Steam subscriptions don't receive Flotilla's automatic backups.",
            [
                "Right-click shows Roll back to the previous version only when this app has a backup record for that local download. Steam subscriptions and manual local mods don't have it.",
                "Rollback tries to restore saved local files. If only a version record was saved, it attempts an older download, which may fail. It doesn't roll back the published Workshop item.",
                "Flotilla doesn't intercept or back up Steam subscription updates. Keeping it open doesn't change that, and a share code can't give a friend your backup.",
            ], Page: "installed"),
        new("IconUpdate", "Save and restore recovered copies",
            "Open Recovered Copies from a mod's menu to save its current files. For multiple mods, choose Installed > More > Back up mods.",
            [
                "Recovered Copies are available for local and Workshop mods. Settings > Folders > Recovered Copies can compress new backups over 10 MB.",
                "Each copy is labeled ZIP or Folder. Flotilla checks disk space before restoring. A ZIP needs its matching checksum file.",
                "A restored Workshop copy becomes a local mod and starts Off.",
            ], Page: "installed"),
        new("IconUpdate", "Staying up to date",
            "Flotilla checks the Workshop every time it starts.",
            [
                "A dot next to Installed means updates are ready. Update all gets them in one go.",
                "When update notes are available, pressing Update on a Flotilla download shows them before proceeding.",
                "Steam updates subscribed mods. In Settings, choose Check now to find a new app release from Landomatic's Flotilla repository.",
            ], Page: "installed"),
        new("IconGear", "Make it yours in Settings",
            "Settings holds the switches for everything Flotilla does in the background.",
            [
                "The cache option checks for changed mods when you press Play UBOAT. Switching a profile saves its list without running that launch-time cache check.",
                "Install the mods a mod needs, warn about mods made for another UBOAT version, and check the game log after you play.",
                "Data folder is UBOAT's user data location. In Installed > More, Open local mods folder and Open Workshop Folder go to the game's local and Steam mod folders.",
                "Count me as a sailor sends a random installation ID and your Flotilla version every four minutes while the app is open. The update check has its own setting.",
            ], Page: "settings"),
        new("IconPlay", "Ready to dive",
            "Press Play UBOAT in the sidebar to start the game through Steam with your mods.",
            [
                "Your mod changes are already saved. Play UBOAT launches the game through Steam; you don't need to press it just to apply a profile.",
                "The refresh button or F5 refreshes the page you're on. Press F1 or click the question mark to reopen the tour. The sidebar buttons show shortcuts when you hover over them.",
                "Credits has who makes Flotilla, and how to support it.",
            ]),
    ];

    readonly Library library = new();
    Settings settings => library.Settings;
    readonly Updater updater = new(Web.Client);
    readonly Sailors sailors = new(Web.Client);
    Update? update;
    string? handled;
    bool preparing;
    bool handingOver;
    GameAlert? problems;
    bool closeConfirmed;
    ModTile? open;
    int tourStep = -1;
    bool clearingSearch;
    TaskCompletionSource<string?>? dialog;
    Func<string, string?>? validate;

    public MainWindow()
    {
        InitializeComponent();
        Title = $"Flotilla {Updater.Current}";
        LanguageCode.Text = AppLanguage.Current.Code.Split('-')[0].ToUpperInvariant();
        DataContext = library;
        try { library.LoadSavedCollections(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        { library.Status.Warn(error.Message); }
        if (library.SavedCollections.Count > 0) library.RefreshCollectionSubscriptions();
        CollectionsPage.SaveProfileRequested += SaveCollectionProfile;
        CollectionsPage.ShareRequested += collection => _ = ShareAsync(collection.Mods, collection.Title);
        CollectionsPage.ModOpened += tile =>
        {
            BrowseTab.IsChecked = true;
            SetBrowseMode(collections: true, load: false);
            Open(tile);
        };
        CollectionsPage.ShowInstalledRequested += ShowInInstalled;
        RestorePlacement();

        Browse.Opened += Open;
        Browse.InstallRequested += library.Install;
        Browse.RetryRequested += () => _ = library.RefreshWorkshopAsync();
        Details.Closed += CloseMod;
        Details.InstallRequested += library.Install;
        Details.UnsubscribeRequested += async tile =>
        {
            await InstalledPage.ConfirmWorkshopRemovalAsync(tile.Id, tile.Title);
            RefreshModRemovalActions();
        };
        Details.UninstallRequested += async tile =>
        {
            await InstalledPage.ConfirmManagedDownloadRemovalAsync(tile.Id);
            RefreshModRemovalActions();
        };
        library.InstalledRenumbered += RefreshModRemovalActions;
        Details.TagRequested += SearchTag;
        Details.AuthorRequested += ShowAuthor;
        Details.OpenRequested += Open;
        InstalledPage.BrowseRequested += () => BrowseTab.IsChecked = true;
        InstalledPage.OpenRequested += Open;
        InstalledPage.HistoryRequested += () => Reveal(HistoryLayer, true);
        InstalledPage.FindBrokenRequested += () => _ = FindBrokenAsync();
        InstalledPage.BisectAnswered += stillBroken => _ = AnswerBisectAsync(stillBroken);
        InstalledPage.BestOrderRequested += () => _ = ShowBestOrderAsync();
        InstalledPage.ShareRequested += () => _ = ShareAsync(library.CurrentSetup(), "your setup");
        library.UnresolvedImports += (missing, wanted) =>
        {
            var window = new Views.UnresolvedImportsWindow(missing, async () =>
            {
                await library.ApplySetupAsync(wanted, "Retried", "Retried a shared setup");
            }) { Owner = this };
            window.Show();
        };
        library.WorkshopRepairFailed += missing =>
        {
            var window = new Views.UnresolvedImportsWindow(missing,
                library.RepairActiveWorkshopInstallsAsync, "Retry Workshop repair") { Owner = this };
            window.Show();
        };
        InstalledPage.UseCodeRequested += () => _ = UseCodeAsync(null);
        InstalledPage.SettingsRequested += OpenEditor;
        Details.SettingsRequested += () =>
        {
            if (open is { } tile) OpenEditor(tile.Title, SettingsForWorkshop(tile.Id));
        };
        InstalledPage.UpdateRequested += mod => _ = UpdateWithNotesAsync(mod);
        Details.VoteRequested += (tile, works) => _ = library.VoteAsync(tile, works);
        Links.Received += OnLink;
        SettingsPage.TourRequested += () => ShowTour(0);
        SettingsPage.UpdateCheckRequested += () => _ = CheckForUpdateAsync(manual: true);
        SettingsPage.RestartRequested += OfferRestart;
        SettingsPage.CountMeChanged += () => _ = RecountAsync();
        library.PropertyChanged += OnLibraryChanged;
        Library.RestingChanged += OnRestingChanged;
        library.ProblemsFound += alert =>
        {
            problems = alert;
            Dispatcher.BeginInvoke(OfferProblems);
        };

        Loaded += async (_, _) =>
        {
            _ = library.RefreshSteamCollectionsAsync();
            var args = Environment.GetCommandLineArgs();
            if (args.FirstOrDefault(a => a.StartsWith("--tab=")) is { } tab) TabFor(tab[6..]).IsChecked = true;
            if (args.Contains(Updater.Updated))
                library.Status.Say(string.Format(AppLanguage.Text("Updated to Flotilla {0}."), Updater.Current));
            if (Updater.ShouldShowLegacyNotice(args, settings.LegacyUpgradeNoticeSeen, Environment.ProcessPath))
            {
                new Views.LegacyUpgradeNoticeWindow { Owner = this }.ShowDialog();
                settings.LegacyUpgradeNoticeSeen = true;
                settings.Save();
            }
            if (!settings.TutorialSeen) ShowTour(0);
            if (!args.Contains(Featured.PreviewFlag)) _ = WatchForUpdatesAsync();
            _ = ShowDownloadsAsync();
            await library.StartAsync();
            if (library.IsBisecting)
            {
                InstalledTab.IsChecked = true;
                library.Status.Say("You're part way through finding a broken mod. Carry on from Installed.");
            }
            if (Links.Pending is { } link)
            {
                Links.Pending = null;
                OnLink(link);
            }
        };
        Activated += (_, _) =>
        {
            library.Rescan();
            if (library.SavedCollections.Count > 0 || CollectionsPage.IsVisible) library.RefreshCollectionSubscriptions();
            RefreshModRemovalActions();
        };
        SourceInitialized += (_, _) => FitToScreen();
        StateChanged += (_, _) => FitToScreen();
        Closing += OnClosing;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        e.Handled = DialogLayer.IsVisible ? DialogKey(e.Key)
            : TutorialLayer.IsVisible ? TourKey(e.Key)
            : (HistoryLayer.IsVisible || EditorLayer.IsVisible || OrderLayer.IsVisible) && e.Key == Key.Escape ? CloseLayers()
            : ShortcutKey(e.Key == Key.System ? e.SystemKey : e.Key);
        base.OnPreviewKeyDown(e);
    }

    bool ShortcutKey(Key key)
    {
        var control = Keyboard.Modifiers == ModifierKeys.Control;
        switch (key)
        {
            case Key.F when control:
                if (CollectionsPage.IsVisible) CollectionsPage.FocusSearch();
                else
                {
                    SearchBox.Focus();
                    SearchBox.SelectAll();
                }
                return true;
            case Key.D1 or Key.NumPad1 when control:
                BrowseTab.IsChecked = true;
                CloseMod();
                return true;
            case Key.D2 or Key.NumPad2 when control:
                InstalledTab.IsChecked = true;
                CloseMod();
                return true;
            case Key.D3 or Key.NumPad3 when control:
                SettingsTab.IsChecked = true;
                CloseMod();
                return true;
            case Key.D4 or Key.NumPad4 when control:
                CreditsTab.IsChecked = true;
                CloseMod();
                return true;
            case Key.F1:
                ShowTour(0);
                return true;
            case Key.F5:
                _ = RefreshPageAsync();
                return true;
            case Key.Escape when SearchBox.IsKeyboardFocused && SearchBox.Text.Length > 0:
                SearchBox.Clear();
                return true;
            case Key.Escape when open is not null:
                CloseMod();
                return true;
            case Key.Escape when Browse.IsVisible && Browse.ShowsAuthor:
                Browse.ClearAuthor();
                return true;
            default:
                return false;
        }
    }

    void OnLibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Library.Tiles)) UpdateSearchHint();
        if (e.PropertyName is nameof(Library.CollectionSubscriptions) or nameof(Library.SettingsFilesOf)) RefreshModRemovalActions();
    }

    void UpdateSearchHint() =>
        SearchBox.Tag = InstalledTab.IsChecked == true ? AppLanguage.Text("Search installed mods")
            : AppLanguage.Current.Code == "en" && library.Tiles.Count > 0 ? $"Search {library.Tiles.Count:N0} mods"
            : AppLanguage.Text("Search mods");

    void OnSearch(object sender, TextChangedEventArgs e)
    {
        if (clearingSearch) return;
        if (open is not null) CloseMod();

        if (InstalledTab.IsChecked == true) InstalledPage.Filter(SearchBox.Text);
        else Browse.Filter(SearchBox.Text);
    }

    void OnClearSearch(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    void SearchTag(string tag)
    {
        BrowseTab.IsChecked = true;
        SetBrowseMode(collections: false);
        CloseMod();
        SearchBox.Text = tag;
    }

    void ShowAuthor(Steam.WorkshopCreator creator)
    {
        BrowseTab.IsChecked = true;
        SetBrowseMode(collections: false);
        CloseMod();
        clearingSearch = true;
        SearchBox.Clear();
        clearingSearch = false;
        Browse.Filter("");
        Browse.ShowAuthor(creator.Id, creator.Name);
    }

    void Open(ModTile tile)
    {
        open = tile;
        Details.DataContext = tile;
        _ = tile.LoadCreatorsAsync();
        Details.BackLabel = InstalledTab.IsChecked == true ? "Installed"
            : BrowseCollections.IsChecked == true ? "Collections" : "Browse";
        Details.ShowRequirements([]);
        Details.ShowNews([]);
        Details.ShowGameVersion(library.GameVersionKnown);
        RefreshModRemovalActions();
        ShowView();
        _ = ShowRequirementsAsync(tile);
        _ = ShowNewsAsync(tile);
    }

    void RefreshModRemovalActions()
    {
        if (open is not { } tile) return;
        Details.ShowRemovalActions(library.CanUnsubscribeWorkshop(tile.Id), library.ManagedDownloadForDetails(tile.Id) is not null);
        Details.ShowModSettings(SettingsForWorkshop(tile.Id).Any());
    }

    void ShowInInstalled(ulong id)
    {
        var copies = library.Installed.Where(mod => mod.WorkshopId == id && mod.Source != Mods.ModSource.Missing);
        var mod = copies.FirstOrDefault(item => item.Source == Mods.ModSource.Steam) ?? copies.FirstOrDefault();
        if (mod is null)
        {
            library.Status.Say(AppLanguage.Text("Missing on this PC"));
            return;
        }

        InstalledTab.IsChecked = true;
        CloseMod();
        if (!InstalledPage.ShowsMod(mod)) SearchBox.Text = mod.Key;
        InstalledPage.RevealMod(mod);
    }

    async Task ShowNewsAsync(ModTile tile)
    {
        var notes = await library.ChangeNotesAsync(tile.Id);
        if (open == tile) Details.ShowNews(notes);
    }

    async Task ShowRequirementsAsync(ModTile tile)
    {
        var rows = await library.RequirementRowsAsync(tile.Id);
        if (open == tile) Details.ShowRequirements(rows);
    }

    void CloseMod()
    {
        open = null;
        ShowView();
    }

    void OnTabClick(object sender, RoutedEventArgs e) => CloseMod();

    void OnTabChanged(object sender, RoutedEventArgs e)
    {
        if (InstalledPage is null) return;

        clearingSearch = true;
        SearchBox.Clear();
        clearingSearch = false;
        Browse.Filter("");
        Browse.ClearAuthor();
        InstalledPage.Filter("");
        UpdateSearchHint();
        ShowView();
    }

    void ShowView()
    {
        if (InstalledPage is null) return;

        var installed = InstalledTab.IsChecked == true;
        var settings = SettingsTab.IsChecked == true;
        var credits = CreditsTab.IsChecked == true;
        Reveal(Details, open is not null);
        Reveal(InstalledPage, installed && open is null);
        Reveal(SettingsPage, settings && open is null);
        Reveal(CreditsPage, credits && open is null);
        Reveal(BrowseArea, !installed && !settings && !credits && open is null);
        var collections = BrowseCollections.IsChecked == true;
        Browse.Visibility = collections ? Visibility.Collapsed : Visibility.Visible;
        CollectionsPage.Visibility = collections ? Visibility.Visible : Visibility.Collapsed;
        SearchArea.Visibility = (settings || credits || !installed && collections) && open is null
            ? Visibility.Hidden : Visibility.Visible;
    }

    void SetBrowseMode(bool collections, bool load = true)
    {
        BrowseMods.IsChecked = !collections;
        BrowseCollections.IsChecked = collections;
        CloseMod();
        if (collections && load) _ = CollectionsPage.LoadBrowseAsync();
    }

    void OnBrowseMods(object sender, RoutedEventArgs e) => SetBrowseMode(collections: false);
    void OnBrowseCollections(object sender, RoutedEventArgs e) => SetBrowseMode(collections: true);

    void OnAddCollection(object sender, RoutedEventArgs e)
    {
        BrowseTab.IsChecked = true;
        SetBrowseMode(collections: true);
        CollectionsPage.FocusSearch();
    }

    async void OnSteamCollection(object sender, RoutedEventArgs e) => await OpenSteamCollectionAsync(sender);

    async Task<Steam.WorkshopCollection?> OpenSteamCollectionAsync(object sender)
    {
        if (SteamCollectionOf(sender) is not { } card) return null;
        BrowseTab.IsChecked = true;
        SetBrowseMode(collections: true, load: false);
        return await CollectionsPage.OpenSteamCollectionAsync(card);
    }

    static Steam.WorkshopCollectionCard? SteamCollectionOf(object sender) => sender is MenuItem item
        ? item.CommandParameter as Steam.WorkshopCollectionCard
        : (sender as FrameworkElement)?.DataContext as Steam.WorkshopCollectionCard;

    async void OnSteamCollectionProfile(object sender, RoutedEventArgs e)
    {
        if (await OpenSteamCollectionAsync(sender) is { Mods.Count: > 0 } collection) SaveCollectionProfile(collection);
    }

    async void OnSteamCollectionCode(object sender, RoutedEventArgs e)
    {
        if (await OpenSteamCollectionAsync(sender) is { Mods.Count: > 0 } collection)
            await ShareAsync(collection.Mods, collection.Title);
    }

    void OnSteamCollectionWorkshop(object sender, RoutedEventArgs e)
    {
        if (SteamCollectionOf(sender) is { } card) Shell.OpenInSteam(card.Id);
    }

    void OnSavedCollection(object sender, RoutedEventArgs e)
    {
        if (CollectionOf(sender) is not { } collection) return;
        BrowseTab.IsChecked = true;
        SetBrowseMode(collections: true);
        CollectionsPage.ShowSaved(collection);
    }

    void OnCollectionMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not Button { DataContext: Steam.WorkshopCollection or Steam.WorkshopCollectionCard, ContextMenu: { } menu } button) return;
        foreach (var item in menu.Items.OfType<MenuItem>()) item.CommandParameter = button.DataContext;
    }

    static Steam.WorkshopCollection? CollectionOf(object sender) => sender is MenuItem item
        ? item.CommandParameter as Steam.WorkshopCollection
        : (sender as FrameworkElement)?.DataContext as Steam.WorkshopCollection;

    async void OnUpdateCollection(object sender, RoutedEventArgs e)
    {
        if (CollectionOf(sender) is not { } collection) return;
        BrowseTab.IsChecked = true;
        SetBrowseMode(collections: true, load: false);
        await CollectionsPage.UpdateSavedAsync(collection);
    }

    void OnCollectionProfile(object sender, RoutedEventArgs e)
    {
        if (CollectionOf(sender) is { Mods.Count: > 0 } collection) SaveCollectionProfile(collection);
    }

    async void OnCollectionCode(object sender, RoutedEventArgs e)
    {
        if (CollectionOf(sender) is { } collection) await ShareAsync(collection.Mods, collection.Title);
    }

    void OnCollectionWorkshop(object sender, RoutedEventArgs e)
    {
        if (CollectionOf(sender) is { } collection) Shell.Open(Steam.WorkshopCollections.ItemPage(collection.Id));
    }

    void OnRemoveSavedCollection(object sender, RoutedEventArgs e)
    {
        if (CollectionOf(sender) is { } collection) CollectionsPage.RemoveSaved(collection);
    }

    async void OnReviewCollectionRemoval(object sender, RoutedEventArgs e)
    {
        if (CollectionOf(sender) is { } collection) await CollectionsPage.RemoveWithReviewAsync(collection);
    }

    async void SaveCollectionProfile(Steam.WorkshopCollection collection)
    {
        var title = collection.Title.Length > 90 ? collection.Title[..90] : collection.Title;
        var name = await Ask(AppLanguage.Text("Save as profile"),
            AppLanguage.Text("Save this collection's mod list and order as a profile."),
            AppLanguage.Text("Save profile"), title, longest: 100,
            check: value => library.FindProfile(value) is not null ? AppLanguage.Text("A profile already uses this name.") : null);
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            library.SaveCollectionProfile(name, collection);
            library.Status.Say(AppLanguage.Text("Profile saved."));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            library.Status.Warn(error.Message);
        }
    }

    async void OfferRestart()
    {
        var answer = await Ask("Restart Flotilla?", "Flotilla uses the new data folder after it restarts.", "Restart now", cancel: "Later");
        if (answer is null) return;
        await RestartAsync();
    }

    async Task RestartAsync()
    {
        if (Environment.ProcessPath is not { } path) return;

        SavePlacement();
        closeConfirmed = true;
        handingOver = true;
        try
        {
            await HandOverAsync(System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path, $"{Links.Handover} --tab={CurrentTab}") { UseShellExecute = true }));
        }
        catch (Win32Exception e)
        {
            closeConfirmed = handingOver = false;
            library.Status.Warn($"Couldn't restart Flotilla: {e.Message}");
        }
    }

    static void Reveal(UIElement view, bool visible)
    {
        var wasVisible = view.Visibility == Visibility.Visible;
        view.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

        if (visible && !wasVisible && SystemParameters.ClientAreaAnimation)
            view.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
    }

    void OnPlay(object sender, RoutedEventArgs e) => library.PlayGame();

    void OnDismissToast(object sender, RoutedEventArgs e) => library.Status.Dismiss();

    void OnLanguage(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = LanguageButton, Placement = PlacementMode.Bottom };
        foreach (var choice in AppLanguage.Languages)
        {
            var item = new MenuItem { Header = choice.Name, IsCheckable = true, IsChecked = choice.Code == AppLanguage.Current.Code };
            item.Click += (_, _) =>
            {
                AppLanguage.Current.Select(choice.Code);
                settings.Language = choice.Code;
                settings.Save();
                LanguageCode.Text = choice.Code.Split('-')[0].ToUpperInvariant();
                UpdateSearchHint();
                InstalledPage.RefreshLanguage();
                SettingsPage.RefreshLanguage();
                CreditsPage.RefreshLanguage();
                Browse.RefreshLanguage();
                CollectionsPage.RefreshLanguage();
                Details.RefreshLanguage();
                ShowSailors(sailorCount);
                if (Library.Resting) OnRestingChanged();
                Downloads.ToolTip = AppLanguage.Text(downloadsTip);
                var installedTiles = library.Installed.Select(mod => mod.Tile).OfType<ModTile>();
                foreach (var tile in library.Tiles.Concat(installedTiles).Append(open).OfType<ModTile>().Distinct())
                    tile.RefreshLanguage();
            };
            menu.Items.Add(item);
        }
        LanguageButton.ContextMenu = menu;
        menu.IsOpen = true;
    }

    void OnHelp(object sender, RoutedEventArgs e) => ShowTour(0);

    async void OnRefreshPage(object sender, RoutedEventArgs e) => await RefreshPageAsync();

    async Task RefreshPageAsync()
    {
        if (!RefreshButton.IsEnabled) return;
        if (library.Busy)
        {
            library.Status.Warn(AppLanguage.Text("Wait for the current mod operation to finish."));
            return;
        }
        RefreshButton.IsEnabled = false;
        try
        {
            if (open is { } tile)
            {
                Details.ShowGameVersion(library.GameVersionKnown);
                RefreshModRemovalActions();
                await Task.WhenAll(tile.LoadCreatorsAsync(fresh: true), ShowRequirementsAsync(tile), ShowNewsAsync(tile));
            }
            else if (InstalledTab.IsChecked == true)
                library.Rescan(force: true);
            else if (SettingsTab.IsChecked == true)
                await SettingsPage.RefreshAsync();
            else if (CreditsTab.IsChecked == true)
                CreditsPage.RefreshLanguage();
            else if (BrowseCollections.IsChecked == true)
                await CollectionsPage.RefreshAsync();
            else
                await library.RefreshWorkshopAsync();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or HttpRequestException
            or OperationCanceledException or JsonException)
        {
            library.Status.Warn(string.Format(AppLanguage.Text("Could not refresh the page: {0}"), error.Message));
        }
        finally
        {
            RefreshButton.IsEnabled = true;
        }
    }

    void ShowTour(int step)
    {
        tourStep = Math.Clamp(step, 0, Tour.Length - 1);
        var page = Tour[tourStep];

        TutorialIcon.Data = (Geometry)FindResource(page.Icon);
        TutorialStep.Text = string.Format(AppLanguage.Text("Step {0} of {1}"), tourStep + 1, Tour.Length);
        TutorialTitle.Text = Themes.Heading(AppLanguage.Text(page.Title));
        TutorialBody.Text = AppLanguage.Text(page.Body);
        TutorialTips.ItemsSource = page.Tips.Select(AppLanguage.Text).ToArray();
        TutorialDots.ItemsSource = Enumerable.Range(0, Tour.Length).Select(i => i == tourStep).ToList();
        TutorialBack.Visibility = tourStep > 0 ? Visibility.Visible : Visibility.Collapsed;
        TutorialNext.Content = AppLanguage.Text(tourStep == Tour.Length - 1 ? "Done" : "Next");

        TabFor(page.Page).IsChecked = true;
        CloseMod();

        if (!TutorialLayer.IsVisible) Reveal(TutorialLayer, true);
        TutorialNext.Focus();
    }

    void CloseTour()
    {
        TutorialLayer.Visibility = Visibility.Collapsed;
        tourStep = -1;
        Dispatcher.BeginInvoke(OfferUpdate);
        Dispatcher.BeginInvoke(OfferProblems);
        if (settings.TutorialSeen) return;

        settings.TutorialSeen = true;
        settings.Save();
        BrowseTab.IsChecked = true;
    }

    bool TourKey(Key key)
    {
        switch (key)
        {
            case Key.Escape: CloseTour(); return true;
            case Key.Right or Key.Enter: OnTutorialNext(this, new RoutedEventArgs()); return true;
            case Key.Left when tourStep > 0: ShowTour(tourStep - 1); return true;
            default: return key is not (Key.Tab or Key.Space);
        }
    }

    void OnTutorialNext(object sender, RoutedEventArgs e)
    {
        if (tourStep >= Tour.Length - 1) CloseTour();
        else ShowTour(tourStep + 1);
    }

    void OnTutorialBack(object sender, RoutedEventArgs e) => ShowTour(tourStep - 1);

    void OnTutorialClose(object sender, RoutedEventArgs e) => CloseTour();

    Task<string?> Ask(string title, string text, string confirm, string? input = null, bool danger = false, Func<string, string?>? check = null, string cancel = "Cancel", int longest = 40, bool pickHours = false)
    {
        DialogHours.Visibility = pickHours ? Visibility.Visible : Visibility.Collapsed;
        Hours24.IsChecked = true;
        DialogInput.MaxLength = longest;
        dialog?.TrySetResult(null);
        dialog = new TaskCompletionSource<string?>();
        validate = check;

        DialogTitle.Text = Themes.Heading(AppLanguage.Text(title));
        DialogText.Text = AppLanguage.Text(text);
        DialogScroll.ScrollToTop();
        DialogHint.Text = "";
        DialogConfirm.Content = AppLanguage.Text(confirm);
        DialogCancel.Content = AppLanguage.Text(cancel);
        DialogConfirm.Style = (Style)FindResource(danger ? "DangerButton" : "Primary");
        DialogInput.Visibility = input is null ? Visibility.Collapsed : Visibility.Visible;
        DialogInput.Text = input ?? "";
        CheckDialogInput();

        Reveal(DialogLayer, true);
        Dispatcher.BeginInvoke(() =>
        {
            if (input is null) DialogConfirm.Focus();
            else
            {
                DialogInput.Focus();
                DialogInput.SelectAll();
            }
        });
        return dialog.Task;
    }

    void CloseDialog(string? result)
    {
        DialogLayer.Visibility = Visibility.Collapsed;
        var pending = dialog;
        dialog = null;
        pending?.TrySetResult(result);
        Dispatcher.BeginInvoke(OfferUpdate);
        Dispatcher.BeginInvoke(OfferProblems);
    }

    bool CloseLayers()
    {
        HistoryLayer.Visibility = Visibility.Collapsed;
        EditorLayer.Visibility = Visibility.Collapsed;
        OrderLayer.Visibility = Visibility.Collapsed;
        return true;
    }

    void OnCloseLayers(object sender, RoutedEventArgs e) => CloseLayers();

    void OnLayerBackground(object sender, MouseButtonEventArgs e) => CloseLayers();

    void OnPanelClick(object sender, MouseButtonEventArgs e) => e.Handled = true;

    async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not SnapshotItem item) return;
        CloseLayers();
        await library.RestoreAsync(item);
    }

    List<SettingsFile> editing = [];
    SettingsFile? editingFile;

    IEnumerable<string> SettingsForWorkshop(ulong id) => library.Installed.Where(mod => mod.WorkshopId == id)
        .SelectMany(library.SettingsFilesOf).Distinct(StringComparer.OrdinalIgnoreCase);

    void OpenEditor(InstalledMod mod) => OpenEditor(mod.Name, library.SettingsFilesOf(mod));

    void OpenEditor(string name, IEnumerable<string> paths)
    {
        editing = [.. paths.Select(SettingsFile.Read).OfType<SettingsFile>()];
        if (editing.Count == 0)
        {
            library.Status.Say($"{name} has no settings file Flotilla can read.");
            return;
        }

        EditorTitle.Text = Themes.Heading($"{name} settings");
        EditorFiles.ItemsSource = editing.Count > 1 ? editing : null;
        EditorFiles.Visibility = editing.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        ShowEditorFile(editing[0]);
        Reveal(EditorLayer, true);
        if (editing.Count > 1) Dispatcher.BeginInvoke(() =>
        {
            if (Visuals.Find<RadioButton>(EditorFiles) is { } first) first.IsChecked = true;
        });
    }

    void ShowEditorFile(SettingsFile file)
    {
        editingFile = file;
        EditorAbout.Text = (file.About.Length > 0 ? file.About + " " : "")
            + "Some mods only read their settings when UBOAT starts, so restart the game if a change doesn't show.";
        EditorHint.Text = "";
        EditorFields.ItemsSource = file.Fields;
    }

    void OnEditorFile(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is SettingsFile file) ShowEditorFile(file);
    }

    void OnEditorOpenFile(object sender, RoutedEventArgs e)
    {
        if (editingFile is not null) Shell.Open(editingFile.Path);
    }

    void OnEditorSave(object sender, RoutedEventArgs e)
    {
        foreach (var file in editing)
        {
            if (file.Fields.Where(f => f.Changed).Select(file.Problem).FirstOrDefault(p => p is not null) is { } problem)
            {
                ShowEditorFile(file);
                EditorHint.Text = problem;
                return;
            }
        }

        var saved = 0;
        foreach (var file in editing.Where(f => f.Fields.Any(field => field.Changed)))
        {
            try
            {
                file.Save();
                saved++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                EditorHint.Text = $"Couldn't save {file.Name}: {ex.Message}";
                return;
            }
        }
        CloseLayers();
        library.Status.Say(saved == 0 ? "Nothing changed." : "Saved. Some mods only pick up changes the next time UBOAT starts.");
    }

    OrderPlan? plan;

    async Task ShowBestOrderAsync()
    {
        if (await library.BestOrderAsync() is not { } found) return;
        if (found.Moves == 0)
        {
            library.Status.Say(AppLanguage.Text("Your load order already looks right. Nothing needs to move."));
            return;
        }

        plan = found;
        OrderSummary.Text = (found.Moves == 1 ? AppLanguage.Text("1 mod moves.")
            : string.Format(AppLanguage.Text("{0} mods move."), found.Moves)) + " "
            + string.Format(AppLanguage.Text("Only enabled mods are sorted. Select “{0}” to apply the changes. Your previous order is kept in History."),
                AppLanguage.Text("Use this order"));
        OrderRows.ItemsSource = found.Rows;
        Reveal(OrderLayer, true);
    }

    void OnUseOrder(object sender, RoutedEventArgs e)
    {
        CloseLayers();
        if (plan is { } chosen) library.UseOrder(chosen);
        plan = null;
    }

    async Task AnswerBisectAsync(bool stillBroken)
    {
        if (library.BisectUnplayed && await Ask("You haven't played this test yet",
                "Flotilla hasn't seen UBOAT start since it set up this test. Answering without playing it can point the search at the wrong mod.",
                "Answer anyway", cancel: "Not yet") is null)
            return;
        library.AnswerBisect(stillBroken);
    }

    async Task FindBrokenAsync()
    {
        if (library.IsBisecting) return;
        var on = library.Installed.Count(m => m.Enabled && m.Source != Mods.ModSource.Missing);
        if (on < 2)
        {
            library.Status.Warn(on == 0
                ? "No mods are switched on, so there's nothing to search. Switch on the mods you play with first."
                : "Only one mod is switched on, so if something's wrong, it's that one. Switch it off and play to check.");
            return;
        }

        var rounds = (int)Math.Ceiling(Math.Log2(on));
        var answer = await Ask("Find a broken mod (beta)",
            $"If something's wrong in UBOAT and the log doesn't say which mod did it, Flotilla can find it in about {rounds} {(rounds == 1 ? "test" : "tests")} with your {on} mods.\n\n"
            + "Each test switches half of the suspects off. You play, check whether the problem still happens, and tell Flotilla. "
            + "Mods another mod needs, and patches with the mod they patch, stay on together, so nothing is tested half-installed. Your setup is saved first, and Stop puts everything back the way it was.\n\n"
            + "This is still in beta. If it points at the wrong mod, tell me so I can improve it.",
            "Start", cancel: "Not now");
        if (answer is not null && library.StartBisect()) InstalledTab.IsChecked = true;
    }

    async Task ShareAsync(IReadOnlyList<Mods.PackEntry> setup, string what)
    {
        if (!Sailors.Enabled) return;
        if (setup.Count == 0)
        {
            library.Status.Warn("There's nothing to share. Switch on some mods first.");
            return;
        }
        if (await Ask("Share your setup", $"Uploads the selected mod IDs, names, versions and order to Harry's Flotilla service for {what}. How long should it work?", "Make a code", pickHours: true) is null) return;
        var hours = Hours48.IsChecked == true ? 48 : Hours72.IsChecked == true ? 72 : 24;

        library.Status.Work("Sharing", $"Making a code for {what}");
        var shared = await library.ShareAsync(setup, hours);
        library.Status.Idle();
        if (shared is null) return;
        var code = shared.Code;

        var link = $"{Sailors.Api}/s/{code}";
        TryCopy(link);
        var until = shared.Expires is { } expires ? $"It works until {expires.ToLocalTime():ddd d MMM, HH:mm}. After that, make a new one.\n\n" : "";
        var answer = await Ask($"Share code: {ShareCodes.Display(code)}",
            $"The link is copied, so you can paste it straight into Discord. It shows the mods and opens Flotilla:\n\n{link}\n\n{until}"
            + $"Friends can also press Use a code in Flotilla and type {ShareCodes.Display(code)} to match the mod list and order. Steam subscriptions use Steam's version; saved older versions may not be available.",
            "Copy the code", cancel: "Done");
        if (answer is not null && TryCopy(ShareCodes.Display(code))) library.Status.Say($"Copied {ShareCodes.Display(code)}.");
    }

    static bool TryCopy(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    async Task UseCodeAsync(string? given)
    {
        if (!Sailors.Enabled) return;
        var input = given ?? await Ask("Use a code", "Paste a friend's share code or link. Flotilla shows what's different before changing anything.",
            "Look it up", "", check: text => ShareCodes.Normalise(text) is null ? "That doesn't look like a Flotilla code. They look like FLT-8K2QR7." : null, longest: 300);
        if (input is null || ShareCodes.Normalise(input) is not { } code) return;

        library.Status.Work("Reading the code", ShareCodes.Display(code));
        var setup = await library.ReadShareAsync(code);
        library.Status.Idle();
        if (setup is null)
        {
            library.Status.Warn($"No setup has the code {ShareCodes.Display(code)}. It may have run out, since codes last 1 to 3 days. Ask for a new one.");
            return;
        }

        var comparison = library.CompareSetup(setup);
        if (library.SharedSettingsNotApplied)
            comparison += "\n\nThis code also includes mod settings files. Flotilla can import the mod list. The settings files will not be applied.";
        var same = comparison.StartsWith("You already");
        var answer = await Ask($"Setup {ShareCodes.Display(code)}: {setup.Count} {(setup.Count == 1 ? "mod" : "mods")}",
            same ? comparison : $"{comparison}\n\nYour current setup is saved in History first, so you can go back to it.",
            same ? "Okay" : "Match this setup", cancel: same ? "Close" : "Not now");
        if (answer is null || same) return;

        InstalledTab.IsChecked = true;
        if (!await library.ApplySetupAsync(setup, "Matched", $"Matched {ShareCodes.Display(code)}")) return;
        var name = $"Shared {ShareCodes.Display(code)}";
        library.SaveImportedProfile(name, setup);
    }

    void OnLink(string link)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (ShareCodes.Normalise(link) is { } code) _ = UseCodeAsync(code);
    }

    async Task UpdateWithNotesAsync(InstalledMod mod)
    {
        if (mod.Tile is not { } tile) return;
        if (tile.State != TileState.Outdated)
        {
            library.Install(tile);
            return;
        }

        var since = library.InstalledOn(tile.Id);
        var notes = (await library.ChangeNotesAsync(tile.Id)).Where(n => n.Text.Length > 0 && (since is null || n.Time > since)).Take(5).ToList();
        if (notes.Count == 0)
        {
            library.Install(tile);
            return;
        }

        var text = string.Join("\n\n", notes.Select(n => $"{n.Time.ToLocalTime():d MMM}: {(n.Text.Length > 300 ? n.Text[..300].TrimEnd() + "…" : n.Text)}"));
        var answer = await Ask($"Update {mod.Name}?", $"What's new since your version:\n\n{text}", "Update", cancel: "Not now");
        if (answer is not null) library.Install(tile);
    }

    async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!closeConfirmed && settings.CheckGameLog && Library.GameIsRunning())
        {
            e.Cancel = true;
            var answer = await Ask("Close Flotilla while UBOAT is running?",
                "Flotilla checks UBOAT's log for mod errors when the game closes. If you close Flotilla now, it can't tell you about this game's errors until you open it again.",
                "Close anyway", cancel: "Keep Flotilla open");
            if (answer is null) return;

            closeConfirmed = true;
            Close();
            return;
        }

        if (handingOver) return;
        SavePlacement();
        SayGoodbye();
    }

    async void OfferProblems()
    {
        if (problems is not { } alert || TutorialLayer.IsVisible || DialogLayer.IsVisible) return;
        problems = null;

        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();

        var title = alert.Mods.Count == 1 ? $"Flotilla found an error with {alert.Mods[0].Mod}" : $"Flotilla found errors with {alert.Mods.Count} mods";
        var lines = alert.Mods.Take(4).Select(m => alert.Mods.Count == 1 ? m.Error : $"{m.Mod}: {m.Error}").ToList();
        if (alert.Mods.Count > 4) lines.Add($"…and {alert.Mods.Count - 4} more.");
        var text = $"Your last game of UBOAT logged this:\n\n{string.Join("\n\n", lines)}"
            + (alert.Warnings > 0 ? $"\n\nThe error log also has {alert.Warnings} {(alert.Warnings == 1 ? "warning" : "warnings")} from {(alert.Mods.Count == 1 ? "it" : "them")}." : "")
            + "\n\nThe mod is marked in Installed. Switching it off, updating it, or sending the error log to its author usually sorts it out.";

        var answer = await Ask(title, text, "Save error log to Downloads", cancel: "Okay!");
        if (answer is null) return;

        try
        {
            var path = Path.Combine(KnownFolders.Downloads, $"Flotilla error log {DateTime.Now:yyyy-MM-dd HHmm}.txt");
            await File.WriteAllTextAsync(path, alert.Report);
            Shell.Select(path);
            library.Status.Say($"Saved the error log to {Path.GetFileName(path)} in Downloads.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            library.Status.Warn($"Couldn't save the error log: {e.Message}");
        }
    }

    async Task ShowDownloadsAsync()
    {
        if (Sailors.Enabled) _ = SailAsync();
        await Task.CompletedTask;
        DownloadsText.Text = $"FLOTILLA {Updater.Current}";
        Downloads.ToolTip = AppLanguage.Text(downloadsTip);
        Downloads.Visibility = Visibility.Visible;
    }

    async Task SailAsync()
    {
        settings.Save();
        using var timer = new PeriodicTimer(Sailors.Heartbeat);
        do
        {
            try
            {
                ShowSailors(settings.CountMe ? await sailors.PingAsync(settings.InstallId) : await sailors.CountAsync());
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { }
        } while (await timer.WaitForNextTickAsync());
    }

    async Task RecountAsync()
    {
        if (!Sailors.Enabled) return;
        try
        {
            ShowSailors(settings.CountMe ? await sailors.PingAsync(settings.InstallId) : await sailors.ByeAsync(settings.InstallId));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { }
    }

    void ShowSailors(long? count)
    {
        if (count is not > 0) return;

        sailorCount = count;
        var label = count == 1 ? AppLanguage.Text("Flotilla is assisting 1 sailor")
            : string.Format(AppLanguage.Text("Flotilla is assisting {0:N0} sailors"), count);
        awake = ((Geometry)FindResource("IconUsers"), label,
            "People with Flotilla open right now. You can stop being counted in Settings.");
        if (!Library.Resting) ShowTopBar(awake.Value);
    }

    // What the top bar shows when UBOAT isn't running, kept aside while Flotilla rests.
    (Geometry Icon, string Text, string Tip)? awake;
    long? sailorCount;
    string downloadsTip = "Flotilla by Landomatic, based on Harry149's original app. Installs and imports update your Steam subscriptions and UBOAT load list.";

    void ShowTopBar((Geometry Icon, string Text, string Tip) shown)
    {
        DownloadsIcon.Data = shown.Icon;
        DownloadsText.Text = shown.Text;
        downloadsTip = shown.Tip;
        Downloads.ToolTip = AppLanguage.Text(downloadsTip);
        Downloads.Visibility = Visibility.Visible;
    }

    void OnRestingChanged()
    {
        if (Library.Resting)
        {
            if (Downloads.Visibility == Visibility.Visible) awake ??= (DownloadsIcon.Data, DownloadsText.Text, downloadsTip);
            ShowTopBar(((Geometry)FindResource("IconSonar"), AppLanguage.Text("Flotilla is resting while you play"),
                "Flotilla pauses its own background work while UBOAT runs. Change this in Settings."));
        }
        else if (awake is { } shown) ShowTopBar(shown);
        else Downloads.Visibility = Visibility.Collapsed;
    }

    void SayGoodbye()
    {
        if (!Sailors.Enabled || !settings.CountMe) return;
        try
        {
            Task.Run(() => sailors.ByeAsync(settings.InstallId)).Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException) { }
    }

    async Task WatchForUpdatesAsync()
    {
        _ = Updater.CleanUpAsync();
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            if (settings.CheckForUpdates && !Library.Resting) await CheckForUpdateAsync();
        } while (await timer.WaitForNextTickAsync());
    }

    async Task CheckForUpdateAsync(bool manual = false)
    {
        if (preparing) return;

        Update? found;
        try
        {
            found = await updater.CheckAsync();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            if (manual) library.Status.Warn(string.Format(AppLanguage.Text("Couldn't check for updates: {0}"), e.Message));
            return;
        }

        if (found is null)
        {
            Updater.CleanUpDownload();
            if (manual) library.Status.Say(string.Format(AppLanguage.Text("You have the latest Flotilla, {0}."), Updater.Current));
            return;
        }
        if (!manual && found.Version == handled) return;

        if (update?.Version != found.Version && Updater.CanReplaceItself)
        {
            preparing = true;
            try
            {
                await updater.DownloadAsync(found, new Progress<double>(p =>
                {
                    if (manual) ReportUpdateProgress(found.Version, p);
                }));
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
            {
                if (manual) library.Status.Warn(string.Format(AppLanguage.Text("Couldn't download Flotilla {0}: {1}"), found.Version, e.Message));
            }
            finally
            {
                preparing = false;
                if (manual) library.Status.Idle();
            }
        }

        update = found;
        if (manual && Library.GameIsRunning())
            library.Status.Say(string.Format(AppLanguage.Text("Flotilla {0} is ready. The update will be offered after you close UBOAT."), found.Version));
        OfferUpdate();
    }

    void ReportUpdateProgress(string version, double progress) =>
        library.Status.Work(AppLanguage.Text("Updating Flotilla"),
            string.Format(AppLanguage.Text("Downloading {0}, {1:0}%"), version, progress * 100), progress);

    internal static (string Title, string Body) UpdatePrompt(Update offer, string current, bool canReplace)
    {
        var (notes, englishFallback) = offer.PopupNotes(AppLanguage.Current.Code);
        var body = string.Format(AppLanguage.Text("You have version {0}."), current) + " "
            + AppLanguage.Text(canReplace
                ? "Flotilla will reopen where you left it after the update."
                : "This copy needs a manual update. Open the download page to get it.");
        if (notes.Length > 0) body += $"\n\n{AppLanguage.Text(englishFallback ? "What's new (English)" : "What's new")}\n{notes}";
        return (string.Format(AppLanguage.Text("Flotilla {0} is available"), offer.Version), body);
    }

    async void OfferUpdate()
    {
        if (update is not { } offer || TutorialLayer.IsVisible || DialogLayer.IsVisible || Library.GameIsRunning()) return;
        update = null;
        handled = offer.Version;

        var canReplace = Updater.CanReplaceItself;
        var (title, body) = UpdatePrompt(offer, Updater.Current, canReplace);
        var answer = await Ask(title, body, canReplace ? "Update now" : "Open download page", cancel: "Not now");
        if (answer is null) return;

        if (!canReplace)
        {
            Shell.Open(offer.Page);
            return;
        }

        try
        {
            if (library.Busy)
            {
                library.Status.Say(AppLanguage.Text("Flotilla will update after your mods finish installing."));
                while (library.Busy) await Task.Delay(500);
            }

            var downloaded = await updater.DownloadAsync(offer, new Progress<double>(p =>
                ReportUpdateProgress(offer.Version, p)));
            SavePlacement();
            closeConfirmed = true;
            handingOver = true;
            await HandOverAsync(Updater.Install(downloaded, $"{Links.Handover} {Updater.Updated} --tab={CurrentTab}"));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            closeConfirmed = handingOver = false;
            library.Status.Idle();
            library.Status.Warn(string.Format(AppLanguage.Text("Couldn't update Flotilla: {0} You can download it from the releases page."), e.Message));
            Shell.Open(offer.Page);
        }
    }

    static async Task HandOverAsync(System.Diagnostics.Process? next)
    {
        using (next)
        {
            for (var i = 0; next is not null && i < 100 && !next.HasExited; i++)
            {
                next.Refresh();
                if (next.MainWindowHandle != IntPtr.Zero)
                {
                    await Task.Delay(500);
                    break;
                }
                await Task.Delay(200);
            }
        }
        Application.Current.Shutdown();
    }

    string CurrentTab => InstalledTab.IsChecked == true ? "installed" : SettingsTab.IsChecked == true ? "settings" : CreditsTab.IsChecked == true ? "credits" : "browse";

    RadioButton TabFor(string name) => name switch { "installed" => InstalledTab, "settings" => SettingsTab, "credits" => CreditsTab, _ => BrowseTab };

    bool DialogKey(Key key)
    {
        switch (key)
        {
            case Key.Escape: CloseDialog(null); return true;
            case Key.Enter when DialogConfirm.IsEnabled: CloseDialog(DialogInput.Text.Trim()); return true;
            default: return false;
        }
    }

    void OnDialogInput(object sender, TextChangedEventArgs e) => CheckDialogInput();

    void CheckDialogInput()
    {
        if (DialogInput.Visibility != Visibility.Visible)
        {
            DialogConfirm.IsEnabled = true;
            return;
        }

        var text = DialogInput.Text.Trim();
        var problem = text.Length == 0 ? "" : validate?.Invoke(text) ?? "";
        DialogHint.Text = problem;
        DialogConfirm.IsEnabled = text.Length > 0 && problem.Length == 0;
    }

    void OnDialogConfirm(object sender, RoutedEventArgs e) => CloseDialog(DialogInput.Text.Trim());

    void OnDialogCancel(object sender, RoutedEventArgs e) => CloseDialog(null);

    async void OnNewProfile(object sender, RoutedEventArgs e)
    {
        var on = library.Installed.Count(m => m.Enabled && m.Source != Mods.ModSource.Missing);
        var text = on switch
        {
            0 => "No mods are switched on, so this profile starts empty. Switching to it turns every mod off.",
            1 => "Saves the 1 mod that's switched on, and its place in the load order.",
            _ => $"Saves the {on} mods that are switched on, and their load order.",
        };
        var name = await Ask("New profile", text, "Save profile", SuggestName(),
            check: n => library.FindProfile(n) is not null ? $"You already have a profile called {n}. Right-click it to update it instead." : null);
        if (name is { Length: > 0 }) library.SaveProfile(name);
    }

    string SuggestName()
    {
        for (var i = library.Profiles.Count + 1; ; i++)
        {
            var name = $"Profile {i}";
            if (library.FindProfile(name) is null) return name;
        }
    }

    static ProfileItem? ProfileOf(object sender) => ((FrameworkElement)sender).DataContext as ProfileItem;

    void OnProfileApply(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender)) return;
        if (ProfileOf(sender) is { } item) library.ApplyProfile(item);
    }

    void OnProfileFilter(object sender, RoutedEventArgs e)
    {
        if (ProfileOf(sender) is not { } item) return;
        CloseMod();
        InstalledTab.IsChecked = true;
        clearingSearch = true;
        SearchBox.Clear();
        clearingSearch = false;
        InstalledPage.SetProfileFilter(item);
    }

    void OnProfilePreview(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != sender || ProfileOf(sender) is not { } item) return;
        var available = library.Installed.Where(m => m.Source != Mods.ModSource.Missing).Select(m => m.Key).ToList();
        var rows = item.Profile.Mods.Select((key, index) =>
        {
            var resolved = Mods.ProfileStore.Resolve(available, [key]).On.FirstOrDefault();
            var installed = resolved is null ? null : library.Installed.FirstOrDefault(m => m.Key.Equals(resolved, StringComparison.OrdinalIgnoreCase));
            var saved = item.Profile.RequestedSetup?.FirstOrDefault(m => m.Key.Equals(key, StringComparison.OrdinalIgnoreCase)
                || ("steam:" + m.Key).Equals(key, StringComparison.OrdinalIgnoreCase));
            var workshopId = saved?.WorkshopId ?? Mods.ModFolder.Missing(key).WorkshopId;
            var knownTitle = workshopId is { } id ? library.Tiles.FirstOrDefault(tile => tile.Id == id)?.Title : null;
            return new Views.ProfilePreviewRow(index + 1, installed?.Name ?? saved?.Name ?? knownTitle ?? key, key,
                installed is not null, installed?.Activation.ToString() ?? "—",
                installed is null ? "—" : installed.Folder.Manifest?.Version ?? AppLanguage.Text("Unknown"));
        }).ToList();
        new Views.ProfilePreviewWindow(item.Name, rows, () => library.ApplyProfile(item)) { Owner = this }.Show();
    }

    async void OnProfileUpdate(object sender, RoutedEventArgs e)
    {
        if (ProfileOf(sender) is not { } item) return;

        var on = library.Installed.Count(m => m.Enabled && m.Source != Mods.ModSource.Missing);
        var answer = await Ask($"Update {item.Name}?",
            $"It will hold the {on} {(on == 1 ? "mod" : "mods")} that {(on == 1 ? "is" : "are")} switched on now, in their current order, instead of its {item.Count}.", "Update");
        if (answer is not null) library.UpdateProfile(item);
    }

    async void OnProfileRename(object sender, RoutedEventArgs e)
    {
        if (ProfileOf(sender) is not { } item) return;

        var name = await Ask("Rename profile", "", "Rename", item.Name,
            check: n => library.FindProfile(n) is { } other && other != item ? $"You already have a profile called {n}." : null);
        if (name is { Length: > 0 }) library.RenameProfile(item, name);
    }

    async void OnProfileDelete(object sender, RoutedEventArgs e)
    {
        if (ProfileOf(sender) is not { } item) return;

        var answer = await Ask(string.Format(AppLanguage.Text("Delete {0}?"), item.Name), "Only the profile is deleted. Your mods stay installed, and the ones that are on stay on.", "Delete", danger: true);
        if (answer is not null)
        {
            library.DeleteProfile(item);
            InstalledPage.ClearProfileFilter(item);
        }
    }

    void OnProfileShare(object sender, RoutedEventArgs e)
    {
        if (ProfileOf(sender) is { } item) _ = ShareAsync(library.ProfileSetup(item), item.Name);
    }

    void OnProfileUp(object sender, RoutedEventArgs e)
    {
        if (ProfileOf(sender) is { } item) library.MoveProfile(item, library.Profiles.IndexOf(item) - 1);
    }

    void OnProfileDown(object sender, RoutedEventArgs e)
    {
        if (ProfileOf(sender) is { } item) library.MoveProfile(item, library.Profiles.IndexOf(item) + 1);
    }

    void OnProfileMore(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;

        menu.DataContext = button.DataContext;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    void RestorePlacement()
    {
        if (settings.Width < MinWidth || settings.Height < MinHeight) return;

        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var bounds = new Rect(settings.Left, settings.Top, settings.Width, settings.Height);
        if (!screen.IntersectsWith(bounds) || Rect.Intersect(screen, bounds).Width < 200) return;

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;
        if (settings.Maximized) WindowState = WindowState.Maximized;
    }

    void SavePlacement()
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (bounds.IsEmpty) return;

        settings.Left = bounds.Left;
        settings.Top = bounds.Top;
        settings.Width = bounds.Width;
        settings.Height = bounds.Height;
        settings.Maximized = WindowState == WindowState.Maximized;
        settings.Save();
    }

    void FitToScreen()
    {
        var maximized = WindowState == WindowState.Maximized;
        var frame = SystemParameters.WindowResizeBorderThickness;
        Root.Margin = maximized ? new Thickness(frame.Left + 4, frame.Top + 4, frame.Right + 4, frame.Bottom + 4) : new Thickness(0);
        MaximizeGlyph.Data = (Geometry)FindResource(maximized ? "IconRestore" : "IconMaximize");
    }

    void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    void OnMaximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    void OnClose(object sender, RoutedEventArgs e) => Close();
}

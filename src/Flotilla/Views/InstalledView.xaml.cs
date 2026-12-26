using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Flotilla.Mods;
using Flotilla.Steam;
using Flotilla.UI;
using Microsoft.Win32;

namespace Flotilla.Views;

public partial class InstalledView : UserControl
{
    const double ScrollZone = 36;
    const double ScrollSpeed = 12;

    static readonly Duration SlideTime = new(TimeSpan.FromMilliseconds(150));
    static readonly IEasingFunction Ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };

    readonly DispatcherTimer edgeScroll = new() { Interval = TimeSpan.FromMilliseconds(16) };
    readonly DispatcherTimer searchDelay = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
    DispatcherOperation? filterRefresh;
    DispatcherOperation? hintRefresh;
    ProfileItem? profileFilter;
    InstalledMod? pressed;
    Point pressedAt;
    ScrollViewer? scroller;
    Drag? drag;

    public InstalledView()
    {
        InitializeComponent();
        edgeScroll.Tick += (_, _) => EdgeScroll();
        searchDelay.Tick += (_, _) =>
        {
            searchDelay.Stop();
            ApplyFilter();
        };
        Order.Loaded += (_, _) =>
        {
            if (Visuals.Find<ScrollViewer>(Order) is { } viewer) ScrollFade.SetEnabled(viewer, true);
        };
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is Library previous)
            {
                previous.PropertyChanged -= OnLibraryChanged;
                previous.InstalledRenumbered -= OnInstalledRenumbered;
                previous.Installed.CollectionChanged -= OnInstalledChanged;
            }
            if (e.NewValue is Library library)
            {
                library.PropertyChanged += OnLibraryChanged;
                library.InstalledRenumbered += OnInstalledRenumbered;
                library.Installed.CollectionChanged += OnInstalledChanged;
                UpdateFilterControls();
                ApplyFilter();
            }
        };
    }

    void OnLibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Library.BisectTitle)) ShowBisectButtons();
    }

    void OnInstalledRenumbered()
    {
        if (query.Length == 0 && StatusFilter != InstalledStatusFilter.All) QueueFilterRefresh();
    }

    void OnInstalledChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (profileFilter is not null && e.Action != NotifyCollectionChangedAction.Move)
            QueueFilterRefresh();
        else if (hintRefresh?.Status != DispatcherOperationStatus.Pending)
            hintRefresh = Dispatcher.InvokeAsync(UpdateFilterHint, DispatcherPriority.Background);
    }

    void QueueFilterRefresh()
    {
        if (filterRefresh?.Status != DispatcherOperationStatus.Pending)
            filterRefresh = Dispatcher.InvokeAsync(() => ApplyFilter(), DispatcherPriority.Background);
    }

    public event Action? BrowseRequested;
    public event Action<ModTile>? OpenRequested;
    public event Action? HistoryRequested;
    public event Action? FindBrokenRequested;
    public event Action? BestOrderRequested;
    public event Action? ShareRequested;
    public event Action? UseCodeRequested;
    public event Action<InstalledMod>? SettingsRequested;
    public event Action<InstalledMod>? UpdateRequested;

    void OnHistory(object sender, RoutedEventArgs e) => HistoryRequested?.Invoke();

    void OnFindBroken(object sender, RoutedEventArgs e) => FindBrokenRequested?.Invoke();

    void OnShare(object sender, RoutedEventArgs e) => ShareRequested?.Invoke();

    void OnUseCode(object sender, RoutedEventArgs e) => UseCodeRequested?.Invoke();

    void OnMore(object sender, RoutedEventArgs e)
    {
        if (MoreButton.ContextMenu is not { } menu) return;
        menu.DataContext = DataContext;
        menu.PlacementTarget = MoreButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    void OnDismissGameError(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is { } mod) Library.DismissGameError(mod);
    }

    void OnViewGameError(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is { Issue: { } issue } mod)
            MessageBox.Show(Window.GetWindow(this), issue, mod.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    async void OnSaveGameReport(object sender, RoutedEventArgs e) => await SaveGameReportAsync(sender, 0);
    async void OnSavePreviousGameReport(object sender, RoutedEventArgs e) => await SaveGameReportAsync(sender, 1);

    async Task SaveGameReportAsync(object sender, int index)
    {
        if (ModOf(sender) is not { } mod || Library.GameReportsFor(mod).ElementAtOrDefault(index) is not { } report) return;
        var dialog = new SaveFileDialog
        {
            Title = AppLanguage.Text("Save error report…"),
            DefaultExt = ".txt",
            FileName = $"Flotilla error report {report.Played.ToLocalTime():yyyy-MM-dd HHmmss}.txt"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { await System.IO.File.WriteAllTextAsync(dialog.FileName, report.Text); }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        { Library.Status.Warn(error.Message); }
    }

    void OnModSettings(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is { } mod) SettingsRequested?.Invoke(mod);
    }

    async void OnRollBack(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is { } mod) await Library.RollBackAsync(mod);
    }

    void OnBisectPlay(object sender, RoutedEventArgs e) => Library.PlayGame();

    public event Action<bool>? BisectAnswered;

    void OnStillBroken(object sender, RoutedEventArgs e) => BisectAnswered?.Invoke(true);

    void OnFixed(object sender, RoutedEventArgs e) => BisectAnswered?.Invoke(false);

    void OnUndoBisect(object sender, RoutedEventArgs e) => Library.UndoBisect();

    void OnKeepOff(object sender, RoutedEventArgs e) => Library.StopBisect(turnOffCulprit: true);

    void OnStopBisect(object sender, RoutedEventArgs e) => Library.StopBisect();

    void ShowBisectButtons()
    {
        if (DataContext is not Library library) return;
        var found = library.BisectFound;
        StillBroken.Visibility = Fixed.Visibility = found ? Visibility.Collapsed : Visibility.Visible;
        KeepOff.Visibility = found ? Visibility.Visible : Visibility.Collapsed;
    }

    Library Library => (Library)DataContext;

    string query = "";

    bool HasFilters => profileFilter is not null || StatusFilter != InstalledStatusFilter.All || SourceFilter != InstalledSourceFilter.All;
    bool Filtering => query.Length > 0 || HasFilters;

    InstalledStatusFilter StatusFilter => Library.Settings.ModStatusFilter
        ?? (Library.Settings.HideSwitchedOff ? InstalledStatusFilter.On : InstalledStatusFilter.All);
    InstalledSourceFilter SourceFilter => Library.Settings.ModSourceFilter;

    public void Filter(string text)
    {
        var next = text.Trim();
        if (query == next) return;
        var searchWasActive = query.Length > 0;
        query = next;
        if (DataContext is not Flotilla.Library) return;
        if (searchWasActive != (query.Length > 0)) UpdateFilterControls();
        searchDelay.Stop();
        if (query.Length == 0) ApplyFilter();
        else searchDelay.Start();
    }

    public bool ShowsMod(InstalledMod mod) => Order.Items.Contains(mod);

    public void RevealMod(InstalledMod mod)
    {
        searchDelay.Stop();
        ApplyFilter();
        if (!Order.Items.Contains(mod)) return;
        Order.SelectedItem = mod;
        Order.ScrollIntoView(mod);
    }

    public void SetProfileFilter(ProfileItem? item)
    {
        if (profileFilter is not null) profileFilter.PropertyChanged -= OnProfileFilterChanged;
        profileFilter = item;
        if (profileFilter is not null) profileFilter.PropertyChanged += OnProfileFilterChanged;
        if (item is not null)
        {
            query = "";
            searchDelay.Stop();
        }
        UpdateFilterControls();
        ApplyFilter();
    }

    public void ClearProfileFilter(ProfileItem item)
    {
        if (profileFilter == item) SetProfileFilter(null);
    }

    void OnClearProfileFilter(object sender, RoutedEventArgs e) => SetProfileFilter(null);

    void OnProfileFilterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ProfileItem.Profile)) return;
        UpdateFilterControls();
        ApplyFilter();
    }

    void OnHideOff(object sender, RoutedEventArgs e)
    {
        Library.Settings.ModStatusFilter = HideOff.IsChecked == true ? InstalledStatusFilter.On : InstalledStatusFilter.All;
        SaveFilters();
    }

    void OnFilters(object sender, RoutedEventArgs e)
    {
        UpdateFilterControls();
        if (FiltersButton.ContextMenu is not { } menu) return;
        menu.PlacementTarget = FiltersButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    void OnStatusFilter(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && Enum.TryParse<InstalledStatusFilter>(tag, out var filter))
            Library.Settings.ModStatusFilter = filter;
        e.Handled = true;
        SaveFilters();
    }

    void OnSourceFilter(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && Enum.TryParse<InstalledSourceFilter>(tag, out var filter))
            Library.Settings.ModSourceFilter = filter;
        e.Handled = true;
        SaveFilters();
    }

    void OnClearFilters(object sender, RoutedEventArgs e)
    {
        Library.Settings.ModStatusFilter = InstalledStatusFilter.All;
        Library.Settings.ModSourceFilter = InstalledSourceFilter.All;
        if (profileFilter is not null) profileFilter.PropertyChanged -= OnProfileFilterChanged;
        profileFilter = null;
        SaveFilters();
    }

    void SaveFilters()
    {
        Library.Settings.HideSwitchedOff = StatusFilter == InstalledStatusFilter.On;
        Library.Settings.Save();
        UpdateFilterControls();
        ApplyFilter();
    }

    public void RefreshLanguage()
    {
        if (DataContext is Library library) library.RefreshInstalledLanguage();
        UpdateFilterControls();
        UpdateFilterHint();
    }

    void UpdateFilterControls()
    {
        HideOff.IsEnabled = FiltersButton.IsEnabled = query.Length == 0;
        ClearFiltersButton.Visibility = HasFilters ? Visibility.Visible : Visibility.Collapsed;
        ProfileFilterButton.Visibility = profileFilter is null ? Visibility.Collapsed : Visibility.Visible;
        ProfileFilterButton.Content = profileFilter is null ? null
            : $"{AppLanguage.Text("Profile")}: {profileFilter.Name}{(query.Length > 0 ? $" ({AppLanguage.Text("Paused").ToLowerInvariant()})" : "")}  ×";
        HideOff.IsChecked = StatusFilter == InstalledStatusFilter.On;
        foreach (var item in new[] { StatusAll, StatusOn, StatusOff, StatusHidden }) item.IsChecked = (string)item.Tag == StatusFilter.ToString();
        foreach (var item in new[] { SourceAll, SourceLocal, SourceWorkshop, SourceMissing }) item.IsChecked = (string)item.Tag == SourceFilter.ToString();
        var labels = new List<string>();
        if (StatusFilter != InstalledStatusFilter.All) labels.Add(AppLanguage.Text(StatusFilter.ToString()));
        if (SourceFilter != InstalledSourceFilter.All) labels.Add(AppLanguage.Text(SourceFilter == InstalledSourceFilter.Local ? "Local" : SourceFilter.ToString()));
        if (profileFilter is not null) labels.Add($"{AppLanguage.Text("Profile")}: {profileFilter.Name}");
        ClearProfileFilterMenu.Visibility = profileFilter is null ? Visibility.Collapsed : Visibility.Visible;
        ClearProfileFilterMenu.ToolTip = profileFilter?.Name;

        var filters = AppLanguage.Text("Filters");
        var summary = labels.Count == 0 ? filters : filters + ": " + string.Join(" · ", labels);
        FiltersLabel.Text = query.Length > 0 ? AppLanguage.Text("Filters paused for search") : summary;
        FiltersButton.ToolTip = labels.Count == 0 ? AppLanguage.Text("Filter this view by status, source, or saved profile.") : summary;
    }

    void ApplyFilter()
    {
        if (drag is not null || (searchDelay.IsEnabled && query.Length > 0)) return;
        if (filterRefresh?.Status == DispatcherOperationStatus.Pending) filterRefresh.Abort();

        var text = query;
        var status = StatusFilter;
        var source = SourceFilter;
        var keys = text.Length == 0 && profileFilter is not null
            ? ProfileStore.Resolve(Library.Installed.Where(m => m.Source != ModSource.Missing).Select(m => m.Key),
                profileFilter.Profile.Mods).On.ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;
        if (Filtering)
        {
            Order.Items.Filter = item => item is InstalledMod mod
                && (keys is null || mod.Source != ModSource.Missing && keys.Contains(mod.Key))
                && InstalledFilters.Matches(mod.Enabled, mod.Source, status, source, text, mod.Name, mod.Key, mod.IsHidden);
        }
        else if (Order.Items.Filter is not null) Order.Items.Filter = null;

        UpdateFilterHint();
    }

    void UpdateFilterHint()
    {
        if (DataContext is not Flotilla.Library || searchDelay.IsEnabled || drag is not null) return;
        var text = query;
        Hint.Text = Filtering
            ? text.Length > 0 ? string.Format(AppLanguage.Text("{0} matches across all installed mods. Filters are paused."), Order.Items.Count)
                : string.Format(AppLanguage.Text("{0} of {1} mods shown. Filters only change this view."), Order.Items.Count, Library.Installed.Count)
            : Library.Installed.Count > 1 ? AppLanguage.Text("Loads top to bottom. The lower mod wins when two change the same thing.") : "";

        var none = Order.Items.Count == 0 && Library.Installed.Count > 0;
        NoMatchTitle.Text = Themes.Heading(text.Length > 0 ? string.Format(AppLanguage.Text("No installed mod matches “{0}”"), text) : AppLanguage.Text("No mods match these filters"));
        NoMatchText.Text = text.Length > 0 ? AppLanguage.Text("Search checks every installed mod. Try another name or ID, or clear the search.")
            : AppLanguage.Text("Choose Filters > Show all mods to clear filters.");
        NoMatch.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
    }

    void OnToggle(object sender, RoutedEventArgs e) => Library.Save();

    void OnModState(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: InstalledMod mod, Tag: string tag } && Enum.TryParse<ModActivation>(tag, out var state))
        {
            if (mod.CopyConflict is not null) ChooseLocalCopy(mod, state);
            else Library.SetActivation(mod, state);
        }
    }

    void OnFix(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is not { } mod) return;
        if (mod.CopyConflict is not null) ChooseLocalCopy(mod);
        else Library.Fix(mod);
    }

    void ChooseLocalCopy(InstalledMod mod, ModActivation? requested = null)
    {
        if (mod.CopyConflict is not { } conflict) return;
        var dialog = new LocalCopyConflictWindow(conflict) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) Library.ResolveLocalCopy(mod, dialog.RestoreHidden, requested);
    }

    void OnOpenLog(object sender, RoutedEventArgs e)
    {
        if (System.IO.File.Exists(Paths.GameLog)) Shell.Open(Paths.GameLog);
        else Library.Status.Say("There's no game log yet. UBOAT writes one when it runs.");
    }

    void OnToggleAll(object sender, RoutedEventArgs e) => Library.ToggleAll();

    void OnDisableAll(object sender, RoutedEventArgs e) => Library.DisableAllMods();
    void OnHideAll(object sender, RoutedEventArgs e) => Library.HideAllMods();
    void OnTurnOnAll(object sender, RoutedEventArgs e) => Library.TurnOnAllMods();

    async void OnDeleteAll(object sender, RoutedEventArgs e)
    {
        if (Library.Busy) { Library.Status.Warn("Wait for the current mod operation to finish."); return; }
        if (Library.GameIsRunning()) { Library.Status.Warn(AppLanguage.Text("Close UBOAT and its launcher before removing mods.")); return; }
        var targets = Library.Installed.Select(m => m.Folder).ToList();
        if (targets.Count == 0) { Library.Status.Say("There are no mods to delete."); return; }
        var steam = targets.Count(m => m.Source == ModSource.Steam);
        var managed = Library.ManagedDownloadIds();
        var conflicts = Library.Installed.Where(mod => mod.CopyConflict is not null).Select(mod => mod.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var kept = targets.Where(m => !BulkModRemoval.CanRemove(m, managed, conflicts)).ToList();
        var downloads = targets.Count(m => m.Source == ModSource.Download && BulkModRemoval.CanRemove(m, managed, conflicts));
        var missing = targets.Count(m => m.Source == ModSource.Missing);
        var owner = Window.GetWindow(this);
        if (steam + downloads + missing == 0)
        {
            new BulkRemovalWindow("Only protected local mods remain. Manually installed mods and downloads without Flotilla records are kept. Nothing was changed.", kept, false, OpenLocalModsFromReport) { Owner = owner }.ShowDialog();
            return;
        }
        var warning = $"Delete all managed mods and missing entries, including disabled mods and mods hidden by search/filter?\n\n" +
            $"• Unsubscribe from {steam} Steam Workshop mods. Steam will remove their files. Unlisted/private mods may not be available to subscribe to again.\n" +
            $"• Move {downloads} recorded Flotilla downloads to the Recycle Bin. This includes any manual edits inside those recorded download folders.\n" +
            $"• Remove {missing} missing-mod entries.\n" +
            $"• KEEP all {kept.Count} protected local mods listed below: manually installed mods and downloads without Flotilla records. Their files and enabled/disabled states stay as they are.\n\n" +
            "Profiles, settings/data-only folders and update backups are also kept. A list backup is made first; it is NOT a backup of mod files. " +
            "This also affects regular Flotilla because both versions use the same game files and Steam account.\n\n" +
            "Cancel keeps everything. Delete managed mods proceeds with the removable entries only.";
        if (new BulkRemovalWindow(warning, kept, true, OpenLocalModsFromReport) { Owner = owner }.ShowDialog() != true) return;
        var enabled = owner.IsEnabled;
        string? result = null;
        try
        {
            owner.IsEnabled = false;
            result = await Library.DeleteAllModsAsync(targets, managed, conflicts);
        }
        finally { owner.IsEnabled = enabled; }
        if (result is not null)
            new BulkRemovalWindow(result, Library.Installed.Where(m => m.CopyConflict is not null || !BulkModRemoval.CanRemove(m.Folder, managed)).Select(m => m.Folder).ToList(), false, OpenLocalModsFromReport) { Owner = owner }.ShowDialog();
    }

    static void OpenLocalModsFromReport()
    {
        if (!System.IO.Directory.Exists(Paths.Mods))
            throw new System.IO.IOException("The configured folder does not exist: " + Paths.Mods);
        if (!Shell.Open(Paths.Mods))
            throw new System.IO.IOException("Windows could not open: " + Paths.Mods);
    }

    void OnBestOrder(object sender, RoutedEventArgs e) => BestOrderRequested?.Invoke();

    static InstalledMod? ModOf(object sender) => ((FrameworkElement)sender).DataContext as InstalledMod;

    async void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source || Visuals.Ancestor<ButtonBase>(source) is not null
            || Visuals.Ancestor<TextBox>(source) is not null) return;
        if (Visuals.Ancestor<ListBoxItem>(source)?.DataContext is InstalledMod mod) await OpenInstalledPageAsync(mod);
    }

    async void OnOpenPage(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is { } mod) await OpenInstalledPageAsync(mod);
    }

    async Task OpenInstalledPageAsync(InstalledMod mod)
    {
        if (mod.WorkshopId is not { } id) return;
        if ((mod.Tile ?? await Library.TileForAsync(id)) is { } tile)
        {
            mod.Tile = tile;
            OpenRequested?.Invoke(tile);
            return;
        }

        Library.Status.Say("Steam did not provide details for Flotilla. Opening the page in Steam.");
        Shell.OpenInSteam(id);
    }

    void OnOpenModFolder(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is { Folder.Path: { } path }) Shell.Open(path);
    }

    async void OnRecoveredCopies(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is not { HasRecoveryMenu: true } mod) return;
        IReadOnlyList<RecoveredModCopy> copies;
        try { copies = Library.RecoveredCopies(mod); }
        catch (Exception e2) when (e2 is System.IO.IOException or UnauthorizedAccessException)
        {
            Library.Status.Warn(string.Format(AppLanguage.Text("Could not read the recovered copies: {0}"), e2.Message));
            return;
        }
        var dialog = new RecoveredCopiesWindow(mod.Name, copies, mod.Source == ModSource.Steam,
            () => Library.SaveCurrentCopyAsync(mod), () => Library.RecoveredCopies(mod), Library) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.SelectedCopy is not { } selected) return;
        if (selected.WorkshopId is not null) await Library.RestoreWorkshopCopyAsync(selected);
        else await Library.RestoreRecoveredCopyAsync(mod, selected);
    }

    async void OnAllRecoveredCopies(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<RecoveredModCopy> copies;
        try { copies = Library.AllRecoveredCopies(); }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            Library.Status.Warn(string.Format(AppLanguage.Text("Could not read the recovered copies: {0}"), error.Message));
            return;
        }
        var dialog = new RecoveredCopiesWindow(AppLanguage.Text("Recovered Copies"), copies,
            reload: Library.AllRecoveredCopies, library: Library, showNames: true)
        { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.SelectedCopy is not { } selected) return;
        if (selected.WorkshopId is not null)
        {
            await Library.RestoreWorkshopCopyAsync(selected);
            return;
        }
        var key = System.IO.Path.GetFileName(selected.Path);
        var local = Library.Installed.FirstOrDefault(mod => mod.IsLocalCopy && mod.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (local is not null) await Library.RestoreRecoveredCopyAsync(local, selected);
        else Library.Status.Warn(AppLanguage.Text("Install the local mod before restoring one of its recovered copies."));
    }

    void OnBackUpMods(object sender, RoutedEventArgs e) =>
        new BulkBackupWindow(Library) { Owner = Window.GetWindow(this) }.ShowDialog();

    void OnOpenWorkshop(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is { WorkshopId: { } id }) Shell.OpenInSteam(id);
    }

    void OnRemoveNow(object sender, RoutedEventArgs e) => OnRemove(sender, e);

    void OnBrowse(object sender, RoutedEventArgs e) => BrowseRequested?.Invoke();

    void OnOpenFolder(object sender, RoutedEventArgs e) => Library.OpenModsFolder();
    void OnOpenWorkshopFolder(object sender, RoutedEventArgs e) => Library.OpenWorkshopFolder();
    void OnOpenHiddenFolder(object sender, RoutedEventArgs e) => Library.OpenHiddenModsFolder();
    void OnOpenRecoveredFolder(object sender, RoutedEventArgs e) => Library.OpenRecoveredModsFolder();

    void OnUpdateAll(object sender, RoutedEventArgs e) => Library.UpdateAll();

    const string ListFilter = "Mod lists (*.txt)|*.txt|All files (*.*)|*.*";

    void OnReviewUnresolved(object sender, RoutedEventArgs e) => Library.ReviewUnresolvedImports();


    async void OnRepairWorkshop(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this),
            "Subscribe through Steam for active Workshop mods downloaded locally by Flotilla? " +
            "The active list changes only after every Workshop copy is verified. Local files are kept, " +
            "and a backup is saved before switching. Steam uses current versions.",
            "Repair active Workshop installs", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            await Library.RepairActiveWorkshopInstallsAsync();
    }

    void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export mods", Filter = ListFilter, FileName = "UBOAT mods.txt" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Library.Export(dialog.FileName);
    }

    async void OnImport(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Import mods", Filter = ListFilter };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) await Library.ImportAsync(dialog.FileName);
    }

    void OnUpdate(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is InstalledMod { Tile: { } } mod) UpdateRequested?.Invoke(mod);
    }

    void OnMoveTop(object sender, RoutedEventArgs e) => MoveTo(sender, 0);

    void OnMoveBottom(object sender, RoutedEventArgs e) => MoveTo(sender, int.MaxValue);

    void OnMoveToPosition(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is not { } mod) return;
        if (Order.ItemContainerGenerator.ContainerFromItem(mod) is ListBoxItem row && Visuals.Find<TextBox>(row) is { } entry)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                entry.Focus();
                entry.SelectAll();
            });
    }

    void OnPositionClick(object sender, MouseButtonEventArgs e)
    {
        var entry = (TextBox)sender;
        if (entry.IsKeyboardFocused) return;
        entry.Focus();
        e.Handled = true;
    }

    void OnPositionFocus(object sender, KeyboardFocusChangedEventArgs e) => ((TextBox)sender).SelectAll();

    void OnPositionBlur(object sender, KeyboardFocusChangedEventArgs e) =>
        ((TextBox)sender).GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();

    void OnPositionKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;
        var entry = (TextBox)sender;
        if (e.Key == Key.Enter && ModOf(entry) is { } mod)
        {
            if (!int.TryParse(entry.Text, out var target) || target < 1 || target > Library.Installed.Count)
            {
                Library.Status.Warn($"Enter a whole number from 1 to {Library.Installed.Count}.");
                entry.SelectAll();
                return;
            }
            Library.Move(mod, target - 1);
        }
        entry.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
        Order.Focus();
    }

    void MoveTo(object sender, int index)
    {
        if (((FrameworkElement)sender).DataContext is InstalledMod mod) Library.Move(mod, index);
    }

    async void OnRemove(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not InstalledMod mod) return;

        if (mod.Source == ModSource.Steam)
        {
            if (mod.WorkshopId is > 0 and var id) await ConfirmWorkshopRemovalAsync(id, mod.Name);
            return;
        }

        if (mod.Confirming || mod.Source == ModSource.Missing)
        {
            mod.Confirming = false;
            Library.Remove(mod);
            return;
        }

        mod.Confirming = true;
        await Task.Delay(TimeSpan.FromSeconds(4));
        mod.Confirming = false;
    }

    public async Task ConfirmWorkshopRemovalAsync(ulong id, string name)
    {
        if (!CanStartRemoval() || !Library.CanUnsubscribeWorkshop(id)) return;
        var account = SteamLibrary.CollectionAccount();
        if (MessageBox.Show(Window.GetWindow(this),
            string.Format(AppLanguage.Text("Unsubscribe from {0}? Steam will remove its Workshop files. You may need access to subscribe again if it's private or unlisted."), name),
            AppLanguage.Text("Uninstall Workshop mod"), MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK)
            await Library.RemoveWorkshopAsync(id, name, account);
    }

    public async Task ConfirmManagedDownloadRemovalAsync(ulong id)
    {
        if (!CanStartRemoval() || Library.ManagedDownloadForDetails(id) is not { } mod) return;
        if (MessageBox.Show(Window.GetWindow(this),
            string.Format(AppLanguage.Text("Uninstall the local download of {0}? Its mod folder will go to the Recycle Bin."), mod.Name),
            AppLanguage.Text("Uninstall"), MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK)
            await Library.RemoveManagedDownloadFromDetailsAsync(mod);
    }

    bool CanStartRemoval()
    {
        if (Library.Busy) { Library.Status.Warn(AppLanguage.Text("Wait for the current mod operation to finish.")); return false; }
        if (!Library.GameIsRunning()) return true;
        Library.Status.Warn(AppLanguage.Text("Close UBOAT and its launcher before removing mods."));
        return false;
    }

    void OnListKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.System || Order.SelectedItem is not InstalledMod mod
            || e.OriginalSource is DependencyObject source && Visuals.Ancestor<TextBox>(source) is not null) return;

        var index = Order.Items.IndexOf(mod);
        var target = e.SystemKey switch
        {
            Key.Up => index - 1,
            Key.Down => index + 1,
            Key.Home => 0,
            Key.End => Order.Items.Count - 1,
            _ => -1,
        };
        if (target < 0 || target >= Order.Items.Count) return;

        Library.Move(mod, FullListIndexAt(target));
        Order.SelectedItem = mod;
        (Order.ItemContainerGenerator.ContainerFromItem(mod) as ListBoxItem)?.Focus();
        e.Handled = true;
    }

    sealed class Drag(InstalledMod mod, ListBoxItem item, int from, double step, double startY)
    {
        public InstalledMod Mod { get; } = mod;
        public ListBoxItem Item { get; } = item;
        public int From { get; } = from;
        public double Step { get; } = step;
        public double StartY { get; } = startY;
        public int Target { get; set; } = from;
        public bool Settling { get; set; }
    }

    void OnRowVirtualizing(object sender, CleanUpVirtualizedItemEventArgs e)
    {
        if (ReferenceEquals(e.Value, pressed) || ReferenceEquals(e.UIElement, drag?.Item))
            e.Cancel = true;
    }

    void OnGripDown(object sender, MouseButtonEventArgs e)
    {
        if (drag is not null) return;
        Order.Focus();
        var grip = (FrameworkElement)sender;
        pressed = grip.DataContext as InstalledMod;
        pressedAt = e.GetPosition(Order);
        grip.CaptureMouse();
        e.Handled = true;
    }

    void OnGripMove(object sender, MouseEventArgs e)
    {
        if (drag is { Settling: false })
        {
            Follow();
            return;
        }
        if (pressed is null || drag is not null) return;
        if (Math.Abs(e.GetPosition(Order).Y - pressedAt.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var mod = pressed;
        pressed = null;
        Lift(mod);
    }

    void OnGripUp(object sender, MouseButtonEventArgs e) => ((UIElement)sender).ReleaseMouseCapture();

    void OnGripLost(object sender, MouseEventArgs e)
    {
        pressed = null;
        Settle();
    }

    double PointerY() => Mouse.GetPosition(Order).Y + (scroller?.VerticalOffset ?? 0);

    void Lift(InstalledMod mod)
    {
        scroller ??= Visuals.Find<ScrollViewer>(Order);
        var from = Order.Items.IndexOf(mod);
        if (from < 0 || Order.ItemContainerGenerator.ContainerFromItem(mod) is not ListBoxItem item) return;

        drag = new Drag(mod, item, from, item.ActualHeight + item.Margin.Top + item.Margin.Bottom, PointerY());
        Panel.SetZIndex(item, 1);
        item.RenderTransform = new TranslateTransform();
        item.Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = 0.45, Color = Colors.Black };
        edgeScroll.Start();
    }

    void Follow()
    {
        if (drag is not { } d) return;

        var last = Order.Items.Count - 1;
        if (last < 0) return;
        var offset = Math.Clamp(PointerY() - d.StartY, -d.From * d.Step, (last - d.From) * d.Step);
        ((TranslateTransform)d.Item.RenderTransform).Y = offset;

        var target = Math.Clamp((int)Math.Round(d.From + offset / d.Step), 0, last);
        d.Target = target;

        for (var i = 0; i <= last; i++)
        {
            if (i == d.From || Order.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem row) continue;

            var shift = i > d.From && i <= target ? -d.Step
                : i < d.From && i >= target ? d.Step
                : 0;
            if (row.RenderTransform is not TranslateTransform slide)
            {
                if (shift == 0) continue;
                row.RenderTransform = slide = new TranslateTransform();
            }
            if (!Equals(slide.GetAnimationBaseValue(TranslateTransform.YProperty), shift))
            {
                var previous = slide.Y;
                slide.Y = shift;
                slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(previous, shift, SlideTime)
                { EasingFunction = Ease, FillBehavior = FillBehavior.Stop });
            }
        }
    }

    void EdgeScroll()
    {
        if (drag is not { Settling: false } || scroller is null) return;

        var y = Mouse.GetPosition(Order).Y;
        var speed = y < ScrollZone ? -ScrollSpeed : y > Order.ActualHeight - ScrollZone ? ScrollSpeed : 0;
        if (speed == 0) return;

        scroller.ScrollToVerticalOffset(scroller.VerticalOffset + speed);
        scroller.UpdateLayout();
        Follow();
    }

    void Settle()
    {
        if (drag is not { Settling: false } d) return;

        d.Settling = true;
        edgeScroll.Stop();
        var place = new DoubleAnimation((d.Target - d.From) * d.Step, SlideTime) { EasingFunction = Ease };
        place.Completed += (_, _) => Place(d);
        d.Item.RenderTransform.BeginAnimation(TranslateTransform.YProperty, place);
    }

    int FullListIndexAt(int visibleIndex) =>
        visibleIndex >= 0 && visibleIndex < Order.Items.Count && Order.Items[visibleIndex] is InstalledMod target
            ? Library.Installed.IndexOf(target)
            : -1;

    void Place(Drag d)
    {
        foreach (var mod in Library.Installed)
        {
            if (Order.ItemContainerGenerator.ContainerFromItem(mod) is not ListBoxItem row) continue;
            row.RenderTransform = Transform.Identity;
            row.Effect = null;
            Panel.SetZIndex(row, 0);
        }
        var target = d.Target != d.From ? FullListIndexAt(d.Target) : -1;
        drag = null;

        if (target >= 0) Library.Move(d.Mod, target);
        ApplyFilter();
    }
}

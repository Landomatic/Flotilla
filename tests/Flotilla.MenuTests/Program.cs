using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using Flotilla.Mods;
using Flotilla.UI;
using Flotilla.Views;

var passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception(name); passed++; Console.WriteLine("ok " + name); }
Exception? failure = null;
var thread = new Thread(() =>
{
    try
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var part in new[] { "Sonar", "Icons", "Controls" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri($"pack://application:,,,/{typeof(InstalledView).Assembly.GetName().Name};component/Theme/{part}.xaml") });
        var parent = new MenuItem { Header = "Status", Style = (Style)app.FindResource(typeof(MenuItem)) };
        parent.Items.Add(new MenuItem { Header = "All" });
        parent.Measure(new Size(300, 80));
        parent.ApplyTemplate();
        var popup = parent.Template.FindName("PART_Popup", parent) as Popup;
        Check(popup is not null, "theme provides the submenu popup missing in the recorded failure");
        Check(popup!.Placement == PlacementMode.Right, "submenu opens beside its parent item");
        Check(popup.Child is Border { Child: ScrollViewer { Content: ItemsPresenter } }, "submenu presents the actual child choices");
        Check(((Path)parent.Template.FindName("SubmenuArrow", parent)).Visibility == Visibility.Visible, "submenu headers show a visible arrow");
        var leaf = new MenuItem { Header = "On", IsCheckable = true, Style = parent.Style };
        leaf.Measure(new Size(300, 80)); leaf.ApplyTemplate();
        var check = (Path)leaf.Template.FindName("CheckMark", leaf);
        Check(check.Visibility == Visibility.Collapsed, "unchecked choices have no selection mark");
        leaf.IsChecked = true;
        Check(check.Visibility == Visibility.Visible, "selected choices render their checkmark");
        leaf.IsChecked = false;
        Check(check.Visibility == Visibility.Collapsed, "deselecting a choice clears its mark");
        Check(((Path)leaf.Template.FindName("SubmenuArrow", leaf)).Visibility == Visibility.Collapsed, "leaf choices do not show a false submenu arrow");
        Check(!popup.IsOpen, "constructing the template does not open menus or modify the active setup");
        var view = new InstalledView();
        var statusOption = (MenuItem)view.FindName("StatusHidden");
        Check(AppLanguage.Languages.Count == 14 && (string)statusOption.Header == "Hidden", "all 14 languages are registered and English is the default");
        foreach (var language in AppLanguage.Languages.Where(language => language.Code != "en"))
        {
            AppLanguage.Current.Select(language.Code);
            Check(AppLanguage.Text("Search mods") != "Search mods"
                && (string)statusOption.Header == AppLanguage.Text("Hidden"), $"{language.Code} translates search and updates a real WPF menu");
            var prompt = AppLanguage.Text("Delete {0}?");
            Check(string.Format(prompt, "Fixture 01").Contains("Fixture 01"), $"{language.Code} preserves names in localized confirmations");
        }
        AppLanguage.Current.Select("unknown-test-language");
        Check(AppLanguage.Current.Code == "en" && (string)statusOption.Header == "Hidden", "unknown locale safely falls back to English");
        var updatePrompt = typeof(Flotilla.MainWindow).GetMethod("UpdatePrompt",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        const string releaseNotes = "Release notes from GitHub.";
        var updateFixture = new Flotilla.Update("1.99.4.1", releaseNotes, "", "", 0, null);
        foreach (var language in AppLanguage.Languages.Where(language => language.Code != "en"))
        {
            AppLanguage.Current.Select(language.Code);
            var direct = ((string Title, string Body))updatePrompt.Invoke(null, [updateFixture, "1.99.4", true])!;
            var manual = ((string Title, string Body))updatePrompt.Invoke(null, [updateFixture, "1.99.4", false])!;
            Check(direct.Title.Contains("1.99.4.1") && direct.Title != "Flotilla 1.99.4.1 is available"
                && direct.Body.Contains("1.99.4") && direct.Body.EndsWith(releaseNotes)
                && manual.Body.Contains(AppLanguage.Text("This copy needs a manual update. Open the download page to get it."))
                && direct.Body != manual.Body && AppLanguage.Text("Update now") != "Update now"
                && AppLanguage.Text("Not now") != "Not now",
                $"{language.Code} translates both updater prompts and preserves versions and release notes");
        }
        AppLanguage.Current.Select("de");
        var popupSummaryFixture = Flotilla.Updater.Parse("""
            {"tag_name":"v1.99.6","body":"Full notes from GitHub.\n<!-- flotilla-popup\n{\"en\":\"Short summary.\",\"de\":\"Kurze Zusammenfassung.\"}\n-->","assets":[{"name":"Flotilla.exe","size":100}]}
            """)!;
        var germanSummary = ((string Title, string Body))updatePrompt.Invoke(null, [popupSummaryFixture, "1.99.5.1", true])!;
        AppLanguage.Current.Select("fr");
        var englishSummary = ((string Title, string Body))updatePrompt.Invoke(null, [popupSummaryFixture, "1.99.5.1", true])!;
        Check(germanSummary.Body.Contains("Neuigkeiten\nKurze Zusammenfassung.")
            && englishSummary.Body.Contains("Nouveautés (en anglais)\nShort summary.")
            && !germanSummary.Body.Contains("Full notes from GitHub."),
            "the updater popup shows the selected summary or explicitly labels the English fallback");
        AppLanguage.Current.Select("en");
        AppLanguage.Current.Select("de");
        var orderFiles = new HashSet<string>();
        var localizedOrder = LoadOrder.Best(
            [new("patch", "Sea Spray Plus", "", 2, [1], orderFiles, false),
             new("base", "Hull Pitch", "", 1, [], orderFiles, false)], AppLanguage.Text);
        Check(localizedOrder.Order.SequenceEqual(["base", "patch"])
            && localizedOrder.Reasons["base"] == "Wird von Sea Spray Plus benötigt"
            && AppLanguage.Text("Use this order") == "Diese Reihenfolge verwenden",
            "Best Load Order localizes its explanations and action while preserving mod names and order");
        AppLanguage.Current.Select("en");

        var settingsView = new SettingsView();
        Check(settingsView.FindName("WorkshopFolderButton") is Button { IsEnabled: true }, "Folders exposes a usable Workshop shortcut");
        var creditsView = new CreditsView();
        var creditsVersion = (TextBlock)creditsView.FindName("VersionText");
        var creditsEnglish = creditsVersion.Text;
        var settingsVersion = (TextBlock)settingsView.FindName("VersionText");
        Check(creditsEnglish == "Flotilla version " + Flotilla.Updater.Current && settingsVersion.Text == creditsEnglish,
            "Credits and Settings explicitly show the running Flotilla version");
        const string settingsLabel = "Install Workshop mods as Steam subscriptions";
        var subscriptionSwitch = (ToggleButton)settingsView.FindName("SteamSubscriptionToggle");
        var backupHint = (TextBlock)settingsView.FindName("SubscriptionBackupHint");
        subscriptionSwitch.IsChecked = true;
        var steamBackupEnglish = backupHint.Text;
        subscriptionSwitch.IsChecked = false;
        var localBackupEnglish = backupHint.Text;
        Check(steamBackupEnglish.StartsWith("Backups with this ON:") && localBackupEnglish.StartsWith("Backups with this OFF:"),
            "the Settings backup hint reflects both subscription modes");
        foreach (var language in AppLanguage.Languages.Where(language => language.Code != "en"))
        {
            AppLanguage.Current.Select(language.Code);
            settingsView.RefreshLanguage();
            creditsView.RefreshLanguage();
            subscriptionSwitch.IsChecked = true;
            var steamBackup = backupHint.Text;
            subscriptionSwitch.IsChecked = false;
            Check(System.Windows.Automation.AutomationProperties.GetName(subscriptionSwitch) == AppLanguage.Text(settingsLabel)
                && AppLanguage.Text(settingsLabel) != settingsLabel
                && steamBackup == AppLanguage.Text(steamBackupEnglish) && steamBackup != steamBackupEnglish
                && backupHint.Text == AppLanguage.Text(localBackupEnglish) && backupHint.Text != localBackupEnglish
                && creditsVersion.Text != creditsEnglish
                && creditsVersion.Text == settingsVersion.Text && creditsVersion.Text.Contains(Flotilla.Updater.Current),
                $"{language.Code} localizes Settings and refreshes the version in both views");
        }
        AppLanguage.Current.Select("en");
        var creatorTile = new ModTile(new Flotilla.Steam.WorkshopItem(3342143865, "Fixture communications", "", "", 0, DateTime.UtcNow, DateTime.UtcNow, 0, ["Radio"], Creator: 1));
        var star = new ToggleButton { Style = (Style)app.FindResource("StarToggle") };
        star.Measure(new Size(30, 30));
        star.ApplyTemplate();
        creatorTile.ShowVotes(new Flotilla.VoteCount(3, 1), null);
        const string addFavourite = "Add to favourites";
        const string removeFavourite = "Remove from favourites";
        var englishVoteTip = creatorTile.VoteSummary;
        Check(Equals(star.ToolTip, addFavourite), "unclicked favourite star displays its default hover text");
        foreach (var language in AppLanguage.Languages.Where(language => language.Code != "en"))
        {
            AppLanguage.Current.Select(language.Code);
            star.IsChecked = false;
            Check(Equals(star.ToolTip, AppLanguage.Text(addFavourite)) && !Equals(star.ToolTip, addFavourite),
                $"{language.Code} translates the favourite star's add tooltip");
            star.IsChecked = true;
            Check(Equals(star.ToolTip, AppLanguage.Text(removeFavourite)) && !Equals(star.ToolTip, removeFavourite)
                && creatorTile.VoteSummary != englishVoteTip && creatorTile.VoteSummary.Contains("75"),
                $"{language.Code} translates the remove tooltip and preserves the vote percentage");
        }
        AppLanguage.Current.Select("en");
        creatorTile.ShowCreators([new(1, "MaGlas"), new(2, "Landomatic")]);
        var modPage = new ModPage { DataContext = creatorTile };
        modPage.Measure(new Size(1000, 800)); modPage.Arrange(new Rect(0, 0, 1000, 800)); modPage.UpdateLayout();
        var creatorNames = (ItemsControl)modPage.FindName("CreatorNames");
        Check(creatorNames.Items.Count == 2 && ((Flotilla.Steam.WorkshopCreator)creatorNames.Items[1]).Separator == ", ",
            "actual mod page binds both creators with a comma before the collaborator");
        Flotilla.Steam.WorkshopCreator? clickedCreator = null;
        modPage.AuthorRequested += person => clickedCreator = person;
        var collaboratorButton = new Button { DataContext = creatorTile.Creators[1] };
        typeof(ModPage).GetMethod("OnAuthor", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(modPage, [collaboratorButton, new RoutedEventArgs()]);
        Check(clickedCreator?.Name == "Landomatic" && clickedCreator.Id == 2, "mod-page collaborator action selects that person's identity");
        var browseView = new WorkshopView();
        var section = (DataTemplate)browseView.Resources[new DataTemplateKey(typeof(SectionRow))];
        var sortPanel = ((Grid)section.LoadContent()).Children.OfType<WrapPanel>().Single();
        var sortButtons = sortPanel.Children.OfType<RadioButton>().ToArray();
        var activationMessage = typeof(Flotilla.Library).GetMethod("ActivationMessage",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var hero = new HeroRow([creatorTile], featured: true);
        creatorTile.Settle(subscribed: true, installed: true, outdated: false);
        var englishToast = (string)activationMessage.Invoke(null, [ModSource.Steam, ModActivation.Off])!;
        var backText = (TextBlock)modPage.FindName("BackText");
        foreach (var language in AppLanguage.Languages.Where(language => language.Code != "en"))
        {
            AppLanguage.Current.Select(language.Code);
            modPage.RefreshLanguage();
            var toast = (string)activationMessage.Invoke(null, [ModSource.Steam, ModActivation.Off])!;
            Check(sortButtons.Select(button => button.Content).SequenceEqual(
                    new[] { "Popular", "Recently updated", "Newest", "Name" }.Select(AppLanguage.Text))
                && hero.Label == AppLanguage.Text("Featured") && hero.Label != "Featured"
                && backText.Text == AppLanguage.Text("Browse") && backText.Text != "Browse"
                && creatorTile.Action == AppLanguage.Text("Installed through Steam") && creatorTile.Action != "Installed through Steam"
                && toast != englishToast && toast.Contains(AppLanguage.Text("Off")),
                $"{language.Code} localizes Browse sorting, Featured, the back caret, Steam install status, and activation feedback");
        }
        AppLanguage.Current.Select("de");
        var card = new Button { Style = (Style)app.FindResource("CardButton"), DataContext = creatorTile };
        card.Measure(new Size(220, 280));
        card.ApplyTemplate();
        var badge = (TextBlock)card.Template.FindName("BadgeText", card);
        modPage.ShowGameVersion("Uboat Expanded 0.9.3");
        var voteQuestion = (TextBlock)modPage.FindName("VoteQuestion");
        var needs = (ItemsControl)modPage.FindName("NeedsList");
        var need = (Button)needs.ItemTemplate.LoadContent();
        need.DataContext = new RequirementRow("Fixture dependency", "Installed, switched off", false, null);
        need.Measure(new Size(280, 40));
        need.Arrange(new Rect(0, 0, 280, 40));
        need.UpdateLayout();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        var needState = (TextBlock)((DockPanel)need.Content).Children[1];
        Check(badge.Text == "Installiert" && creatorTile.Matches("Funk") && creatorTile.Matches("Radio"),
            "Browse translates install badges and matches both translated and original Workshop tags");
        Check(voteQuestion.Text == "Funktioniert der Mod mit Uboat Expanded 0.9.3?",
            $"mod details translates the compatibility question ({voteQuestion.Text})");
        Check(needState.Text == "Installiert, deaktiviert",
            $"mod details translates the dependency status ({needState.Text})");
        AppLanguage.Current.Select("en");
        var order = (ListBox)view.FindName("Order");
        var row = (Grid)order.ItemTemplate.LoadContent();
        var mod = new InstalledMod(new ModFolder("Fixture", ModSource.Local, @"C:\fixture\Fixture", null)) { Enabled = true };
        row.DataContext = mod;
        void Refresh()
        {
            row.Measure(new Size(1000, 72)); row.Arrange(new Rect(0, 0, 1000, 72)); row.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        }
        Refresh();
        var positions = row.Children.OfType<UniformGrid>().Single().Children.OfType<Button>().ToList();
        Check(positions.Select(b => b.Content.ToString()).SequenceEqual(["Hidden", "Off", "On"]), "real row template presents Hidden, Off and On left to right");
        Check(((System.Windows.Media.SolidColorBrush)positions[0].Background).Color == System.Windows.Media.Colors.Black, "left Hidden button is black");
        Check(positions.All(b => Math.Abs(b.ActualWidth - positions[0].ActualWidth) < 0.1 && b.ActualHeight == 28) && positions[0].ActualWidth >= 50,
            "all three positions have equal full-size hit areas with room for Hidden");
        Check(positions.All(b => b.Opacity >= 0.75), "unselected states retain readable contrast");
        var more = (Button)view.FindName("MoreButton");
        Check(more.ContextMenu.Items.OfType<MenuItem>().Select(i => i.Header?.ToString()).Contains("Hide all mods")
            && more.ContextMenu.Items.OfType<MenuItem>().Select(i => i.Header?.ToString()).Contains("Turn on all mods"),
            "More exposes explicit hide-all and turn-on-all actions beside disable-all");
        Check(Equals(positions[1].Background, app.FindResource("Muted")) && Equals(positions[2].Background, app.FindResource("Accent")), "Off and On retain the existing grey and accent colors");
        Check(positions.All(b => Equals(b.ToolTip, "Load this mod when UBOAT starts")), "On selection supplies the current-state tooltip to the whole control");
        mod.Enabled = false; Refresh();
        Check(positions.All(b => Equals(b.ToolTip, "Disable this Mod")) && positions[1].Opacity == 1, "middle selection updates its highlight and tooltip");
        mod.IsHidden = true; Refresh();
        Check(positions.All(b => Equals(b.ToolTip, "Disable and Hide this Mod from the Launcher")) && positions[0].Opacity == 1, "Hidden selection updates the black position and current-state tooltip");
        Check(positions[0].BorderThickness == new Thickness(2) && positions.Skip(1).All(b => b.BorderThickness == new Thickness(0))
            && Equals(positions[0].BorderBrush, app.FindResource("Warn")), "only selected Hidden has a gold ring; unselected options are borderless");
        mod.Enabled = true; Refresh();
        Check(positions[2].Opacity == 1 && !mod.IsHidden, "selecting On clears Hidden in the actual row bindings");
        Check(positions[2].BorderThickness == new Thickness(2) && positions.Take(2).All(b => b.BorderThickness == new Thickness(0))
            && Equals(positions[2].BorderBrush, app.FindResource("Warn")), "gold selection ring moves to On and clears the previous border");
        Check(view.FindName("StatusHidden") is MenuItem { Header: "Hidden" }, "Hidden is selectable in the real status filter menu");
        var pageAction = row.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Open mod page"));
        row.ContextMenu.DataContext = mod;
        Refresh();
        Check(pageAction.Visibility == Visibility.Collapsed, "local mod with no Workshop ID has no mod page action");
        var uncatalogued = new InstalledMod(new ModFolder("steam:3816952138", ModSource.Steam, @"C:\fixture\3816952138", null));
        row.ContextMenu.DataContext = uncatalogued;
        Refresh();
        Check(uncatalogued.Tile is null && pageAction.Visibility == Visibility.Visible, "installed Workshop item exposes the mod page action before catalogue lookup");
        var removeAction = row.ContextMenu.Items.OfType<MenuItem>().Last();
        Check(Equals(removeAction.Header, uncatalogued.RemoveTip), "Workshop removal displays its English label by default");
        foreach (var language in AppLanguage.Languages.Where(language => language.Code != "en"))
        {
            AppLanguage.Current.Select(language.Code);
            Refresh();
            Check(row.ContextMenu.Items.OfType<MenuItem>().All(item => item.Header is string header && header.Length > 0)
                && Equals(removeAction.Header, AppLanguage.Text(uncatalogued.RemoveTip))
                && !Equals(removeAction.Header, uncatalogued.RemoveTip), $"{language.Code} refreshes the Workshop removal label");
        }
        var missing = new InstalledMod(new ModFolder("fixture:missing", ModSource.Missing, "", null));
        row.ContextMenu.DataContext = missing;
        Refresh();
        Check(Equals(removeAction.Header, AppLanguage.Text(missing.RemoveTip)), "a missing mod keeps its own translated removal action");
        row.ContextMenu.DataContext = mod;
        Refresh();
        Check(Equals(removeAction.Header, AppLanguage.Text(mod.RemoveTip)), "a local mod keeps its own translated uninstall action");
        AppLanguage.Current.Select("en");
        Refresh();
        var numberCell = row.Children.OfType<Border>().Single(cell => cell.Child is TextBox { Name: "Number" });
        var positionBox = (TextBox)numberCell.Child;
        var moveAction = numberCell.ContextMenu.Items.OfType<MenuItem>().Single();
        mod.Ordinal = "87";
        row.DataContext = mod;
        Refresh();
        Check(positionBox.Text == "87" && !positionBox.IsReadOnly, "the actual position cell displays an editable row number");
        positionBox.SetCurrentValue(TextBox.TextProperty, "12");
        positionBox.GetBindingExpression(TextBox.TextProperty)!.UpdateTarget();
        Check(mod.Ordinal == "87" && positionBox.Text == "87", "abandoned input restores the saved ordinal");
        Check(row.Children.OfType<Border>().Any(cell => cell.Name == "Grip" && cell.Cursor == System.Windows.Input.Cursors.SizeAll),
            "the reorder grip remains a separate target from the editable number");
        Check(row.ContextMenu.Items.OfType<MenuItem>().Any(item => Equals(item.Header, moveAction.Header)),
            "the row menu offers the same position action");
        row.DataContext = new InstalledMod(ModFolder.Missing("Missing fixture")); Refresh();
        Check(!positions[0].IsEnabled && !positions[2].IsEnabled && positions[1].IsEnabled, "missing mods cannot claim successful hiding or loading");

        ProfilePreviewRow[] savedRows =
        [
            new(1, "Workshop", "steam:123", true, "On", "1"),
            new(2, "Missing", "steam:456", false, "—", "Unknown"),
            new(3, "Local copy", "789", true, "Off", "2"),
            new(4, "Hidden copy", "Parked", true, "Hidden", "3")
        ];
        var fullPreview = new ProfilePreviewWindow("Fixture profile", savedRows, () => { });
        var previewPanel = (DockPanel)fullPreview.Content;
        var fullList = previewPanel.Children.OfType<ListView>().Single();
        Check(fullList.Items.Count == 4 && ((GridView)fullList.View).Columns.Any(column => Equals(column.Header, "Availability")),
            "View Profile keeps saved positions and includes missing entries");
        Check(previewPanel.Children.OfType<StackPanel>().SelectMany(panel => panel.Children.OfType<Button>())
            .Any(button => Equals(button.Content, "Switch to this profile")), "preview keeps an explicit switch action");
        var missingRow = (ProfilePreviewRow)fullList.Items[1];
        Check(missingRow is { Position: 2, Availability: "Missing on this PC", MissingWorkshopId: 456 },
            "missing Workshop placeholder keeps its saved position and ID");
        Check(previewPanel.Children.OfType<StackPanel>().SelectMany(panel => panel.Children.OfType<TextBlock>())
            .Any(label => label.Text == "Installed 3  ·  Missing on this PC 1"), "preview shows an installed and missing count");
        var workshopLink = previewPanel.Children.OfType<StackPanel>().SelectMany(panel => panel.Children.OfType<Button>())
            .Single(button => Equals(button.Content, "View on the Workshop"));
        fullList.SelectedIndex = 1;
        Check(workshopLink.IsEnabled, "selecting a missing Workshop placeholder enables its page link");
        fullList.SelectedIndex = 0;
        Check(!workshopLink.IsEnabled &&
            new ProfilePreviewRow(2, "Missing local", "local folder", false, "—", "—").MissingWorkshopId is null,
            "installed and missing local rows cannot use the missing Workshop shortcut");
        fullList.Measure(new Size(1000, 420));
        fullList.Arrange(new Rect(0, 0, 1000, 420));
        fullList.UpdateLayout();
        var selectedRow = (ListViewItem)fullList.ItemContainerGenerator.ContainerFromIndex(0)!;
        selectedRow.ApplyTemplate();
        var selectedSurface = (Border)selectedRow.Template.FindName("PreviewRowSurface", selectedRow);
        Check(selectedSurface.Child is GridViewRowPresenter { Columns.Count: 6, Content: ProfilePreviewRow { Name: "Workshop" } },
            "the actual styled row renders the profile grid columns and data");
        Check(Equals(selectedRow.Foreground, app.FindResource("Text")) && Equals(selectedSurface.Background, app.FindResource("Ghost")),
            "selected preview rows keep theme text and selection fill");
        fullPreview.Close();
        AppLanguage.Current.Select("de");
        var translatedPreview = new ProfilePreviewWindow("Fixture profile", savedRows, () => { });
        var translatedPanel = (DockPanel)translatedPreview.Content;
        var translatedHeading = translatedPanel.Children.OfType<StackPanel>().First().Children.OfType<TextBlock>().First();
        var translatedColumns = ((GridView)translatedPanel.Children.OfType<ListView>().Single().View).Columns;
        Check(translatedPreview.Title == "Profilvorschau – Fixture profile"
            && translatedHeading.Text == "Gespeicherte Ladereihenfolge für Fixture profile"
            && translatedColumns.Any(column => Equals(column.Header, "Installierte Version"))
            && savedRows[3].LocalizedState == "Ausgeblendet",
            "Profile Preview localizes the window title, saved order heading, columns, and current state");
        translatedPreview.Close();
        AppLanguage.Current.Select("en");
        // Use an in-memory library without importing real profiles or reading Steam.
        var library = (Flotilla.Library)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Flotilla.Library));
        void SetFixtureField(string property, object value) => typeof(Flotilla.Library)
            .GetField($"<{property}>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(library, value);
        var inventory = new System.Collections.ObjectModel.ObservableCollection<InstalledMod>(
            Enumerable.Range(1, 222).Select(i => new InstalledMod(new ModFolder($"Fixture {i:000}", ModSource.Local, @"C:\fixture", null))));
        var workshop = new InstalledMod(new ModFolder("steam:123", ModSource.Steam, @"C:\fixture\123", null)) { Enabled = true };
        var hidden = new InstalledMod(new ModFolder("Parked", ModSource.Local, @"C:\fixture\Parked", null)) { IsHidden = true };
        var download = new InstalledMod(new ModFolder("789", ModSource.Download, @"C:\fixture\789", null));
        inventory.Insert(2, workshop);
        inventory.Insert(15, hidden);
        inventory.Insert(63, download);
        inventory.Add(new InstalledMod(ModFolder.Missing("steam:456")));
        var fixtureSettings = new Flotilla.Settings();
        SetFixtureField(nameof(Flotilla.Library.Settings), fixtureSettings);
        SetFixtureField(nameof(Flotilla.Library.Installed), inventory);
        var filteredView = new InstalledView { DataContext = library };
        filteredView.ApplyTemplate();
        var filteredOrder = (ListBox)filteredView.FindName("Order");
        filteredOrder.ItemsSource = inventory;
        var profile = new ProfileItem(new Profile("Fixture profile", ["789", "steam:456", "parked", "123"]));
        string[] VisibleKeys() => filteredOrder.Items.Cast<InstalledMod>().Select(entry => entry.Key).ToArray();
        filteredView.SetProfileFilter(profile);
        Check(VisibleKeys().SequenceEqual(["steam:123", "Parked", "789"]),
            "profile filters to installed On, Hidden and Off mods in current load order, resolving Workshop aliases");
        const System.Reflection.BindingFlags internals = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var dropIndex = typeof(InstalledView).GetMethod("FullListIndexAt", internals)!;
        Check((int)dropIndex.Invoke(filteredView, [2])! == 63,
            "a drop on the third profile-filtered row maps to its full Installed position");
        Check((string)((Button)filteredView.FindName("ProfileFilterButton")).Content == "Profile: Fixture profile  ×",
            "filter shows the saved profile and a clear action");
        var filterLabel = (TextBlock)filteredView.FindName("FiltersLabel");
        var filterButton = (Button)filteredView.FindName("FiltersButton");
        var clearProfile = (MenuItem)filteredView.FindName("ClearProfileFilterMenu");
        Check(filterLabel.Text == "Filters: Profile: Fixture profile" && clearProfile.Visibility == Visibility.Visible,
            "the Filters control shows the active profile and offers to clear it");
        var longName = new string('P', 120);
        profile.Profile = profile.Profile with { Name = longName };
        Check(filterLabel.Text.EndsWith(longName) && filterLabel.TextTrimming == TextTrimming.CharacterEllipsis
            && (string)filterButton.ToolTip == filterLabel.Text, "renaming updates the label and preserves the full name in the tooltip");
        profile.Profile = profile.Profile with { Name = "Fixture profile" };
        filteredView.Filter("Fixture 001");
        filteredView.Filter("Fixture 099");
        Check(VisibleKeys().Length == 3, "typing coalesces Installed refreshes");
        Check(filterLabel.Text == "Filters paused for search", "the filter summary shows that search pauses the profile filter");
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        var frame = new System.Windows.Threading.DispatcherFrame();
        var settle = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.ApplicationIdle)
            { Interval = TimeSpan.FromMilliseconds(240) };
        settle.Tick += (_, _) => { settle.Stop(); frame.Continue = false; };
        settle.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        Check(VisibleKeys().SequenceEqual(["Fixture 099"]), "search temporarily overrides the profile filter");
        filteredView.Filter("");
        Check(VisibleKeys().SequenceEqual(["steam:123", "Parked", "789"]), "clearing search immediately restores the profile filter");
        fixtureSettings.ModSourceFilter = InstalledSourceFilter.Local;
        fixtureSettings.ModStatusFilter = InstalledStatusFilter.Hidden;
        filteredView.SetProfileFilter(profile);
        Check(VisibleKeys().SequenceEqual(["Parked"]), "profile filter intersects with status and source");
        Check(filterLabel.Text == "Filters: Hidden · Local · Profile: Fixture profile", "profile, status and source appear together");
        clearProfile.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(filterLabel.Text == "Filters: Hidden · Local" && clearProfile.Visibility == Visibility.Collapsed
            && fixtureSettings.ModStatusFilter == InstalledStatusFilter.Hidden && fixtureSettings.ModSourceFilter == InstalledSourceFilter.Local,
            "the menu clears just the profile filter");
        filteredView.SetProfileFilter(new ProfileItem(new Profile("Missing profile", ["steam:456"])));
        Check(filteredOrder.Items.Count == 0 && ((StackPanel)filteredView.FindName("NoMatch")).Visibility == Visibility.Visible,
            "a profile with no matching installs produces a clear empty result");
        Check(filterLabel.Text.EndsWith("Profile: Missing profile"), "applying another profile immediately replaces the summary");
        filteredView.ClearProfileFilter(profile);
        Check(clearProfile.Visibility == Visibility.Visible, "removing another profile preserves the active filter");
        fixtureSettings.ModSourceFilter = InstalledSourceFilter.All;
        fixtureSettings.ModStatusFilter = InstalledStatusFilter.All;
        filteredView.SetProfileFilter(null);
        Check(filteredOrder.Items.Count == 226, "clearing the profile filter restores the full Installed list");

        (int rows, double elapsed) Measure(InstalledView installedView, ListBox list)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            installedView.Measure(new Size(1250, 720));
            installedView.Arrange(new Rect(0, 0, 1250, 720));
            installedView.UpdateLayout();
            timer.Stop();
            return (Enumerable.Range(0, list.Items.Count).Count(i => list.ItemContainerGenerator.ContainerFromIndex(i) is not null),
                timer.Elapsed.TotalMilliseconds);
        }
        var eagerView = new InstalledView { DataContext = library };
        var eagerOrder = (ListBox)eagerView.FindName("Order");
        eagerOrder.ItemsSource = inventory;
        ScrollViewer.SetCanContentScroll(eagerOrder, false);
        var eager = Measure(eagerView, eagerOrder);
        var virtualized = Measure(filteredView, filteredOrder);
        Check(eager.rows == 226 && virtualized.rows > 0 && virtualized.rows < 50,
            "Installed only creates rows near the viewport with 226 mods");
        Console.WriteLine($"Installed fixture: eager {eager.rows} rows / {eager.elapsed:N1} ms, virtualized {virtualized.rows} rows / {virtualized.elapsed:N1} ms");
        var dragRow = (ListBoxItem)filteredOrder.ItemContainerGenerator.ContainerFromIndex(0)!;
        typeof(InstalledView).GetMethod("Lift", internals)!.Invoke(filteredView, [inventory[0]]);
        var liveDrag = typeof(InstalledView).GetField("drag", internals)!.GetValue(filteredView);
        Check(liveDrag is not null, "dragging can lift a realized row when virtualization is enabled");
        filteredOrder.ScrollIntoView(inventory[200]);
        filteredView.UpdateLayout();
        dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        Check(filteredOrder.ItemContainerGenerator.ContainerFromIndex(200) is ListBoxItem,
            "pixel scrolling realizes a row far down the Installed list");
        Check(ReferenceEquals(filteredOrder.ItemContainerGenerator.ContainerFromIndex(0), dragRow),
            "the lifted row stays available during a long virtualized scroll");
        liveDrag!.GetType().GetProperty("Target")!.SetValue(liveDrag, 0);
        typeof(InstalledView).GetMethod("Place", internals)!.Invoke(filteredView, [liveDrag]);
        Check(ReferenceEquals(inventory[0], dragRow.DataContext), "settling without changing target preserves load order");
        app.Shutdown();
    }
    catch (Exception e) { failure = e; }
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start(); thread.Join();
if (failure is not null) throw failure;
Console.WriteLine($"{passed} real-theme menu assertions passed. No live app settings or mod state changed.");

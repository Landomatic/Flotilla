using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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
        var collectionsView = new CollectionsView();
        var reviewRemoval = (Button)collectionsView.FindName("ReviewRemovalButton");
        var removeCollection = (Button)collectionsView.FindName("RemoveCollectionButton");
        Check(ReferenceEquals(reviewRemoval.Style, removeCollection.Style) &&
            ReferenceEquals(reviewRemoval.Foreground, removeCollection.Foreground) &&
            ReferenceEquals(reviewRemoval.Background, removeCollection.Background),
            "both collection removal buttons use the same destructive-action styling");
        Check(collectionsView.FindName("BrowseQuery") is TextBox && collectionsView.FindName("CollectionLink") is null &&
            collectionsView.FindName("Results") is ListBox
            && collectionsView.FindName("SaveProfileButton") is Button && collectionsView.FindName("ShareButton") is Button,
            "Collections provides one input, browsing and distinct profile and code actions");
        Check(collectionsView.FindName("ByOwner") is ToggleButton && collectionsView.FindName("HideSubscribed") is ToggleButton
            && collectionsView.FindName("CollectionCurator") is Button,
            "Collections has an owner search, subscription filter, and curator action");
        var collectionSearch = (TextBox)collectionsView.FindName("BrowseQuery");
        var searchByOwner = (ToggleButton)collectionsView.FindName("ByOwner");
        collectionsView.RefreshLanguage();
        Check(Equals(collectionSearch.Tag, "Search collections by name, tag, or Steam profile link") &&
            System.Windows.Automation.AutomationProperties.GetName(collectionSearch) == "Search collections by name, tag, or Steam profile link",
            "normal collection search describes names, tags and Steam profiles in both labels");
        searchByOwner.IsChecked = true;
        collectionsView.RefreshLanguage();
        Check(Equals(collectionSearch.Tag, "Known curator or Steam profile link") &&
            System.Windows.Automation.AutomationProperties.GetName(collectionSearch) == "Known curator or Steam profile link",
            "owner mode keeps the curator and Steam profile prompt in both labels");
        searchByOwner.IsChecked = false;
        collectionsView.RefreshLanguage();
        var collectionsMods = (ListBox)collectionsView.FindName("Mods");
        var collectionModType = typeof(CollectionsView).GetNestedType("CollectionMod", System.Reflection.BindingFlags.NonPublic)!;
        var collectionMod = Activator.CreateInstance(collectionModType, [1, "Fixture mod", "22", (ulong?)22, false]);
        var modRow = (DockPanel)collectionsMods.ItemTemplate.LoadContent();
        modRow.DataContext = collectionMod;
        typeof(CollectionsView).GetMethod("OnModMenuOpening", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(collectionsView, [modRow, null]);
        Check(modRow.ContextMenu.Items.OfType<MenuItem>().Count() == 4
            && modRow.ContextMenu.Items.OfType<MenuItem>().All(item => ReferenceEquals(item.CommandParameter, collectionMod) && item.IsEnabled),
            "collection mod menu actions receive the clicked row explicitly");
        var showInstalled = modRow.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "installed"));
        Check(showInstalled.Visibility == Visibility.Collapsed, "Show in Installed stays hidden for missing collection mods");
        modRow.DataContext = Activator.CreateInstance(collectionModType, [1, "Fixture mod", "22", (ulong?)22, true]);
        typeof(CollectionsView).GetMethod("OnModMenuOpening", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(collectionsView, [modRow, null]);
        ulong? revealed = null;
        collectionsView.ShowInstalledRequested += id => revealed = id;
        showInstalled.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(showInstalled.Visibility == Visibility.Visible && revealed == 22,
            "Show in Installed forwards the clicked installed mod's Workshop ID");
        var profilePreview = new ProfilePreviewWindow("Fixture", [], () => { });
        var previewGrid = (GridView)((DockPanel)profilePreview.Content).Children.OfType<ListView>().Single().View;
        Brush PreviewColor(int column, ProfilePreviewRow row)
        {
            var template = previewGrid.Columns[column].CellTemplate;
            if (!template.IsSealed) template.Seal();
            var label = (TextBlock)template.LoadContent();
            label.DataContext = row;
            label.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            return label.Foreground;
        }
        var profileRow = new ProfilePreviewRow(1, "Fixture", "22", true, "On", "1");
        Check(ReferenceEquals(PreviewColor(3, profileRow), app.FindResource("Warn"))
            && ReferenceEquals(PreviewColor(3, profileRow with { IsInstalled = false }), app.FindResource("Danger"))
            && ReferenceEquals(PreviewColor(4, profileRow), app.FindResource("Warn"))
            && ReferenceEquals(PreviewColor(4, profileRow with { CurrentState = "Off" }), app.FindResource("Danger"))
            && ReferenceEquals(PreviewColor(4, profileRow with { CurrentState = "Hidden" }), app.FindResource("Text")),
            "Profile Preview uses gold for Installed and On, red for Missing and Off, and normal text for Hidden");
        profilePreview.Close();
        Check(CollectionMembership.AllSubscribed([11, 22], new HashSet<ulong> { 11, 22, 33 })
            && !CollectionMembership.AllSubscribed([11, 22], new HashSet<ulong> { 11 })
            && !CollectionMembership.AllSubscribed([], new HashSet<ulong> { 11 }),
            "collection subscription badges require every member and a non-empty membership");
        Check(CollectionMembership.Describe([11, 22, 33], new HashSet<ulong> { 11, 33 }) == "2 of 3 subscribed"
            && CollectionMembership.Describe([11], null) == "",
            "collection subscription counts distinguish a partial subscription from an unknown account");
        var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var parseSearch = typeof(Flotilla.Steam.WorkshopCollections).GetMethod("ParseSearch", flags)!;
        var (collectionQuery, typedTags) = ((string, IReadOnlyList<string>))parseSearch.Invoke(
            null, ["Wolfpack, Atlantic tag:Graphics tag:Crew Ops ✩ tag:graphics"])!;
        var (tagsOnlyQuery, tagsOnly) = ((string, IReadOnlyList<string>))parseSearch.Invoke(null, ["tag: Gameplay tag:Radio"])!;
        var parseBrowseInput = typeof(Flotilla.Steam.WorkshopCollections).GetMethod("ParseBrowseInput", flags)!;
        (string Query, IReadOnlyList<string> Tags, Flotilla.Steam.CollectionOwner? Owner, ulong? Collection) ParseBrowse(string text, bool byOwner = false) =>
            ((string, IReadOnlyList<string>, Flotilla.Steam.CollectionOwner?, ulong?))parseBrowseInput.Invoke(null, [text, byOwner])!;
        var profileInput = ParseBrowse("https://steamcommunity.com/id/curator-name/myworkshopfiles/?appid=494840 tag:Graphics");
        Check(profileInput.Owner is { ProfilePath: "id/curator-name" } && profileInput.Tags.SequenceEqual(["Graphics"]) &&
            ParseBrowse("https://steamcommunity.com/profiles/76561198083545458").Owner is not null,
            "the unified search routes Steam profile links to owner search without the toggle");
        Check(ParseBrowse("https://steamcommunity.com/sharedfiles/filedetails/?id=3418355353", byOwner: true).Collection == 3418355353 &&
            ParseBrowse("3418355353").Collection == 3418355353 &&
            ParseBrowse("76561198083545458", byOwner: true).Owner is not null && ParseBrowse("Wolfpack").Owner is null,
            "the unified search preserves collection links and IDs, owner IDs and regular text");
        var (plainQuery, plainTags) = ((string, IReadOnlyList<string>))parseSearch.Invoke(null, ["Wolfpack, Atlantic"])!;
        Check(plainQuery == "Wolfpack, Atlantic" && plainTags.Count == 0, "commas stay in plain Steam search text");
        Check(collectionQuery == "Wolfpack, Atlantic" && typedTags.SequenceEqual(["Graphics", "Crew Ops ✩"]) &&
            tagsOnlyQuery == "" && tagsOnly.SequenceEqual(["Gameplay", "Radio"]) &&
            collectionsView.FindName("TagsButton") is ToggleButton && collectionsView.FindName("TagsPopup") is Popup,
            "typed tags preserve arbitrary text, deduplicate and support tag-only search alongside the dropdown");
        Check(Equals(((ToggleButton)collectionsView.FindName("HideSubscribed")).Content,
                "Hide Flotilla Collections"),
            "the collection filter identifies collections added to Flotilla");
        var previewFolder = System.IO.Directory.CreateTempSubdirectory("flotilla-featured-preview");
        try
        {
            var playlist = System.IO.Path.Combine(previewFolder.FullName, "Featured preview.txt");
            var disabledHttp = new System.Net.Http.HttpClient();
            disabledHttp.Dispose();
            var localFeatured = new Flotilla.Featured(disabledHttp, playlist);
            System.IO.File.WriteAllText(playlist, "3595049883 # Artwork\n1954230354 # Guide");
            Check(localFeatured.ReadAsync().GetAwaiter().GetResult()!.SequenceEqual([3595049883UL, 1954230354UL]),
                "Featured preview reads the local order without making a network request");
            System.IO.File.WriteAllText(playlist, "3557746885");
            Check(localFeatured.ReadAsync().GetAwaiter().GetResult()!.SequenceEqual([3557746885UL]),
                "Featured preview picks up edits locally");
            System.IO.File.Delete(playlist);
            Check(localFeatured.ReadAsync().GetAwaiter().GetResult()!.Count == 0,
                "a missing preview playlist never switches to the public feed");
        }
        finally { previewFolder.Delete(recursive: true); }
        var featuredParser = typeof(Flotilla.Featured).GetMethod("ParseCommunityItem", flags)!;
        var artwork = (Flotilla.Steam.WorkshopItem?)featuredParser.Invoke(null, [357UL,
            """<meta property="og:title" content="Steam Community :: Up &amp; Air"><meta property="og:description" content="Artwork"><meta property="og:image" content="https://images.steamusercontent.com/ugc/123/">"""]);
        Check(artwork is { Id: 357, Title: "Up & Air", Description: "Artwork", PreviewUrl.Length: > 0 },
            "Featured can read a public Steam item outside the UBOAT mod catalogue");
        Check(featuredParser.Invoke(null, [357UL, """<meta property="og:title" content="Steam Community :: Error">"""]) is null,
            "Featured can fall back to a Steam link when metadata is unavailable");
        var rowType = typeof(CollectionsView).GetNestedType("BrowseRow", System.Reflection.BindingFlags.NonPublic)!;
        var fullMemberMatch = Activator.CreateInstance(rowType,
            [new Flotilla.Steam.WorkshopCollectionCard(123, "Member match", "", 2)])!;
        var trackedResult = Activator.CreateInstance(rowType,
            [new Flotilla.Steam.WorkshopCollectionCard(456, "Tracked partial", "", 2)])!;
        rowType.GetProperty("MemberIds")!.SetValue(fullMemberMatch, new ulong[] { 11, 22 });
        rowType.GetProperty("MemberIds")!.SetValue(trackedResult, new ulong[] { 11, 33 });
        var updateStatus = rowType.GetMethod("UpdateSubscriptionStatus")!;
        foreach (var collectionRow in new[] { fullMemberMatch, trackedResult })
            updateStatus.Invoke(collectionRow, [new HashSet<ulong> { 456 }, new HashSet<ulong> { 11, 22 }]);
        Check(rowType.GetProperty("IsComplete")!.GetValue(fullMemberMatch) is true &&
            rowType.GetProperty("IsTracked")!.GetValue(fullMemberMatch) is false &&
            rowType.GetProperty("IsComplete")!.GetValue(trackedResult) is false &&
            rowType.GetProperty("IsTracked")!.GetValue(trackedResult) is true,
            "all-mods checkmark and Flotilla collection outline are independent");
        var filterView = (System.Windows.Data.ListCollectionView)typeof(CollectionsView)
            .GetMethod("CreateBrowseView", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(collectionsView, [new object[] { fullMemberMatch, trackedResult }])!;
        Check(ReferenceEquals(filterView.GetItemAt(0), fullMemberMatch) &&
            ReferenceEquals(filterView.GetItemAt(1), trackedResult),
            "Steam result order is preserved when a collection is added to Flotilla");
        var hideSubscribed = (ToggleButton)collectionsView.FindName("HideSubscribed");
        hideSubscribed.IsChecked = true;
        filterView.Refresh();
        Check(filterView.Count == 1 && ReferenceEquals(filterView.GetItemAt(0), fullMemberMatch),
            "Hide Flotilla Collections keeps untracked collections even if every member is subscribed");
        hideSubscribed.IsChecked = false;
        var resultTemplate = ((ListBox)collectionsView.FindName("Results")).ItemTemplate;
        var collectionFrame = (Border)resultTemplate.LoadContent();
        collectionFrame.DataContext = trackedResult;
        collectionFrame.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        Check(ReferenceEquals(collectionFrame.BorderBrush, app.FindResource("Warn")), "tracked collections have a gold outline");
        var labels = ((StackPanel)collectionFrame.Child).Children.OfType<TextBlock>().Select(label => label.Text).ToList();
        Check(labels.Contains("Added to Flotilla") && labels.Contains("1 of 2 subscribed"),
            "the Flotilla label is separate from the subscribed mod count");
        var tagQuery = typeof(Flotilla.Steam.WorkshopCollections).GetMethod("TagQuery", flags)!;
        Check(Equals(tagQuery.Invoke(null, [new[] { "User Interface" }, new[] { "Graphics" }]),
            "&requiredtags%5B%5D=User%20Interface&excludedtags%5B%5D=Graphics"),
            "Steam receives require and exclude tags as separate filters");
        var dlcQuery = typeof(Flotilla.Steam.WorkshopCollections).GetMethod("DlcQuery", flags)!;
        Check(Equals(dlcQuery.Invoke(null, [new uint[] { 3985670 }, new uint[] { 1234 }]),
            "&appids_required_for_use%5B%5D=3985670&excluded_appids_required_for_use%5B%5D=1234"),
            "Steam receives DLC choices as app IDs in separate include and exclude filters");
        var merge = typeof(Flotilla.Steam.WorkshopCollections).GetMethod("MergeSearchPages", flags)!;
        var primary = Enumerable.Range(1, 31).Select(id => new Flotilla.Steam.WorkshopCollectionCard((ulong)id, "", "", 0)).ToArray();
        Flotilla.Steam.WorkshopCollectionCard[] extra = [primary[0], new(32, "", "", 0)];
        var merged = (IReadOnlyList<Flotilla.Steam.WorkshopCollectionPage>)merge.Invoke(null, [primary, extra, null, null])!;
        Check(merged.Count == 2 && merged.SelectMany(result => result.Items).Select(item => item.Id)
            .SequenceEqual(Enumerable.Range(1, 32).Select(id => (ulong)id)),
            "keyword and matching tag results are deduplicated across pages with keyword order intact");
        var directId = typeof(CollectionsView).GetField("directCollectionId",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        directId.SetValue(collectionsView, 456UL);
        hideSubscribed.IsChecked = true;
        filterView.Refresh();
        Check(filterView.Contains(trackedResult), "a directly opened collection stays visible even when added collections are hidden");
        hideSubscribed.IsChecked = false;
        var privateInstance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(CollectionsView).GetMethod("RememberTags", privateInstance)!.Invoke(collectionsView,
            [new Flotilla.Steam.WorkshopCollectionTagGroup[] { new("Type", ["Gameplay", "Graphics"]) }]);
        var choices = (ItemsControl)collectionsView.FindName("TagChoices");
        var selectedTag = choices.Items[0];
        var setTag = typeof(CollectionsView).GetMethod("OnTagChoice", privateInstance)!;
        setTag.Invoke(collectionsView, [new ToggleButton { Tag = "require", DataContext = selectedTag }, new RoutedEventArgs()]);
        var requiredTags = typeof(CollectionsView).GetProperty("RequiredTags", privateInstance)!;
        var excludedTags = typeof(CollectionsView).GetProperty("ExcludedTags", privateInstance)!;
        Check(((IReadOnlyList<string>)requiredTags.GetValue(collectionsView)!).SequenceEqual(["Gameplay"]) &&
            Equals(((ToggleButton)collectionsView.FindName("TagsButton")).Content, "Tags (1)"),
            "clicking plus applies a required tag and updates the filter count");
        setTag.Invoke(collectionsView, [new ToggleButton { Tag = "exclude", DataContext = selectedTag }, new RoutedEventArgs()]);
        Check(((IReadOnlyList<string>)requiredTags.GetValue(collectionsView)!).Count == 0 &&
            ((IReadOnlyList<string>)excludedTags.GetValue(collectionsView)!).SequenceEqual(["Gameplay"]),
            "clicking minus switches a required tag to excluded");
        setTag.Invoke(collectionsView, [new ToggleButton { Tag = "exclude", DataContext = selectedTag }, new RoutedEventArgs()]);
        Check(((IReadOnlyList<string>)excludedTags.GetValue(collectionsView)!).Count == 0 &&
            Equals(((ToggleButton)collectionsView.FindName("TagsButton")).Content, "Tags"),
            "clicking the current tag state again makes it neutral");
        var graphics = choices.Items[1];
        setTag.Invoke(collectionsView, [new ToggleButton { Tag = "require", DataContext = graphics }, new RoutedEventArgs()]);
        setTag.Invoke(collectionsView, [new ToggleButton { Tag = "exclude", DataContext = selectedTag }, new RoutedEventArgs()]);
        AppLanguage.Current.Select("es-ES");
        collectionsView.RefreshLanguage();
        var graphicLabel = graphics.GetType().GetProperty("DisplayName")!;
        Check(Equals(graphicLabel.GetValue(graphics), "Gráficos") &&
            ((IReadOnlyList<string>)requiredTags.GetValue(collectionsView)!).SequenceEqual(["Graphics"]) &&
            ((IReadOnlyList<string>)excludedTags.GetValue(collectionsView)!).SequenceEqual(["Gameplay"]),
            "changing language localizes the tag labels and keeps both active Steam filters");
        var resolveTyped = typeof(CollectionsView).GetMethod("ResolveTypedTags", privateInstance)!;
        var spanTags = (IReadOnlyList<string>)resolveTyped.Invoke(collectionsView, [new[] { "Gráficos", "Graphics", "2025.1", "old tag" }])!;
        Check(spanTags.SequenceEqual(["Graphics", "2025.1", "old tag"]),
            "English and translated aliases resolve to the canonical Steam tag while other tags stay literal");
        AppLanguage.Current.Select("fr");
        collectionsView.RefreshLanguage();
        Check(Equals(graphicLabel.GetValue(graphics), "Graphismes") &&
            ((IReadOnlyList<string>)resolveTyped.Invoke(collectionsView, [new[] { "Gráficos", "Graphismes" }])!).SequenceEqual(["Graphics"]),
            "a previously typed translated tag still works after a language switch");
        AppLanguage.Current.Select("en");
        collectionsView.RefreshLanguage();
        typeof(CollectionsView).GetMethod("RememberDlc", privateInstance)!.Invoke(collectionsView,
            [new Flotilla.Steam.WorkshopCollectionDlc[] { new(3985670, "Type IX: Distant Coasts") }]);
        var dlcChoice = choices.Items[choices.Items.Count - 1];
        Check(Equals(dlcChoice.GetType().GetProperty("Group")!.GetValue(dlcChoice), "Required DLC"),
            "DLC options appear under a dedicated Required DLC heading");
        var sectionRow = (StackPanel)choices.ItemTemplate.LoadContent();
        sectionRow.DataContext = dlcChoice;
        sectionRow.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        var dlcDividers = sectionRow.Children.OfType<Separator>().ToList();
        Check(dlcDividers.Count == 2 && dlcDividers.All(divider => divider.Visibility == Visibility.Visible &&
            ReferenceEquals(divider.Style, app.FindResource(MenuItem.SeparatorStyleKey))),
            "Required DLC is bordered by the standard menu dividers");
        sectionRow.DataContext = graphics;
        sectionRow.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        Check(dlcDividers.All(divider => divider.Visibility == Visibility.Collapsed),
            "ordinary tag rows do not display the DLC dividers");
        setTag.Invoke(collectionsView, [new ToggleButton { Tag = "require", DataContext = dlcChoice }, new RoutedEventArgs()]);
        Check(((IReadOnlyList<uint>)typeof(CollectionsView).GetProperty("RequiredDlc", privateInstance)!.GetValue(collectionsView)!)
            .SequenceEqual([3985670U]),
            "the DLC option tracks the Steam app ID independently of regular tags");
        typeof(CollectionsView).GetMethod("OnClearTags", privateInstance)!.Invoke(collectionsView, [choices, new RoutedEventArgs()]);
        directId.SetValue(collectionsView, null);
        var trackedPack = new Flotilla.Steam.WorkshopCollection(1234, "Tracked pack", "",
            [new("11", 0, "Added"), new("22", 0, "Already subscribed"), new("33", 0, "Shared"), new("44", 0, "Profile"),
                new("55", 0, "Unsubscribed elsewhere")]);
        var tracked = new SubscribedCollection(76561198083545458, trackedPack, [11, 33, 44, 55]);
        var removal = CollectionSubscriptions.Review(tracked, new HashSet<ulong> { 11, 22, 33, 44 },
            new HashSet<ulong> { 33 }, new HashSet<ulong> { 44 }, sharedVerified: true);
        Check(removal.Select(mod => mod.Protection).SequenceEqual([
                CollectionModProtection.None, CollectionModProtection.PreExisting, CollectionModProtection.SharedCollection,
                CollectionModProtection.SavedProfile, CollectionModProtection.AlreadyUnsubscribed]),
            "collection cleanup distinguishes owned, pre-existing, shared, profile and already removed subscriptions");
        var reviewWindow = new CollectionRemovalWindow(trackedPack.Title, removal);
        Check(reviewWindow.SelectedMods.SequenceEqual([11UL]),
            "only eligible subscriptions are initially checked in the real removal review window");
        reviewWindow.Close();
        Check(!CollectionSubscriptions.Review(tracked, new HashSet<ulong> { 11 }, new HashSet<ulong>(),
                new HashSet<ulong>(), sharedVerified: false).Any(mod => mod.CanUnsubscribe)
            && !CollectionSubscriptions.Review(tracked, null, new HashSet<ulong>(),
                new HashSet<ulong>(), sharedVerified: true).Any(mod => mod.CanUnsubscribe),
            "collection cleanup protects mods when subscriptions or another collection cannot be verified");
        Check(Flotilla.Steam.WorkshopCollections.ParseOwner("https://steamcommunity.com/id/curator-name/") is { ProfilePath: "id/curator-name" }
            && Flotilla.Steam.WorkshopCollections.ParseOwner("76561198083545458") is { ProfilePath: "profiles/76561198083545458" }
            && Flotilla.Steam.WorkshopCollections.ParseOwner("https://steamcommunity.com.example/id/curator-name/") is null,
            "collection owner search accepts only valid Steam profile locations");
        Check(Flotilla.Steam.WorkshopCollections.FindKnownOwners(".wingz ✩",
            [new("id/saphyre", "SaphyreWingz"), new("id/curator", "★ Wingz ★")]).First().ProfilePath == "id/curator",
            "owner search ignores decorative punctuation and ranks matching UBOAT curator names");
        const string steamCollectionLink = "https://steamcommunity.com/sharedfiles/filedetails/?id=3418355353&searchtext=uboat";
        Check(Flotilla.Steam.WorkshopCollections.ParseLink(steamCollectionLink) == 3418355353
            && Flotilla.Steam.WorkshopCollections.ParseLink("3418355353") == 3418355353
            && Flotilla.Steam.WorkshopCollections.ParseLink("https://other.example/sharedfiles/filedetails/?id=3418355353") is null,
            "collection input accepts Steam collection links or IDs and rejects other sites");
        const string children = """{"response":{"collectiondetails":[{"publishedfileid":"7","result":1,"children":[{"publishedfileid":"12","sortorder":1,"filetype":2},{"publishedfileid":"11","sortorder":0,"filetype":0}]}]}}""";
        Check(Flotilla.Steam.WorkshopCollections.ParseChildren(children, 7)!.SequenceEqual([(11UL, false), (12UL, true)])
            && Flotilla.Steam.WorkshopCollections.ParseChildren(children, 999) is null,
            "collection members follow Steam's sort order and linked collections are identified");
        var queryData = System.Text.Json.JsonSerializer.Serialize(new
        {
            queries = new[] { new { queryKey = new object[] { "workshop_browse", new { section = "collections", appid = 494840 } },
                state = new { data = new { current_page = 2, total_pages = 3, results = new[] {
                    new { publishedfileid = "7", consumer_appid = 494840, file_type = 2, title = "Fleet", num_children = 15 },
                    new { publishedfileid = "8", consumer_appid = 999999, file_type = 2, title = "Other game", num_children = 1 } } } } } }
        });
        const string facets = """{"declaredTags":{"collection_tags":[{"tags":[{"name":"Gameplay","admin_only":false},{"name":"Internal tag","admin_only":true},{"name":"2025.1"}]}]}}""";
        var pageData = System.Text.Json.JsonSerializer.Serialize(new { renderContext = new { queryData }, loaderData = new[] { facets } });
        var collectionPage = Flotilla.Steam.WorkshopCollections.ParseBrowse(
            "<script type=\"application/json\" id=\"valve-ssr-data\">" + pageData + "</script>");
        Check(collectionPage.Page == 2 && collectionPage.TotalPages == 3
            && collectionPage.Items.Single() is { Id: 7, Title: "Fleet", ModCount: 15 }
            && collectionPage.Tags!.SequenceEqual(["Gameplay", "2025.1"]),
            "Steam collection search keeps pagination and filters out collections for other games");
        var statusOption = (MenuItem)view.FindName("StatusHidden");
        var settings = new Flotilla.Settings();
        var compressionSettings = new SettingsView { DataContext = new { Settings = settings } };
        var compression = (CheckBox)compressionSettings.FindName("CompressRecoveredCopies");
        compression.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        Check(compression.IsChecked == false && ((TextBlock)compression.Content).Text == "Compress new backups over 10 MB",
            "the recovery compression setting appears as an unchecked checkbox");
        typeof(ToggleButton).GetMethod("OnToggle", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(compression, null);
        compression.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        Check(settings.CompressRecoveredCopies, "checking the box updates the setting immediately");
        var recoveryWindow = new RecoveredCopiesWindow("Recovery fixture",
            [new("folder", "1.0", DateTime.UtcNow), new("zip", "2.0", DateTime.UtcNow, IsZip: true),
                new("missing", "3.0", DateTime.UtcNow, IsZip: true, ChecksumMissing: true)]);
        var recoveryRows = (ListBox)recoveryWindow.FindName("Copies");
        var restoreCopy = (Button)recoveryWindow.FindName("RestoreButton");
        string RowFormat(int row) => (string)recoveryRows.Items[row].GetType().GetProperty("Format")!.GetValue(recoveryRows.Items[row])!;
        Check(RowFormat(0) == "Folder" && RowFormat(1) == "ZIP" && RowFormat(2) == "ZIP · Missing Backup.sha256",
            "Recovered Copies labels both formats and identifies missing checksums");
        recoveryRows.SelectedIndex = 2;
        Check(!restoreCopy.IsEnabled, "a ZIP without its checksum is still selectable but cannot be restored");
        recoveryRows.SelectedIndex = 1;
        Check(restoreCopy.IsEnabled, "a complete ZIP can be selected for restore");
        Check(AppLanguage.Languages.Count == 14 && (string)statusOption.Header == "Hidden", "all 14 languages are registered and English is the default");
        foreach (var language in AppLanguage.Languages.Where(language => language.Code != "en"))
        {
            AppLanguage.Current.Select(language.Code);
            Check(AppLanguage.Text("Search mods") != "Search mods"
                && (string)statusOption.Header == AppLanguage.Text("Hidden"), $"{language.Code} translates search and updates a real WPF menu");
            Check(((TextBlock)compression.Content).Text == AppLanguage.Text("Compress new backups over 10 MB")
                && ((TextBlock)compression.Content).Text != "Compress new backups over 10 MB",
                $"{language.Code} translates the recovery compression checkbox");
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
        var unsubscribe = (Button)modPage.FindName("UnsubscribeButton");
        var uninstall = (Button)modPage.FindName("UninstallButton");
        Check(unsubscribe.Visibility == Visibility.Collapsed && uninstall.Visibility == Visibility.Collapsed,
            "mod details hide both removal actions until a subscription or a managed download is found");
        ModTile? requestedRemoval = null;
        modPage.UnsubscribeRequested += tile => requestedRemoval = tile;
        modPage.ShowRemovalActions(workshop: true, localDownload: false);
        unsubscribe.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(unsubscribe.Visibility == Visibility.Visible && uninstall.Visibility == Visibility.Collapsed
            && ReferenceEquals(requestedRemoval, creatorTile),
            "a Workshop subscription exposes the matching unsubscribe action");
        requestedRemoval = null;
        modPage.UninstallRequested += tile => requestedRemoval = tile;
        modPage.ShowRemovalActions(workshop: false, localDownload: true);
        uninstall.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(unsubscribe.Visibility == Visibility.Collapsed && uninstall.Visibility == Visibility.Visible
            && ReferenceEquals(requestedRemoval, creatorTile),
            "a managed local download exposes its uninstall action");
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
        var steamArtwork = new ModTile(artwork!);
        var mixedHero = new HeroRow([creatorTile, steamArtwork], featured: true, new HashSet<ulong> { steamArtwork.Id });
        Check(mixedHero.IsUboatMod && !mixedHero.IsSteamItem, "a UBOAT mod keeps its Featured install action");
        mixedHero.Next();
        Check(mixedHero.IsSteamItem && !mixedHero.IsUboatMod && mixedHero.Title == "Up & Air",
            "a non-mod rotates into Featured as a Steam link");
        var screenshot = new ModTile(artwork! with { Id = 3858510474UL, Title = "" });
        var screenshotHero = new HeroRow([screenshot], featured: true, new HashSet<ulong> { screenshot.Id });
        Check(screenshotHero.IsSteamItem && !screenshotHero.IsUboatMod && screenshot.Item.PreviewUrl.Length > 0 &&
            screenshotHero.Title == "Steam Community item #3858510474",
            "an untitled Steam screenshot keeps its preview and Steam link");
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
        filteredView.Filter(inventory[75].Key);
        filteredView.RevealMod(inventory[75]);
        Check(ReferenceEquals(filteredOrder.SelectedItem, inventory[75]) && filteredView.ShowsMod(inventory[75]),
            "Show in Installed pauses filters and selects the exact row immediately");
        filteredView.Filter("");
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

using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using Flotilla.Mods;
using Flotilla.Steam;
using Flotilla.UI;

namespace Flotilla;

public sealed partial class Library
{
    static string CollectionsFile => Path.Combine(Paths.AppData, "subscribed-collections.json");
    readonly List<SubscribedCollection> subscribedCollections = [];
    ulong? displayedCollectionAccount;
    public ObservableCollection<WorkshopCollection> SavedCollections { get; } = [];
    public IReadOnlySet<ulong>? CollectionSubscriptions { get; private set => Set(ref field, value); }
    public IReadOnlyList<WorkshopCollection> SavedCollectionsInDisplayOrder => SavedCollections
        .OrderByDescending(collection => UI.CollectionMembership.AllSubscribed(collection.Mods
            .Select(mod => mod.WorkshopId ?? 0).ToList(), CollectionSubscriptions)).ToList();

    ulong? steamCollectionAccount;
    bool refreshingSteamCollections;
    public IReadOnlyList<WorkshopCollectionCard> SteamPublishedCollections { get; private set => Set(ref field, value); } = [];
    public bool HasSteamPublishedCollections => SteamPublishedCollections.Count > 0;
    internal async Task RefreshSteamCollectionsAsync()
    {
        var account = SteamLibrary.CollectionAccount();
        if (steamCollectionAccount != account)
        {
            steamCollectionAccount = account;
            SteamPublishedCollections = [];
            Raise(nameof(HasSteamPublishedCollections));
        }
        if (account is null || refreshingSteamCollections) return;
        refreshingSteamCollections = true;
        try
        {
            var published = await SteamDirectImport.ListPublishedCollectionsAsync(account.Value);
            if (SteamLibrary.CollectionAccount() != account || steamCollectionAccount != account || published is null) return;
            if (!SteamPublishedCollections.SequenceEqual(published))
            {
                SteamPublishedCollections = published;
                Raise(nameof(HasSteamPublishedCollections));
            }
        }
        finally { refreshingSteamCollections = false; }
    }

    public void RefreshCollectionSubscriptions()
    {
        var account = SteamLibrary.CollectionAccount();
        if (displayedCollectionAccount != account)
        {
            displayedCollectionAccount = account;
            RefreshCollectionRows();
        }
        var current = account.HasValue ? SteamLibrary.CurrentSubscriptions(account) : null;
        if (current is null ? CollectionSubscriptions is null
            : CollectionSubscriptions is { } previous && current.SetEquals(previous)) return;
        CollectionSubscriptions = current;
        Raise(nameof(SavedCollectionsInDisplayOrder));
    }

    public void LoadSavedCollections()
    {
        subscribedCollections.AddRange(ReadCollectionRecords());
        displayedCollectionAccount = SteamLibrary.CollectionAccount();
        RefreshCollectionRows();
    }

    static List<SubscribedCollection> ReadCollectionRecords()
    {
        if (!File.Exists(CollectionsFile)) return [];
        var records = JsonSerializer.Deserialize<List<SubscribedCollection>>(File.ReadAllText(CollectionsFile))
            ?? throw new JsonException("Subscribed collections could not be read.");
        if (records.Any(record => record is not { Account: > 0, Collection: { Id: > 0, Title.Length: > 0, Mods: not null },
                AddedSubscriptions: not null } || record.Collection.Mods.Any(mod => mod is null))
            || records.DistinctBy(record => (record.Account, record.Collection.Id)).Count() != records.Count)
            throw new JsonException("Subscribed collections could not be read.");
        return records;
    }

    void RefreshCollectionRows()
    {
        SavedCollections.Clear();
        foreach (var record in subscribedCollections.Where(record => record.Account == displayedCollectionAccount))
            SavedCollections.Add(record.Collection);
        Raise(nameof(SavedCollectionsInDisplayOrder));
    }

    SubscribedCollection? FindCollection(ulong account, ulong id) =>
        subscribedCollections.Find(record => record.Account == account && record.Collection.Id == id);

    void StoreCollection(SubscribedCollection record, bool keep)
    {
        var next = ReadCollectionRecords();
        var index = next.FindIndex(existing => existing.Account == record.Account && existing.Collection.Id == record.Collection.Id);
        if (index >= 0)
        {
            if (keep) next[index] = record;
            else next.RemoveAt(index);
        }
        else if (keep) next.Add(record);
        else return;
        WriteCollectionRecords(next);
        subscribedCollections.Clear();
        subscribedCollections.AddRange(next);
        RefreshCollectionRows();
    }

    static void WriteCollectionRecords(IReadOnlyList<SubscribedCollection> records)
    {
        var temporary = CollectionsFile + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(records));
        File.Move(temporary, CollectionsFile, overwrite: true);
    }

    public void UpdateCollectionSnapshot(WorkshopCollection collection)
    {
        if (displayedCollectionAccount is { } account && FindCollection(account, collection.Id) is { } record)
            StoreCollection(record with { Collection = collection }, keep: true);
    }

    public void ForgetCollection(WorkshopCollection collection)
    {
        if (Busy) throw new InvalidOperationException(AppLanguage.Text("Wait for the current mod operation to finish."));
        if (displayedCollectionAccount is not { } account || FindCollection(account, collection.Id) is not { } record)
            throw new InvalidOperationException(AppLanguage.Text("This collection is no longer in the sidebar."));
        StoreCollection(record, keep: false);
    }

    public async Task<string> SubscribeCollectionAsync(WorkshopCollection collection)
    {
        if (Busy) throw new InvalidOperationException(AppLanguage.Text("Wait for the current mod operation to finish."));
        if (GameIsRunning()) throw new InvalidOperationException(AppLanguage.Text("Close UBOAT and its launcher before changing mods."));
        RefreshCollectionSubscriptions();
        var account = displayedCollectionAccount ?? throw new InvalidOperationException(AppLanguage.Text("Open Steam and sign in first."));
        var mods = collection.Mods.Where(mod => mod.WorkshopId is > 0).DistinctBy(mod => mod.WorkshopId).ToList();
        if (mods.Count == 0) throw new InvalidOperationException(AppLanguage.Text("This collection has no Workshop mods."));
        var original = FindCollection(account, collection.Id);
        var added = original?.AddedSubscriptions.ToHashSet() ?? [];
        var confirmed = CollectionSubscriptions?.ToHashSet() ?? [];
        var failed = new List<string>();
        var saved = original;
        Importing = true;
        var remaining = mods.Where(mod => !confirmed.Contains(mod.WorkshopId!.Value)).ToList();
        try
        {
            // Verify that the record can be written before sending any new subscriptions to Steam.
            WriteCollectionRecords(ReadCollectionRecords());
            if (original is not null || mods.Count != remaining.Count)
                SaveReceipt();

            foreach (var mod in remaining)
            {
                if (GameIsRunning() || SteamLibrary.CollectionAccount() != account)
                {
                    failed.Add(AppLanguage.Text("The Steam account or game state changed. Review the collection and try again."));
                    break;
                }
                var id = mod.WorkshopId!.Value;
                Status.Work(AppLanguage.Text("Subscribing to collection mods…"), mod.Name);
                var attempt = await SteamDirectImport.ChangeCollectionSubscriptionAsync(id, account, subscribe: true);
                if (!attempt.Success)
                {
                    failed.Add(mod.Name + " — " + attempt.Reason);
                    continue;
                }
                awaitingWorkshopRemoval.Remove(id);
                confirmed.Add(id);
                if (attempt.AddedSubscription) added.Add(id);
                SaveReceipt();
            }
            var summary = CollectionMembership.Describe(mods.Select(mod => mod.WorkshopId!.Value).ToList(), confirmed);
            return failed.Count == 0 ? summary : summary + "\n\n" + string.Join("\n", failed);
        }
        finally
        {
            Importing = false;
            Status.Idle();
            RefreshCollectionSubscriptions();
            Rescan();
        }

        void SaveReceipt()
        {
            var next = new SubscribedCollection(account, collection, added.ToList());
            if (saved is not null && saved.Collection == collection && saved.AddedSubscriptions.SequenceEqual(next.AddedSubscriptions)) return;
            StoreCollection(next, keep: true);
            saved = next;
        }
    }

    public async Task<IReadOnlyList<CollectionRemovalMod>> ReviewCollectionRemovalAsync(WorkshopCollection collection)
    {
        var account = displayedCollectionAccount ?? throw new InvalidOperationException(AppLanguage.Text("Open Steam and sign in first."));
        var record = FindCollection(account, collection.Id)
            ?? throw new InvalidOperationException(AppLanguage.Text("This collection is no longer in the sidebar."));
        var others = subscribedCollections.Where(other => other.Account == account && other.Collection.Id != collection.Id).ToList();
        var shared = others.SelectMany(other => other.Collection.Mods).Select(mod => mod.WorkshopId ?? 0).ToHashSet();
        var verified = true;
        if (others.Count > 0)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                var ids = others.Select(other => other.Collection.Id).ToList();
                var current = await new WorkshopCollections(Web.Client).ReadMembershipAsync(ids, timeout.Token);
                verified = ids.All(current.ContainsKey);
                shared.UnionWith(current.Values.SelectMany(mods => mods));
            }
            catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or JsonException or OperationCanceledException)
            { verified = false; }
        }
        var profiles = new HashSet<ulong>();
        foreach (var profile in Profiles.Select(item => item.Profile).Concat(ProfileStore.Load(profilesFile)))
        {
            if (profile.RequestedSetup is { } requested)
                profiles.UnionWith(requested.Select(mod => mod.WorkshopId ?? 0));
            foreach (var key in profile.Mods)
                profiles.Add(Installed.FirstOrDefault(mod => mod.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.WorkshopId
                    ?? ModFolder.Missing(key).WorkshopId ?? 0);
        }
        var subscribed = SteamLibrary.CollectionAccount() == account ? SteamLibrary.CurrentSubscriptions(account) : null;
        return Mods.CollectionSubscriptions.Review(record, subscribed, shared, profiles, verified);
    }

    public async Task<string> RemoveCollectionModsAsync(WorkshopCollection collection, IReadOnlyList<ulong> confirmed)
    {
        if (Busy) throw new InvalidOperationException(AppLanguage.Text("Wait for the current mod operation to finish."));
        if (GameIsRunning()) throw new InvalidOperationException(AppLanguage.Text("Close UBOAT and its launcher before removing mods."));
        if (confirmed.Count == 0) throw new InvalidOperationException(AppLanguage.Text("No mods selected."));
        var account = displayedCollectionAccount ?? throw new InvalidOperationException(AppLanguage.Text("Open Steam and sign in first."));
        var record = FindCollection(account, collection.Id)
            ?? throw new InvalidOperationException(AppLanguage.Text("This collection is no longer in the sidebar."));
        var removed = new HashSet<ulong>();
        var failed = new List<string>();
        Importing = true;
        try
        {
            var fresh = (await ReviewCollectionRemovalAsync(collection)).Where(mod => mod.CanUnsubscribe).ToDictionary(mod => mod.Id);
            if (!confirmed.All(fresh.ContainsKey))
                throw new InvalidOperationException(AppLanguage.Text("Collection or subscription protection changed. Review the mods again."));
            foreach (var id in confirmed.Distinct())
            {
                if (GameIsRunning() || SteamLibrary.CollectionAccount() != account)
                {
                    failed.Add(AppLanguage.Text("The Steam account or game state changed. Review the collection and try again."));
                    break;
                }
                var mod = fresh[id];
                Status.Work(AppLanguage.Text("Unsubscribing from collection mods…"), mod.Name);
                try
                {
                    var attempt = await SteamDirectImport.ChangeCollectionSubscriptionAsync(id, account, subscribe: false);
                    if (attempt.Success) removed.Add(id);
                    else failed.Add(mod.Name + " — " + attempt.Reason);
                }
                catch (System.ComponentModel.Win32Exception error)
                { failed.Add(mod.Name + " — " + error.Message); }
            }
            if (removed.Count > 0)
            {
                awaitingWorkshopRemoval.UnionWith(removed);
                var keys = removed.Select(id => ModFolder.SteamPrefix + id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var item in Installed.Where(mod => keys.Contains(mod.Key)).ToList()) Installed.Remove(item);
                if (!Save("Removed selected collection subscriptions", removedWorkshopKeys: keys))
                    failed.Add(AppLanguage.Text("Steam unsubscribed, but Flotilla could not update the launcher list."));
                SyncTiles();
            }
            if (failed.Count == 0)
                StoreCollection(record, keep: false);
            else if (removed.Count > 0)
                StoreCollection(record with { AddedSubscriptions = record.AddedSubscriptions.Where(id => !removed.Contains(id)).ToList() }, keep: true);
            var summary = string.Format(AppLanguage.Text("{0:N0} collection mods unsubscribed."), removed.Count);
            return failed.Count == 0 ? summary : summary + "\n\n" + AppLanguage.Text("The collection is still in the sidebar.") + "\n" + string.Join("\n", failed);
        }
        finally
        {
            Importing = false;
            Status.Idle();
            RefreshCollectionSubscriptions();
        }
    }

    public void SaveCollectionProfile(string name, WorkshopCollection collection)
    {
        if (FindProfile(name) is not null)
            throw new InvalidOperationException(UI.AppLanguage.Text("A profile already uses this name."));
        var profile = new Profile(name, WorkshopImport.ProfileKeys(collection.Mods, Available), collection.Mods.ToList());
        ProfileStore.Save(profilesFile, Profiles.Select(item => item.Profile).Append(profile));
        Profiles.Add(new UI.ProfileItem(profile));
        MarkProfiles();
    }
}

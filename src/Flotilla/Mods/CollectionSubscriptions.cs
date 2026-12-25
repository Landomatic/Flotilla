using Flotilla.Steam;

namespace Flotilla.Mods;

public sealed record SubscribedCollection(ulong Account, WorkshopCollection Collection, IReadOnlyList<ulong> AddedSubscriptions);

public enum CollectionModProtection
{
    None,
    PreExisting,
    SharedCollection,
    SavedProfile,
    AlreadyUnsubscribed,
    Unverified
}

public sealed record CollectionRemovalMod(ulong Id, string Name, CollectionModProtection Protection)
{
    public bool CanUnsubscribe => Protection == CollectionModProtection.None;
}

public static class CollectionSubscriptions
{
    public static IReadOnlyList<CollectionRemovalMod> Review(SubscribedCollection record, IReadOnlySet<ulong>? subscribed,
        IReadOnlySet<ulong> shared, IReadOnlySet<ulong> profiles, bool sharedVerified)
    {
        var members = record.Collection.Mods.Where(mod => mod.WorkshopId is > 0)
            .Select(mod => (Id: mod.WorkshopId!.Value, mod.Name))
            .Concat(record.AddedSubscriptions.Select(id => (Id: id, Name: id.ToString())))
            .DistinctBy(mod => mod.Id);
        var added = record.AddedSubscriptions.ToHashSet();
        return members.Select(mod => new CollectionRemovalMod(mod.Id, mod.Name,
            shared.Contains(mod.Id) ? CollectionModProtection.SharedCollection
            : profiles.Contains(mod.Id) ? CollectionModProtection.SavedProfile
            : !added.Contains(mod.Id) ? CollectionModProtection.PreExisting
            : subscribed is null || !sharedVerified ? CollectionModProtection.Unverified
            : !subscribed.Contains(mod.Id) ? CollectionModProtection.AlreadyUnsubscribed
            : CollectionModProtection.None)).ToList();
    }
}

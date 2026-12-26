using System.Globalization;
using System.Reflection;
using Flotilla.Mods;
using Flotilla.Steam;
using Steamworks;
using Steamworks.Data;
using Steamworks.Ugc;

namespace Flotilla;

internal static partial class SteamDirectImport
{
    // Facepunch 2.3.3 exposes WithChildren but does not expose the returned IDs on Item.
    // Keep access to its Steamworks GetQueryUGCChildren binding isolated in this worker.
    static class SteamOwnedCollectionReader
    {
        const int CollectionFileType = 2;
        const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        static readonly FieldInfo Details = typeof(Item).GetField("details", Members)!;
        static readonly FieldInfo FileType = Details.FieldType.GetField("FileType", Members)!;
        static readonly FieldInfo ChildCount = Details.FieldType.GetField("NumChildren", Members)!;
        static readonly FieldInfo QueryHandle = typeof(ResultPage).GetField("Handle", Members)!;
        static readonly PropertyInfo InternalUgc = typeof(SteamUGC).GetProperty("Internal", Members)!;
        static readonly MethodInfo GetChildren = InternalUgc.PropertyType.GetMethod("GetQueryUGCChildren", Members)!;

        internal static async Task<WorkshopCollection?> ReadAsync(ulong id)
        {
            var deadline = DateTime.UtcNow.AddSeconds(12);
            var mods = new Dictionary<ulong, PackEntry>();
            var visited = new HashSet<ulong>();
            var root = await AddCollectionAsync(id, own: true);
            return root is { } collection
                ? new WorkshopCollection(id, collection.Title, collection.Description ?? "", mods.Values.ToList(),
                    collection.Owner.Id.Value)
                : null;

            async Task<Item?> AddCollectionAsync(ulong collectionId, bool own)
            {
                if (!visited.Add(collectionId)) return null;
                if (visited.Count > 32) throw new InvalidOperationException("Too many linked Steam collections.");
                using var page = await RequestAsync([collectionId], withChildren: true);
                if (page is not { } result) return null;
                var collection = result.Entries.SingleOrDefault();
                if (collection.Id != collectionId || !IsUsable(collection) || TypeOf(collection) != CollectionFileType ||
                    (own && collection.Owner.Id != SteamClient.SteamId)) return null;

                var children = ReadChildren(result, collection);
                foreach (var batch in children.Chunk(50))
                {
                    using var detailsPage = await RequestAsync(batch, withChildren: false);
                    if (detailsPage is not { } detailsResult)
                        throw new InvalidOperationException("Steam did not return collection member details.");
                    var details = detailsResult.Entries.Where(IsUsable).ToDictionary(item => (ulong)item.Id);
                    foreach (var child in batch)
                    {
                        if (details.TryGetValue(child, out var item) && TypeOf(item) == CollectionFileType)
                        {
                            if (!visited.Contains(child) && await AddCollectionAsync(child, own: false) is null)
                                throw new InvalidOperationException("Steam did not return a linked collection.");
                            continue;
                        }
                        var key = child.ToString(CultureInfo.InvariantCulture);
                        mods.TryAdd(child, new PackEntry(key, 0, item.Title ?? key));
                    }
                }
                return collection;
            }

            Task<ResultPage?> RequestAsync(IReadOnlyList<ulong> ids, bool withChildren)
            {
                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero) throw new TimeoutException();
                var query = Query.All.WithFileId(ids.Select(id => (PublishedFileId)id).ToArray()).WithChildren(withChildren);
                return Pump(query.GetPageAsync(1), remaining);
            }
        }

        static bool IsUsable(Item item) => item.Result == Result.OK &&
            (uint)item.ConsumerApp == Workshop.AppId && !item.IsBanned;

        static int TypeOf(Item item) => Convert.ToInt32(FileType.GetValue(Details.GetValue(item)));

        static IReadOnlyList<ulong> ReadChildren(ResultPage result, Item collection)
        {
            var count = (uint)ChildCount.GetValue(Details.GetValue(collection))!;
            if (count == 0) return [];
            if (count > 5000) throw new InvalidOperationException("Too many Steam collection members.");
            var children = new PublishedFileId[count];
            var ugc = InternalUgc.GetValue(null);
            if (GetChildren.Invoke(ugc, [QueryHandle.GetValue(result), 0U, children, count]) is not true ||
                children.Any(child => (ulong)child == 0))
                throw new InvalidOperationException("Steam did not return all collection members.");
            return children.Select(child => (ulong)child).ToList();
        }
    }
}

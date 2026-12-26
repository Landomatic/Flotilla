using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Flotilla.Steam;
using Steamworks;
using Steamworks.Data;
using Steamworks.Ugc;

namespace Flotilla;

internal static partial class SteamDirectImport
{
    const string ListCollectionsWorker = "--list-steam-collections";
    const string OwnedCollectionWorker = "--read-owned-steam-collection";
    const string FeaturedDetailsWorker = "--read-featured-steam-items";
    const string QueryResult = "FLOTILLA_STEAM_QUERY ";

    internal static bool IsQueryWorker(string operation) =>
        operation is ListCollectionsWorker or FeaturedDetailsWorker or OwnedCollectionWorker;

    internal static Task<IReadOnlyList<WorkshopCollectionCard>?> ListPublishedCollectionsAsync(ulong account) =>
        RunQueryAsync<WorkshopCollectionCard>(ListCollectionsWorker, [account]);

    internal static async Task<WorkshopCollection?> ReadOwnedCollectionAsync(ulong id, ulong account)
    {
        var collections = await RunQueryAsync<WorkshopCollection>(OwnedCollectionWorker, [id, account]);
        return SteamLibrary.CollectionAccount() == account ? collections?.SingleOrDefault() : null;
    }

    internal static Task<IReadOnlyList<WorkshopItem>?> ReadFeaturedItemsAsync(IReadOnlyList<ulong> ids) =>
        RunQueryAsync<WorkshopItem>(FeaturedDetailsWorker, ids);

    static async Task<IReadOnlyList<T>?> RunQueryAsync<T>(string operation, IReadOnlyList<ulong> ids)
    {
        if (ids.Count == 0 || SteamOrder.SteamStarted() is null || Environment.ProcessPath is not { } exe) return null;
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add(operation);
        foreach (var id in ids) start.ArgumentList.Add(id.ToString(CultureInfo.InvariantCulture));
        try
        {
            using var process = Process.Start(start);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(16));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill();
                await process.WaitForExitAsync();
            }
            await error;
            foreach (var line in (await output).Split('\n'))
                if (line.StartsWith(QueryResult, StringComparison.Ordinal))
                    return JsonSerializer.Deserialize<List<T>>(line[QueryResult.Length..]);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or JsonException) { }
        return null;
    }

    internal static async Task<int> WorkQueryAsync(string[] args)
    {
        var ids = args.Skip(1).Select(arg => ulong.TryParse(arg, out var id) ? id : 0).ToList();
        if (ids.Count == 0 || ids.Count > 50 || ids.Contains(0)) return 2;
        try
        {
            SteamClient.Init(Workshop.AppId, false);
            try
            {
                string result;
                if (args[0] == ListCollectionsWorker)
                {
                    if (ids.Count != 1 || SteamClient.SteamId.Value != ids[0]) return 1;
                    result = JsonSerializer.Serialize(await ReadCollectionIndexAsync());
                }
                else if (args[0] == OwnedCollectionWorker)
                {
                    if (ids.Count != 2 || SteamClient.SteamId.Value != ids[1]) return 1;
                    var collection = await SteamOwnedCollectionReader.ReadAsync(ids[0]);
                    result = JsonSerializer.Serialize<WorkshopCollection[]>(collection is null ? [] : [collection]);
                }
                else
                {
                    result = JsonSerializer.Serialize(await ReadFeaturedDetailsAsync(ids));
                }
                Console.WriteLine(QueryResult + result);
                return 0;
            }
            finally { SteamClient.Shutdown(); }
        }
        catch (Exception) { return 1; }
    }

    static async Task<IReadOnlyList<WorkshopCollectionCard>?> ReadCollectionIndexAsync()
    {
        var query = Query.Collections.WhereUserPublished(SteamClient.SteamId);
        var collections = new Dictionary<ulong, WorkshopCollectionCard>();
        var scanned = 0;
        var limit = DateTime.UtcNow.AddSeconds(12);
        for (var number = 1; number <= 100; number++)
        {
            var remaining = limit - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) return null;
            using var page = await Pump(query.GetPageAsync(number), remaining);
            if (page is not { } result) return null;
            var entries = result.Entries.ToList();
            scanned += entries.Count;
            foreach (var item in entries)
            {
                if ((uint)item.ConsumerApp != Workshop.AppId || item.IsBanned ||
                    string.IsNullOrWhiteSpace(item.Title)) continue;
                var id = (ulong)item.Id;
                collections[id] = new WorkshopCollectionCard(id, item.Title, item.Description ?? "", 0,
                    OwnerId: item.Owner.Id.Value, RequiresSteamAccount: !item.IsPublic);
            }

            if (scanned >= result.TotalCount) return [.. collections.Values];
            if (entries.Count == 0) return null;
        }
        return null;
    }

    static async Task<IReadOnlyList<WorkshopItem>> ReadFeaturedDetailsAsync(IReadOnlyList<ulong> ids)
    {
        var query = Query.All.WithFileId(ids.Select(id => (PublishedFileId)id).ToArray());
        using var page = await Pump(query.GetPageAsync(1), TimeSpan.FromSeconds(8));
        if (page is not { } result) return [];
        return result.Entries
            .Where(item => item.Result == Result.OK && !item.IsBanned && !item.IsPrivate && !item.IsFriendsOnly)
            .Select(item => Featured.DisplayItem((ulong)item.Id, item.Title?.Trim() ?? "", item.Description ?? "",
                item.PreviewImageUrl ?? ""))
            .Where(item => item.Title.Length > 0 || item.PreviewUrl.Length > 0)
            .ToList();
    }
}

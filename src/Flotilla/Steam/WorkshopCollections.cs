using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Flotilla.Mods;

namespace Flotilla.Steam;

public sealed record WorkshopCollectionCard(ulong Id, string Title, string Description, int ModCount, string OwnerName = "",
    ulong OwnerId = 0, bool RequiresSteamAccount = false);
public sealed record WorkshopCollectionTagGroup(string Name, IReadOnlyList<string> Tags);
public sealed record WorkshopCollectionDlc(uint AppId, string Name);
public sealed record WorkshopCollectionPage(IReadOnlyList<WorkshopCollectionCard> Items, int Page, int TotalPages,
    IReadOnlyList<WorkshopCollectionTagGroup>? TagGroups = null, IReadOnlyList<WorkshopCollectionDlc>? Dlc = null)
{
    public IReadOnlyList<string> Tags => TagGroups?.SelectMany(group => group.Tags).ToList() ?? [];
}
public sealed record WorkshopCollection(ulong Id, string Title, string Description, IReadOnlyList<PackEntry> Mods,
    ulong OwnerId = 0, string OwnerName = "");

public sealed partial class WorkshopCollections(HttpClient http)
{
    [GeneratedRegex(@"(?<!\S)tag:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TagPrefix();

    internal static (string Query, IReadOnlyList<string> Tags) ParseSearch(string text)
    {
        var parts = TagPrefix().Split(text);
        return (parts[0].Trim(), parts.Skip(1).Select(tag => tag.Trim()).Where(tag => tag.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    internal static (string Query, IReadOnlyList<string> Tags, CollectionOwner? Owner, ulong? CollectionId)
        ParseBrowseInput(string text, bool byOwner)
    {
        var (query, tags) = ParseSearch(text);
        var owner = (byOwner || Uri.TryCreate(query, UriKind.Absolute, out _)) ? ParseOwner(query) : null;
        return (query, tags, owner, owner is null ? ParseLink(query) : null);
    }

    const string CollectionApi = "https://api.steampowered.com/ISteamRemoteStorage/GetCollectionDetails/v1/";
    const string BrowseUrl = "https://steamcommunity.com/workshop/browse/?appid=494840&section=collections&browsesort=toprated&l=english&p=";

    public static string ItemPage(ulong id) => $"https://steamcommunity.com/sharedfiles/filedetails/?id={id}";

    public static ulong? ParseLink(string text)
    {
        text = text.Trim();
        if (ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var bare) && bare != 0) return bare;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || uri.Host is not ("steamcommunity.com" or "www.steamcommunity.com") || uri.UserInfo.Length != 0
            || uri.AbsolutePath.TrimEnd('/') is not ("/sharedfiles/filedetails" or "/workshop/filedetails"))
            return null;
        foreach (var part in uri.Query.TrimStart('?').Split('&'))
            if (part.StartsWith("id=", StringComparison.Ordinal)
                && ulong.TryParse(part.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id != 0)
                return id;
        return null;
    }

    const int BrowsePageSize = 30;

    public async Task<WorkshopCollectionPage> BrowseAsync(string search, int page, CancellationToken cancel,
        IReadOnlyCollection<string>? tags = null, IReadOnlyCollection<string>? excludedTags = null,
        IReadOnlyList<uint>? requiredDlc = null, IReadOnlyList<uint>? excludedDlc = null)
    {
        var url = BrowseUrl + page.ToString(CultureInfo.InvariantCulture) + "&searchtext=" + Uri.EscapeDataString(search)
            + TagQuery(tags, excludedTags) + DlcQuery(requiredDlc, excludedDlc);
        return ParseBrowse(await http.GetStringAsync(url, cancel));
    }

    internal async Task<IReadOnlyList<WorkshopCollectionPage>> ExpandSearchAsync(string search,
        WorkshopCollectionPage first, string tag, IReadOnlyList<string> included, IReadOnlyList<string> excluded,
        CancellationToken cancel, IReadOnlyList<uint>? requiredDlc = null, IReadOnlyList<uint>? excludedDlc = null)
    {
        var required = included.Append(tag).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var firstTagged = await BrowseAsync("", 1, cancel, required, excluded, requiredDlc, excludedDlc);
        var keyword = new List<WorkshopCollectionCard>(first.Items);
        var tagged = new List<WorkshopCollectionCard>(firstTagged.Items);
        var remaining = Enumerable.Range(2, first.TotalPages - 1).Select(page => (Page: page, Tagged: false))
            .Concat(Enumerable.Range(2, firstTagged.TotalPages - 1).Select(page => (Page: page, Tagged: true)));

        foreach (var batch in remaining.Chunk(3))
        {
            var pages = await Task.WhenAll(batch.Select(entry => entry.Tagged
                ? BrowseAsync("", entry.Page, cancel, required, excluded, requiredDlc, excludedDlc)
                : BrowseAsync(search, entry.Page, cancel, included, excluded, requiredDlc, excludedDlc)));
            for (var i = 0; i < batch.Length; i++)
                (batch[i].Tagged ? tagged : keyword).AddRange(pages[i].Items);
        }
        return MergeSearchPages(keyword, tagged, first.TagGroups, first.Dlc);
    }

    internal static IReadOnlyList<WorkshopCollectionPage> MergeSearchPages(IEnumerable<WorkshopCollectionCard> keyword,
        IEnumerable<WorkshopCollectionCard> tagged, IReadOnlyList<WorkshopCollectionTagGroup>? groups = null,
        IReadOnlyList<WorkshopCollectionDlc>? dlc = null)
    {
        var chunks = keyword.Concat(tagged).DistinctBy(item => item.Id).Chunk(BrowsePageSize).ToList();
        return chunks.Count == 0 ? [new([], 1, 1, groups, dlc)]
            : chunks.Select((items, index) => new WorkshopCollectionPage(items, index + 1, chunks.Count, groups, dlc)).ToList();
    }

    internal static string TagQuery(IReadOnlyCollection<string>? tags, IReadOnlyCollection<string>? excludedTags = null) =>
        Encode("requiredtags", tags) + Encode("excludedtags", excludedTags);

    internal static string DlcQuery(IReadOnlyList<uint>? required, IReadOnlyList<uint>? excluded) =>
        Encode("appids_required_for_use", required?.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToList()) +
        Encode("excluded_appids_required_for_use", excluded?.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToList());

    static string Encode(string key, IReadOnlyCollection<string>? tags) => tags is null ? ""
        : string.Concat(tags.Select(tag => "&" + key + "%5B%5D=" + Uri.EscapeDataString(tag)));

    [GeneratedRegex("""<script\b[^>]*\bid="valve-ssr-data"[^>]*>(?<json>.*?)</script>""", RegexOptions.Singleline)]
    private static partial Regex BrowseData();

    public static WorkshopCollectionPage ParseBrowse(string html)
    {
        var script = BrowseData().Match(html);
        if (!script.Success) throw new InvalidDataException("Steam's collection results were unavailable.");
        using var document = JsonDocument.Parse(script.Groups["json"].Value);
        if (!document.RootElement.TryGet("renderContext", out var context) || context.Text("queryData") is not { Length: > 0 } data)
            throw new InvalidDataException("Steam's collection results were unavailable.");
        using var queryData = JsonDocument.Parse(data);
        if (queryData.RootElement.TryGet("queries", out var queries) && queries.ValueKind == JsonValueKind.Array)
        {
            foreach (var query in queries.EnumerateArray())
            {
                if (!query.TryGet("queryKey", out var key) || key.ValueKind != JsonValueKind.Array || key.GetArrayLength() < 2
                    || key[0].GetString() != "workshop_browse" || key[1].Text("section") != "collections"
                    || key[1].Number("appid") != Workshop.AppId || !query.TryGet("state", out var state)
                    || !state.TryGet("data", out var result) || !result.TryGet("results", out var items)
                    || items.ValueKind != JsonValueKind.Array)
                    continue;
                var names = result.TryGet("creator_player_link_details", out var creators) && creators.ValueKind == JsonValueKind.Array
                    ? creators.EnumerateArray().Select(link => link.TryGet("public_data", out var data) ? data : default)
                        .Where(data => data.ValueKind == JsonValueKind.Object && data.Text("steamid").Length > 0)
                        .DistinctBy(data => data.Text("steamid"))
                        .ToDictionary(data => data.Text("steamid"), data => data.Text("persona_name"))
                    : new Dictionary<string, string>();
                return new(
                    items.EnumerateArray()
                        .Where(item => item.Number("consumer_appid") == Workshop.AppId && item.Number("file_type") == 2
                            && item.Number("publishedfileid") > 0 && item.Number("banned") == 0)
                        .Select(item => new WorkshopCollectionCard((ulong)item.Number("publishedfileid"), item.Text("title"),
                            item.Text("short_description"), (int)item.Number("num_children"),
                            names.GetValueOrDefault(item.Text("creator")) ?? "", (ulong)Math.Max(0, item.Number("creator"))))
                        .DistinctBy(item => item.Id).ToList(),
                    Math.Max(1, (int)result.Number("current_page")), Math.Max(1, (int)result.Number("total_pages")),
                    ParseTagFacets(document.RootElement), ParseDlcFacets(document.RootElement, queries));
            }
        }
        throw new InvalidDataException("Steam's collection results were unavailable.");
    }

    static IReadOnlyList<WorkshopCollectionTagGroup> ParseTagFacets(JsonElement root)
    {
        if (!root.TryGet("loaderData", out var loaders) || loaders.ValueKind != JsonValueKind.Array) return [];
        foreach (var loader in loaders.EnumerateArray())
        {
            if (loader.ValueKind != JsonValueKind.String || loader.GetString() is not { Length: > 0 } json) continue;
            using var payload = JsonDocument.Parse(json);
            if (!payload.RootElement.TryGet("declaredTags", out var declared)
                || !declared.TryGet("collection_tags", out var facets) || facets.ValueKind != JsonValueKind.Array)
                continue;
            return facets.EnumerateArray()
                .Where(group => group.TryGet("tags", out var tags) && tags.ValueKind == JsonValueKind.Array)
                .Select(group => new WorkshopCollectionTagGroup(group.Text("name"), group.GetProperty("tags")
                    .EnumerateArray().Where(tag => !tag.TryGet("admin_only", out var admin) || admin.ValueKind != JsonValueKind.True)
                    .Select(tag => tag.Text("name")).Where(name => name.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList()))
                .Where(group => group.Tags.Count > 0).ToList();
        }
        return [];
    }

    static IReadOnlyList<WorkshopCollectionDlc> ParseDlcFacets(JsonElement root, JsonElement queries)
    {
        if (!root.TryGet("loaderData", out var loaders) || loaders.ValueKind != JsonValueKind.Array) return [];
        foreach (var loader in loaders.EnumerateArray())
        {
            if (loader.ValueKind != JsonValueKind.String || loader.GetString() is not { Length: > 0 } json) continue;
            using var data = JsonDocument.Parse(json);
            if (!data.RootElement.TryGet("availableRequiredDLC", out var dlc) || dlc.ValueKind != JsonValueKind.Array) continue;

            var names = new Dictionary<uint, string>();
            foreach (var query in queries.EnumerateArray())
            {
                if (!query.TryGet("queryKey", out var key) || key.ValueKind != JsonValueKind.Array || key.GetArrayLength() == 0 ||
                    key[0].ValueKind != JsonValueKind.String || key[0].GetString() != "StoreItem" ||
                    !query.TryGet("state", out var state) || !state.TryGet("data", out var item) ||
                    item.Number("appid") is not (> 0 and <= uint.MaxValue) || item.Text("name") is not { Length: > 0 } name)
                    continue;
                names[(uint)item.Number("appid")] = name.StartsWith("UBOAT - ", StringComparison.OrdinalIgnoreCase) ? name[8..] : name;
            }

            return dlc.EnumerateArray().Select(item => item.Number("appid")).Where(id => id is > 0 and <= uint.MaxValue)
                .Select(id => (uint)id).Distinct()
                .Select(id => new WorkshopCollectionDlc(id, names.GetValueOrDefault(id) ?? $"Steam DLC #{id}")).ToList();
        }
        return [];
    }

    public async Task<WorkshopCollection?> ReadAsync(ulong id, CancellationToken cancel)
    {
        var workshop = new Workshop(http);
        var summary = (await workshop.DetailsAsync([id], cancel)).FirstOrDefault();
        if (summary is null) return null;
        var children = await ReadChildrenAsync(id, cancel);
        if (children is null) return null;

        var mods = new List<ulong>();
        var visited = new HashSet<ulong> { id };
        var seenMods = new HashSet<ulong>();
        await AddChildren(children);

        var details = (await workshop.DetailsAsync(mods, cancel)).ToDictionary(item => item.Id);
        return new(id, summary.Title, summary.Description, mods.Select(mod =>
        {
            var key = mod.ToString(CultureInfo.InvariantCulture);
            return new PackEntry(key, 0, details.GetValueOrDefault(mod)?.Title ?? key);
        }).ToList(), summary.Creator);

        async Task AddChildren(IReadOnlyList<(ulong Id, bool IsCollection)> entries)
        {
            foreach (var child in entries)
            {
                if (!child.IsCollection)
                {
                    if (seenMods.Add(child.Id)) mods.Add(child.Id);
                    continue;
                }
                if (!visited.Add(child.Id)) continue;
                if (visited.Count > 32) throw new InvalidDataException("This collection links to more than 32 collections.");
                var nested = await ReadChildrenAsync(child.Id, cancel)
                    ?? throw new InvalidDataException($"Linked collection {child.Id} is unavailable.");
                await AddChildren(nested);
            }
        }
    }

    internal async Task<ulong> ReadOwnerIdAsync(ulong id, CancellationToken cancel) =>
        (await new Workshop(http).DetailsAsync([id], cancel)).FirstOrDefault()?.Creator ?? 0;

    async Task<IReadOnlyList<(ulong Id, bool IsCollection)>?> ReadChildrenAsync(ulong id, CancellationToken cancel)
        => (await ReadChildrenBatchAsync([id], cancel)).GetValueOrDefault(id);

    public async Task<Dictionary<ulong, IReadOnlyList<ulong>>> ReadMembershipAsync(IEnumerable<ulong> ids, CancellationToken cancel)
    {
        var roots = ids.Distinct().ToList();
        var members = new Dictionary<ulong, IReadOnlyList<(ulong Id, bool IsCollection)>>();
        var requested = new HashSet<ulong>();
        var pending = roots;
        while (pending.Count > 0 && requested.Count < 150)
        {
            var batch = pending.Where(id => !requested.Contains(id)).Take(150 - requested.Count).ToList();
            if (batch.Count == 0) break;
            requested.UnionWith(batch);
            var discovered = new Dictionary<ulong, IReadOnlyList<(ulong Id, bool IsCollection)>>();
            foreach (var chunk in batch.Chunk(50))
                foreach (var pair in await ReadChildrenBatchAsync(chunk, cancel))
                    members[pair.Key] = discovered[pair.Key] = pair.Value;
            pending = discovered.Values.SelectMany(children => children).Where(child => child.IsCollection)
                .Select(child => child.Id).Distinct().Where(id => !requested.Contains(id)).ToList();
        }

        var result = new Dictionary<ulong, IReadOnlyList<ulong>>();
        foreach (var root in roots)
        {
            var seen = new HashSet<ulong>();
            var mods = new HashSet<ulong>();
            if (Collect(root, seen, mods)) result.Add(root, mods.ToList());
        }
        return result;

        bool Collect(ulong id, HashSet<ulong> seen, HashSet<ulong> mods)
        {
            if (!members.TryGetValue(id, out var children)) return false;
            if (!seen.Add(id)) return true;
            foreach (var child in children)
            {
                if (!child.IsCollection) mods.Add(child.Id);
                else if (!Collect(child.Id, seen, mods)) return false;
            }
            return true;
        }
    }

    async Task<Dictionary<ulong, IReadOnlyList<(ulong Id, bool IsCollection)>>> ReadChildrenBatchAsync(
        IReadOnlyList<ulong> ids, CancellationToken cancel)
    {
        var fields = new Dictionary<string, string> { ["collectioncount"] = ids.Count.ToString(CultureInfo.InvariantCulture) };
        for (var i = 0; i < ids.Count; i++) fields[$"publishedfileids[{i}]"] = ids[i].ToString(CultureInfo.InvariantCulture);
        using var form = new FormUrlEncodedContent(fields);
        using var response = await http.PostAsync(CollectionApi, form, cancel);
        response.EnsureSuccessStatusCode();
        return ParseChildrenBatch(await response.Content.ReadAsStringAsync(cancel));
    }

    public static IReadOnlyList<(ulong Id, bool IsCollection)>? ParseChildren(string json, ulong id) =>
        ParseChildrenBatch(json).GetValueOrDefault(id);

    static Dictionary<ulong, IReadOnlyList<(ulong Id, bool IsCollection)>> ParseChildrenBatch(string json)
    {
        using var document = JsonDocument.Parse(json);
        var result = new Dictionary<ulong, IReadOnlyList<(ulong Id, bool IsCollection)>>();
        if (!document.RootElement.TryGet("response", out var response)
            || !response.TryGet("collectiondetails", out var details) || details.ValueKind != JsonValueKind.Array)
            return result;
        foreach (var collection in details.EnumerateArray())
        {
            var id = collection.Number("publishedfileid");
            if (id <= 0 || collection.Number("result") != 1) continue;
            var list = collection.TryGet("children", out var children) && children.ValueKind == JsonValueKind.Array
                ? children.EnumerateArray().Where(child => child.Number("publishedfileid") > 0)
                .OrderBy(child => child.Number("sortorder"))
                .Select(child => ((ulong)child.Number("publishedfileid"), child.Number("filetype") == 2)).ToList() : [];
            result.TryAdd((ulong)id, list);
        }
        return result;
    }
}

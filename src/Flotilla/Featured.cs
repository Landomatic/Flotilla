using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Flotilla.Steam;

namespace Flotilla;

public sealed class Featured(HttpClient http, string? localPlaylist = null)
{
    internal const string PreviewFlag = "--featured-preview";
    internal const string PreviewPlaylist = "Featured preview.txt";

    const string Url = "https://raw.githubusercontent.com/Landomatic/Flotilla/main/featured.txt";

    const string DetailsApi = "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/";
    const string Community = "https://steamcommunity.com/sharedfiles/filedetails/?id=";
    static readonly Regex OpenGraph = new(
        """<meta\s+property=["']og:(?<key>title|description|image)["']\s+content="(?<value>[^"]*)"[^>]*>""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    string? etag;

    internal async Task<IReadOnlyList<WorkshopItem>> ResolveAsync(IReadOnlyList<ulong> ids,
        Func<IReadOnlyList<ulong>, Task<IReadOnlyList<WorkshopItem>?>> readSteamItems, CancellationToken cancel)
    {
        var items = new Dictionary<ulong, WorkshopItem>();
        var form = ids.Select((id, index) => new KeyValuePair<string, string>($"publishedfileids[{index}]", id.ToString()))
            .Prepend(new("itemcount", ids.Count.ToString()));
        try
        {
            using var body = new FormUrlEncodedContent(form);
            using var response = await http.PostAsync(DetailsApi, body, cancel);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            if (json.RootElement.TryGet("response", out var result) &&
                result.TryGet("publishedfiledetails", out var details) && details.ValueKind == JsonValueKind.Array)
                foreach (var detail in details.EnumerateArray())
                    if (detail.Number("result") == 1 && ulong.TryParse(detail.Text("publishedfileid"), out var id) &&
                        ids.Contains(id) && detail.Text("title") is { Length: > 0 } title)
                        items[id] = DisplayItem(id, title, detail.Text("description"), detail.Text("preview_url"));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException) { }

        var missing = ids.Where(id => !items.TryGetValue(id, out var item) || item.PreviewUrl.Length == 0).ToList();
        if (!cancel.IsCancellationRequested && await readSteamItems(missing) is { } fromSteam)
            foreach (var item in fromSteam)
                items[item.Id] = item;

        foreach (var id in ids)
        {
            if (items.TryGetValue(id, out var existing) && existing.PreviewUrl.Length > 0) continue;
            try
            {
                using var page = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                page.CancelAfter(TimeSpan.FromSeconds(4));
                using var response = await http.GetAsync(Community + id, page.Token);
                if (response.StatusCode == HttpStatusCode.TooManyRequests) break;
                if (!response.IsSuccessStatusCode) continue;
                var html = await response.Content.ReadAsStringAsync(page.Token);
                if (ParseCommunityItem(id, html) is { } item)
                    items[id] = existing is null ? item : existing with { PreviewUrl = item.PreviewUrl };
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
            if (cancel.IsCancellationRequested) break;
        }
        return [.. items.Values];
    }

    internal static WorkshopItem? ParseCommunityItem(ulong id, string html)
    {
        var metadata = OpenGraph.Matches(html).Cast<Match>()
            .DistinctBy(match => match.Groups["key"].Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(match => match.Groups["key"].Value,
                match => WebUtility.HtmlDecode(match.Groups["value"].Value).Trim(), StringComparer.OrdinalIgnoreCase);
        var title = metadata.GetValueOrDefault("title", "");
        if (title.StartsWith("Steam Community", StringComparison.OrdinalIgnoreCase))
        {
            var separator = title.IndexOf("::", StringComparison.Ordinal);
            title = separator >= 0 ? title[(separator + 2)..].Trim() : "";
        }
        if (title.Length == 0 || title.Equals("Error", StringComparison.OrdinalIgnoreCase)) return null;
        return DisplayItem(id, title, metadata.GetValueOrDefault("description", ""), metadata.GetValueOrDefault("image", ""));
    }

    internal static WorkshopItem DisplayItem(ulong id, string title, string description = "", string preview = "")
    {
        var image = Uri.TryCreate(preview, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
                    (uri.Host.EndsWith(".steamusercontent.com", StringComparison.OrdinalIgnoreCase) ||
                     uri.Host.EndsWith(".steamstatic.com", StringComparison.OrdinalIgnoreCase) ||
                     uri.Host.Equals("steamuserimages-a.akamaihd.net", StringComparison.OrdinalIgnoreCase))
            ? preview : "";
        return new WorkshopItem(id, title, description, image, 0, default, default, 0, []);
    }

    public async Task<List<ulong>?> ReadAsync()
    {
        if (localPlaylist is not null)
        {
            try { return Parse(await File.ReadAllTextAsync(localPlaylist)); }
            catch (FileNotFoundException) { return []; }
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        if (etag is not null) request.Headers.IfNoneMatch.ParseAdd(etag);

        using var response = await http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.NotModified) return null;
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            etag = null;
            return [];
        }
        response.EnsureSuccessStatusCode();

        var ids = Parse(await response.Content.ReadAsStringAsync());
        etag = response.Headers.ETag?.ToString();
        return ids;
    }

    public static List<ulong> Parse(string text) =>
        text.Split('\n')
            .Select(line => line.Split('#')[0].Trim())
            .Select(line => ulong.TryParse(line, out var id) ? id : 0)
            .Where(id => id != 0)
            .Distinct()
            .ToList();
}

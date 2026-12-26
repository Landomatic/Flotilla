using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Flotilla.Steam;

public sealed record CollectionOwner(string ProfilePath, string Name)
{
    public string Display => $"{Name}  ·  {ProfilePath[(ProfilePath.LastIndexOf('/') + 1)..]}";
}

public sealed partial class WorkshopCollections
{
    const int OwnerPageSize = 30;
    const string SteamCommunity = "https://steamcommunity.com";

    public static CollectionOwner? ParseOwner(string input)
    {
        var value = input.Trim();
        if (value.Length == 17 && ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            return new("profiles/" + value, value);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || uri.Host is not ("steamcommunity.com" or "www.steamcommunity.com") || uri.UserInfo.Length != 0)
            return null;
        var path = uri.AbsolutePath.Trim('/').Split('/');
        if (path.Length is not (2 or 3) || path.Length == 3 && path[2] != "myworkshopfiles" ||
            !OwnerHandle().IsMatch(path[1])) return null;
        return path[0] switch
        {
            "profiles" when path[1].Length == 17 && path[1].All(char.IsAsciiDigit) => new("profiles/" + path[1], path[1]),
            "id" => new("id/" + path[1], path[1]),
            _ => null
        };
    }

    public static IReadOnlyList<CollectionOwner> FindKnownOwners(string search, IEnumerable<CollectionOwner> owners)
    {
        var normalized = OwnerSearchKey(search);
        if (normalized.Length == 0) return [];
        return owners.Select(owner => (Owner: owner, Key: OwnerSearchKey(owner.Name)))
            .Where(item => item.Key.Contains(normalized, StringComparison.Ordinal))
            .OrderBy(item => item.Key == normalized ? 0 : item.Key.StartsWith(normalized, StringComparison.Ordinal) ? 1 : 2)
            .ThenBy(item => item.Owner.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(item => item.Owner).ToList();
    }

    static string OwnerSearchKey(string value) =>
        string.Concat(value.Normalize(NormalizationForm.FormKC).EnumerateRunes()
            .Where(Rune.IsLetterOrDigit).Select(rune => Rune.ToUpperInvariant(rune).ToString()));

    public async Task<WorkshopCollectionPage> BrowseOwnerAsync(CollectionOwner owner, int page, CancellationToken cancel,
        IReadOnlyCollection<string>? tags = null, IReadOnlyCollection<string>? excludedTags = null)
    {
        if (ParseOwner(SteamCommunity + "/" + owner.ProfilePath) is null)
            throw new InvalidDataException("The Steam profile link is invalid.");
        var address = $"{SteamCommunity}/{owner.ProfilePath}/myworkshopfiles/?appid={Workshop.AppId}&section=collections&numperpage={OwnerPageSize}&l=english&p={page}"
            + TagQuery(tags, excludedTags);
        return ParseOwnerPage(await http.GetStringAsync(address, cancel), page);
    }

    public static WorkshopCollectionPage ParseOwnerPage(string html, int page)
    {
        var results = OwnerCollection().Matches(html)
            .Select(match => (Id: ulong.Parse(match.Groups["id"].Value, CultureInfo.InvariantCulture), Block: match.Groups["block"].Value))
            .Select(item => new WorkshopCollectionCard(item.Id, OwnerField(item.Block, "workshopItemTitle"),
                OwnerField(item.Block, "workshopItemShortDesc"), 0, OwnerField(item.Block, "workshopItemAuthorName")))
            .Where(item => item.Title.Length > 0).DistinctBy(item => item.Id).ToList();
        var paging = OwnerPaging().Match(html);
        var total = paging.Success && int.TryParse(paging.Groups["total"].Value.Replace(",", ""), out var count)
            ? Math.Max(1, (int)Math.Ceiling(count / (double)OwnerPageSize)) : 1;
        return new(results, page, total);
    }

    static string OwnerField(string html, string name) =>
        CleanHtml(Regex.Match(html, "class=\"" + name + "\"[^>]*>(?<value>.*?)</", RegexOptions.Singleline).Groups["value"].Value);

    static string CleanHtml(string html) => WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", "")).Trim();

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex OwnerHandle();

    [GeneratedRegex("""<a\b[^>]*class="[^"]*\bworkshopItemCollection\b[^"]*"[^>]*data-appid="494840"[^>]*data-publishedfileid="(?<id>[0-9]{1,19})"[^>]*>(?<block>.*?)</a>""",
        RegexOptions.Singleline)]
    private static partial Regex OwnerCollection();

    [GeneratedRegex("""class="workshopBrowsePagingInfo"[^>]*>\s*Showing\s+[0-9,]+-[0-9,]+\s+of\s+(?<total>[0-9,]+)""")]
    private static partial Regex OwnerPaging();
}

using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Flotilla;

public sealed record Update(string Version, string Notes, string Page, string Download, long Size, string? Sha256)
{
    internal const int PopupNotesLimit = 420;
    internal IReadOnlyDictionary<string, string>? PopupSummaries { get; init; }

    internal (string Text, bool EnglishFallback) PopupNotes(string language)
    {
        if (PopupSummaries is { } summaries)
        {
            if (summaries.TryGetValue(language, out var localized)) return (localized, false);
            if (summaries.TryGetValue("en", out var english)) return (english, true);
        }

        if (Notes.Length <= PopupNotesLimit) return (Notes, false);
        var end = PopupNotesLimit - 1;
        if (char.IsHighSurrogate(Notes[end - 1])) end--;
        return (Notes[..end].TrimEnd() + "…", false);
    }
}

public sealed class Updater(HttpClient http)
{
    string? etag;
    string? latest;

    const string LatestRelease = "https://api.github.com/repos/Landomatic/Flotilla/releases/latest";
    const string Releases = "https://api.github.com/repos/Landomatic/Flotilla/releases?per_page=100";
    const string AssetName = "Flotilla.exe";
    public const string Updated = "--updated";
    const string UpgradedFrom = "--upgraded-from=";
    static readonly Version LegacyNoticeCutoff = new(1, 4, 0, 0);

    internal static bool ShouldShowLegacyNotice(string[] args, bool alreadySeen, string? executable)
    {
        if (alreadySeen || !args.Contains(Updated)) return false;

        // A bridge can forward the original version if it replaced that executable first.
        foreach (var arg in args)
        {
            if (arg.StartsWith(UpgradedFrom, StringComparison.Ordinal)
                && Version.TryParse(arg[UpgradedFrom.Length..], out var origin))
                return IsLegacyVersion(origin);
        }

        if (executable is null) return false;
        try
        {
            var file = FileVersionInfo.GetVersionInfo(executable + ".old");
            return IsLegacyVersion(new Version(file.FileMajorPart, file.FileMinorPart, file.FileBuildPart, file.FilePrivatePart));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static bool IsLegacyVersion(Version version)
    {
        var normalized = new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
        return normalized > new Version(0, 0, 0, 0) && normalized <= LegacyNoticeCutoff;
    }

    static readonly Regex Number = new(@"(\d+)\.(\d+)(?:\.(\d+)(?:\.(\d+))?)?([a-z])?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex PopupBlock = new(@"(?m)^<!-- flotilla-popup[ \t]*\r?\n([\s\S]*?)\r?\n-->\z", RegexOptions.Compiled);

    public static string Current
    {
        get
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
            return version.ToString(version.Revision > 0 ? 4 : 3);
        }
    }

    public static bool CanReplaceItself => Environment.ProcessPath is { } exe && typeof(Updater).Assembly.Location is var code
        && (code.Length == 0 || !string.Equals(Path.GetDirectoryName(code), Path.GetDirectoryName(exe), StringComparison.OrdinalIgnoreCase));

    public async Task<Update?> CheckAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestRelease);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        if (etag is not null) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        using var response = await http.SendAsync(request);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        if (response.StatusCode != System.Net.HttpStatusCode.NotModified)
        {
            response.EnsureSuccessStatusCode();
            latest = await response.Content.ReadAsStringAsync();
            etag = response.Headers.ETag?.ToString();
        }
        if (latest is null) return null;

        var update = Parse(latest);
        if (update is null || !IsNewer(update.Version, Current)
            || !ReleaseUrl(update.Page, "tag/") || !ReleaseUrl(update.Download, "download/")
            || !update.Download.EndsWith("/" + AssetName, StringComparison.OrdinalIgnoreCase)
            || update.Sha256 is not { Length: 64 } digest || !digest.All(Uri.IsHexDigit) || update.Size <= 0)
            return null;
        return update.Sha256 is { } hash && await IsRunningAsync(hash) ? null : update;
    }

    static bool ReleaseUrl(string value, string path) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.StartsWith("/Landomatic/Flotilla/releases/" + path, StringComparison.OrdinalIgnoreCase);

    static string? ownHash;

    // The running exe never changes, so it's hashed once rather than on every check.
    static async Task<bool> IsRunningAsync(string sha256)
    {
        if (!CanReplaceItself) return false;
        try
        {
            if (ownHash is null)
            {
                await using var file = new FileStream(Environment.ProcessPath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                ownHash = Convert.ToHexString(await SHA256.HashDataAsync(file));
            }
            return ownHash.Equals(sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public async Task<long?> DownloadsAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Releases);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request);
        return response.IsSuccessStatusCode ? CountDownloads(await response.Content.ReadAsStringAsync()) : null;
    }

    public static long CountDownloads(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array) return 0;

        return document.RootElement.EnumerateArray()
            .Where(release => release.TryGet("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            .SelectMany(release => release.GetProperty("assets").EnumerateArray())
            .Where(asset => asset.Text("name").Equals(AssetName, StringComparison.OrdinalIgnoreCase))
            .Sum(asset => asset.Number("download_count"));
    }

    public static Update? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.Number("draft") != 0 || root.Number("prerelease") != 0) return null;

        var version = new[] { root.Text("name"), root.Text("tag_name") }.Select(VersionIn).FirstOrDefault(v => v is not null);
        if (version is null || !root.TryGet("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;

        foreach (var asset in assets.EnumerateArray())
        {
            if (!asset.Text("name").Equals(AssetName, StringComparison.OrdinalIgnoreCase)) continue;

            var digest = asset.Text("digest");
            var notes = root.Text("body").Trim();
            var popup = PopupBlock.Match(notes);
            return new Update(
                version,
                popup.Success ? notes[..popup.Index].TrimEnd() : notes,
                root.Text("html_url"),
                asset.Text("browser_download_url"),
                asset.Number("size"),
                digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null)
            {
                PopupSummaries = popup.Success ? ReadPopupSummaries(popup.Groups[1].Value) : null
            };
        }
        return null;
    }

    static IReadOnlyDictionary<string, string>? ReadPopupSummaries(string value)
    {
        try
        {
            using var json = JsonDocument.Parse(value);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return null;
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in json.RootElement.EnumerateObject())
            {
                if (entry.Value.ValueKind == JsonValueKind.String && entry.Value.GetString()?.Trim() is { Length: > 0 and <= Update.PopupNotesLimit } summary)
                    result.TryAdd(entry.Name, summary);
            }
            return result;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string? VersionIn(string text) => Number.Match(text) is { Success: true } match ? match.Value.ToLowerInvariant() : null;

    public static bool IsNewer(string release, string current) => Compare(release, current) > 0;

    static int Compare(string a, string b)
    {
        var (x, y) = (Parts(a), Parts(b));
        for (var i = 0; i < x.Length; i++)
        {
            if (x[i] != y[i]) return x[i].CompareTo(y[i]);
        }
        return 0;
    }

    static int[] Parts(string version)
    {
        if (Number.Match(version) is not { Success: true } match) return [0, 0, 0, 0, 0];

        int Part(int group) => match.Groups[group].Success ? int.Parse(match.Groups[group].Value) : 0;
        var letter = match.Groups[5].Success ? char.ToLowerInvariant(match.Groups[5].Value[0]) - 'a' + 1 : 0;
        return [Part(1), Part(2), Part(3), Part(4), letter];
    }

    public static string Pending => Environment.ProcessPath! + ".new";

    public async Task<string> DownloadAsync(Update update, IProgress<double> progress, CancellationToken cancel = default)
    {
        if (!ReleaseUrl(update.Download, "download/") || !update.Download.EndsWith("/" + AssetName, StringComparison.OrdinalIgnoreCase)
            || update.Sha256 is not { Length: 64 } digest || !digest.All(Uri.IsHexDigit) || update.Size <= 0)
            throw new IOException("This release does not have a verified Flotilla executable.");
        var target = Pending;
        if (await IsDownloadedAsync(target, update, cancel)) return target;

        using var response = await http.GetAsync(update.Download, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? update.Size;
        await using (var source = await response.Content.ReadAsStreamAsync(cancel))
        await using (var file = File.Create(target))
        {
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancel)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), cancel);
                done += read;
                if (total > 0) progress.Report((double)done / total);
            }
        }

        if (update.Size > 0 && new FileInfo(target).Length != update.Size) throw Damaged(target, "it's the wrong size");
        if (update.Sha256 is { } expected)
        {
            await using var file = File.OpenRead(target);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(file, cancel));
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase)) throw Damaged(target, "its checksum doesn't match");
        }
        return target;
    }

    static async Task<bool> IsDownloadedAsync(string path, Update update, CancellationToken cancel)
    {
        if (update.Sha256 is not { } expected || !File.Exists(path) || (update.Size > 0 && new FileInfo(path).Length != update.Size)) return false;
        await using var file = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(file, cancel)).Equals(expected, StringComparison.OrdinalIgnoreCase);
    }

    static IOException Damaged(string path, string reason)
    {
        File.Delete(path);
        return new IOException($"The download was damaged ({reason}). Try again later.");
    }

    public static Process? Install(string downloaded, string arguments = "")
    {
        var current = Environment.ProcessPath!;
        var old = current + ".old";
        File.Delete(old);
        File.Move(current, old);
        try
        {
            File.Move(downloaded, current);
            return Process.Start(new ProcessStartInfo(current, arguments) { UseShellExecute = true })
                ?? throw new IOException("The updated Flotilla did not start.");
        }
        catch
        {
            if (File.Exists(current)) File.Move(current, downloaded);
            File.Move(old, current);
            throw;
        }
    }

    // Right after an update the old copy is still closing, and Windows won't delete a running exe, so keep trying for a while.
    public static Task CleanUpAsync() =>
        Environment.ProcessPath is { } path ? DeleteWhenFreeAsync(path + ".old", TimeSpan.FromSeconds(1), 30) : Task.CompletedTask;

    public static async Task<bool> DeleteWhenFreeAsync(string path, TimeSpan wait, int tries)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                return true;
            }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < tries) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
            await Task.Delay(wait);
        }
    }

    public static void CleanUpDownload()
    {
        if (Environment.ProcessPath is not { } path) return;
        try
        {
            if (File.Exists(path + ".new")) File.Delete(path + ".new");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

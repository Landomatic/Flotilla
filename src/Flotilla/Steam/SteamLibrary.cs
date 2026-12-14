using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Flotilla.Mods;

namespace Flotilla.Steam;

public static class SteamLibrary
{
    const string DefaultSteam = @"C:\Program Files (x86)\Steam";

    static readonly Regex LibraryPath = new("\"path\"\\s+\"([^\"]+)\"", RegexOptions.Compiled);

    static string Root => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string ?? DefaultSteam;

    public static IEnumerable<string> SubscriptionFiles()
    {
        var users = Path.Combine(Root, "userdata");
        return Directory.Exists(users)
            ? Directory.EnumerateDirectories(users).Select(user => Path.Combine(user, "ugc", $"{Workshop.AppId}_subscriptions.vdf")).Where(File.Exists)
            : [];
    }

    static IEnumerable<string> Libraries()
    {
        var steam = Root;
        var folders = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        return File.Exists(folders) ? [steam, .. LibraryPaths(File.ReadAllText(folders))] : [steam];
    }

    public static List<string> WorkshopFolders() => WorkshopLocations.Find(Libraries());

    internal static string? InstalledUboatVersion()
    {
        try { return InstalledUboatVersion(Libraries()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static string? InstalledUboatVersion(IEnumerable<string> libraries)
    {
        var versions = new List<string?>();
        foreach (var library in libraries.Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var steamapps = Path.Combine(library, "steamapps");
            var manifest = SteamCmd.ReadText(Path.Combine(steamapps, $"appmanifest_{Workshop.AppId}.acf"));
            var name = Regex.Match(manifest, @"""installdir""\s+""([^""]+)""").Groups[1].Value;
            if (name.Length == 0 || Path.GetFileName(name) != name || name is "." or "..") continue;
            var game = Path.Combine(steamapps, "common", name);
            if (!File.Exists(Path.Combine(game, "UBOAT.exe"))) continue;
            versions.Add(UboatVersion.ReadPlayerSettings(Path.Combine(game, "UBOAT_Data", "globalgamemanagers")));
        }
        return versions.Count == 1 ? versions[0] : null;
    }

    public static string? WorkshopFolder() => WorkshopFolders().FirstOrDefault();

    public static Dictionary<ulong, ulong> Manifests()
    {
        var result = new Dictionary<ulong, ulong>();
        foreach (var folder in WorkshopFolders())
            foreach (var pair in SteamCmd.Manifests(SteamCmd.ReadText(Path.Combine(folder, "..", "..", $"appworkshop_{Workshop.AppId}.acf"))))
                result.TryAdd(pair.Key, pair.Value);
        return result;
    }

    public static IEnumerable<string> LibraryPaths(string vdf) =>
        LibraryPath.Matches(vdf).Select(m => m.Groups[1].Value.Replace(@"\\", @"\"));
}

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Flotilla.Mods;

namespace Flotilla.Steam;

public static class SteamLibrary
{
    const string DefaultSteam = @"C:\Program Files (x86)\Steam";
    const ulong SteamAccountBase = 76561197960265728;
    static readonly Regex LoginAccount = new(@"""(?<id>[0-9]{17})""\s*\{(?<fields>[^{}]*)\}", RegexOptions.Compiled);
    static readonly Regex MostRecent = new(@"""MostRecent""\s*""1""", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static readonly Regex LibraryPath = new("\"path\"\\s+\"([^\"]+)\"", RegexOptions.Compiled);

    static string Root => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string ?? DefaultSteam;

    internal static ProcessStartInfo UboatLauncherBypass(string steamDirectory)
    {
        var start = new ProcessStartInfo(Path.Combine(steamDirectory, "steam.exe")) { UseShellExecute = false };
        start.ArgumentList.Add("-applaunch");
        start.ArgumentList.Add(Workshop.AppId.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add("-skipLauncher");
        return start;
    }

    internal static bool LaunchUboatWithoutLauncher()
    {
        try
        {
            using var process = Process.Start(UboatLauncherBypass(Root));
            return process is not null;
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static IEnumerable<string> SubscriptionFiles()
    {
        var users = Path.Combine(Root, "userdata");
        return Directory.Exists(users)
            ? Directory.EnumerateDirectories(users).Select(user => Path.Combine(user, "ugc", $"{Workshop.AppId}_subscriptions.vdf")).Where(File.Exists)
            : [];
    }

    internal static ulong? CollectionAccount()
    {
        try
        {
            const string activeKey = @"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess";
            var active = Registry.GetValue(activeKey, "ActiveUser", 0) is int id ? unchecked((uint)id) : 0;
            if (active != 0) return SteamAccountBase + active;
            var loginUsers = Path.Combine(Root, "config", "loginusers.vdf");
            if (File.Exists(loginUsers) && RecentAccount(File.ReadAllText(loginUsers)) is { } recent) return recent;
            var files = SubscriptionFiles().ToList();
            if (files.Count == 1 && uint.TryParse(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(files[0]))),
                NumberStyles.None, CultureInfo.InvariantCulture, out var onlyAccount) && onlyAccount > 0)
                return SteamAccountBase + onlyAccount;
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static ulong? RecentAccount(string vdf)
    {
        var recent = LoginAccount.Matches(vdf).Where(account => MostRecent.IsMatch(account.Groups["fields"].Value)).ToList();
        return recent.Count == 1 && ulong.TryParse(recent[0].Groups["id"].Value, NumberStyles.None,
            CultureInfo.InvariantCulture, out var id) && id > SteamAccountBase && id - SteamAccountBase <= uint.MaxValue ? id : null;
    }

    internal static HashSet<ulong>? CurrentSubscriptions(ulong? account = null)
    {
        try
        {
            account ??= CollectionAccount();
            if (account is not { } id || id <= SteamAccountBase || id - SteamAccountBase > uint.MaxValue) return null;
            var userFolder = (id - SteamAccountBase).ToString(CultureInfo.InvariantCulture);
            var file = Path.Combine(Root, "userdata", userFolder, "ugc", $"{Workshop.AppId}_subscriptions.vdf");
            return File.Exists(file) ? SteamOrder.HiddenStates(File.ReadAllText(file)).Keys.ToHashSet() : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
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

    internal static ulong InstalledWorkshopManifest(string workshopFolder, ulong id) =>
        SteamCmd.Manifests(SteamCmd.ReadText(Path.Combine(workshopFolder, "..", "..",
            $"appworkshop_{Workshop.AppId}.acf"))).GetValueOrDefault(id);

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

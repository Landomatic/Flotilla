using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Flotilla.Mods;

public static class UpgradeData
{
    public static void Migrate(string previous, string current)
    {
        var marker = Path.Combine(current, ".import-test-migrated");
        if (!Directory.Exists(previous) || File.Exists(marker)) return;
        Directory.CreateDirectory(current);

        var legacySettings = Path.Combine(previous, "settings.json");
        if (File.Exists(legacySettings)) MergeSettings(legacySettings, Path.Combine(current, "settings.json"));

        var legacyProfiles = Path.Combine(previous, "profiles.json");
        if (File.Exists(legacyProfiles))
            ProfileImport.Copy(legacyProfiles, Path.Combine(current, "profiles.json"), "Import Test");

        foreach (var name in new[] { "order.txt", "history.json", "launcher-visibility.json", "unresolved-imports.json" })
        {
            var source = Path.Combine(previous, name);
            var target = Path.Combine(current, name);
            if (File.Exists(source) && !File.Exists(target)) File.Copy(source, target);
        }

        var oldCache = Path.Combine(previous, "creator-cache");
        if (Directory.Exists(oldCache))
        {
            var newCache = Path.Combine(current, "creator-cache");
            Directory.CreateDirectory(newCache);
            foreach (var cached in new DirectoryInfo(oldCache).EnumerateFiles("*.json"))
            {
                if (!ulong.TryParse(Path.GetFileNameWithoutExtension(cached.Name), out _)
                    || (cached.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                var target = Path.Combine(newCache, cached.Name);
                if (!File.Exists(target)) cached.CopyTo(target);
            }
        }

        var oldBackups = Path.Combine(previous, "backups");
        var newBackups = Path.Combine(current, "backups");
        if (Directory.Exists(oldBackups))
        {
            Directory.CreateDirectory(newBackups);
            foreach (var backup in new DirectoryInfo(oldBackups).EnumerateDirectories())
            {
                if (!ulong.TryParse(backup.Name, out _) || !File.Exists(Path.Combine(backup.FullName, "backup.json"))) continue;
                var target = Path.Combine(newBackups, backup.Name);
                if (Directory.Exists(target)) continue;
                var staging = Path.Combine(newBackups, ".upgrade-" + Guid.NewGuid().ToString("N"));
                CopyBackup(backup, staging);
                Directory.Move(staging, target);
            }
        }

        File.WriteAllText(marker, "Flotilla Import Test data copied");
    }

    static void MergeSettings(string source, string target)
    {
        var incoming = ReadSettings(source);
        var exists = File.Exists(target);
        var existing = exists ? ReadSettings(target) : new JsonObject();
        var names = new HashSet<string>(existing.Select(pair => pair.Key), StringComparer.OrdinalIgnoreCase);
        var changed = false;
        foreach (var pair in incoming)
        {
            if (!names.Add(pair.Key)) continue;
            existing.Add(pair.Key, pair.Value?.DeepClone());
            changed = true;
        }
        if (!changed) return;
        if (exists)
        {
            var backup = target + ".before-import-test";
            if (!File.Exists(backup)) File.Copy(target, backup);
        }
        var staged = target + ".upgrade";
        File.WriteAllText(staged, existing.ToJsonString());
        File.Move(staged, target, overwrite: true);
    }

    static JsonObject ReadSettings(string file) => JsonNode.Parse(File.ReadAllText(file)) as JsonObject
        ?? throw new JsonException("Flotilla settings are invalid.");

    static void CopyBackup(DirectoryInfo source, string target)
    {
        if ((source.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("A linked backup folder needs to be copied manually.");
        Directory.CreateDirectory(target);
        foreach (var file in source.EnumerateFiles())
        {
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("A linked backup file needs to be copied manually.");
            file.CopyTo(Path.Combine(target, file.Name));
        }
        foreach (var child in source.EnumerateDirectories())
            CopyBackup(child, Path.Combine(target, child.Name));
    }
}

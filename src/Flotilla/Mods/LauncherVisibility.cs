using System.IO;
using System.Text;
using System.Text.Json;
using Flotilla.Steam;

namespace Flotilla.Mods;

public sealed record ParkedMod(string Key, ModSource Source, string Original, string Parked);
public sealed record LocalCopyConflict(ParkedMod Entry, string InstalledVersion, string HiddenVersion);
public sealed record RecoveredModCopy(string Path, string Version, DateTime RecoveredUtc);
public sealed record VisibilityRecord(List<string> HiddenSteam, List<ParkedMod> Local);

public sealed class LocalRestoreFolderOccupiedException(string modKey)
    : IOException($"Can't restore {modKey}: its original folder is occupied. Both copies were kept.")
{
    public string ModKey { get; } = modKey;
}

// Local files are parked outside Mods, never deleted. Steam uses disabled_locally
// only for Hidden, independently of whether the mod is loaded in modlist.txt.
public sealed class LauncherVisibility(string mods, string appData)
{
    public string HoldingFolder => Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(mods)))!, "Flotilla hidden mods");
    string RecoveryFolder => Path.Combine(Path.GetDirectoryName(HoldingFolder)!, "Flotilla recovered mods");
    public string RecordFile => Path.Combine(appData, "launcher-visibility.json");
    static readonly StringComparer Keys = StringComparer.OrdinalIgnoreCase;

    VisibilityRecord Read()
    {
        if (!File.Exists(RecordFile)) return new([], []);
        VisibilityRecord data;
        try { data = JsonSerializer.Deserialize<VisibilityRecord>(File.ReadAllText(RecordFile)) ?? throw new JsonException("Empty visibility record."); }
        catch (JsonException e) { throw new IOException("Couldn't read launcher-visibility.json. Hidden files were kept; check the holding folder. " + e.Message, e); }
        if (data.HiddenSteam is null || data.Local is null || data.Local.Any(e => e is null)) throw new IOException("Invalid visibility record; hidden files were kept.");
        if (data.Local.Select(e => e.Key).Distinct(Keys).Count() != data.Local.Count)
            throw new IOException("Duplicate hidden local-mod records need manual review. Files were kept.");
        foreach (var entry in data.Local)
        {
            if (string.IsNullOrWhiteSpace(entry.Key) || string.IsNullOrWhiteSpace(entry.Original) || string.IsNullOrWhiteSpace(entry.Parked)
                || entry.Source is not (ModSource.Local or ModSource.Download)
                || !DirectChild(entry.Original, mods, entry.Key) || !DirectChild(entry.Parked, HoldingFolder, entry.Key))
                throw new IOException("Unsafe hidden-mod path in the visibility record. Files were kept for manual review.");
        }
        return data;
    }

    public IEnumerable<ModFolder> ParkedFolders()
    {
        foreach (var entry in Read().Local)
            if (File.Exists(Path.Combine(entry.Parked, "Manifest.json")))
                yield return new(entry.Key, entry.Source, entry.Parked, Manifest.Read(entry.Parked));
    }

    static bool HasTwoCopies(ParkedMod entry) =>
        File.Exists(Path.Combine(entry.Original, "Manifest.json")) && File.Exists(Path.Combine(entry.Parked, "Manifest.json"));

    public Dictionary<string, LocalCopyConflict> LocalCopyConflicts() => Read().Local.Where(HasTwoCopies)
        .ToDictionary(entry => entry.Key, DescribeCopies, Keys);

    static LocalCopyConflict DescribeCopies(ParkedMod entry) =>
        new(entry, Manifest.Read(entry.Original)?.Version ?? "", Manifest.Read(entry.Parked)?.Version ?? "");

    public string ResolveLocalCopy(LocalCopyConflict shown, bool restoreHidden)
    {
        var record = Read();
        var entry = record.Local.FirstOrDefault(entry => Keys.Equals(entry.Key, shown.Entry.Key));
        if (entry != shown.Entry || !HasTwoCopies(shown.Entry) || DescribeCopies(shown.Entry) != shown)
            throw new IOException("The local copies changed. Refresh the Installed list and try again.");
        ValidateTree(entry.Original);
        ValidateTree(entry.Parked);
        var keptPath = NewRecoveryPath(entry.Key);
        var moves = new List<(string From, string To)> { (restoreHidden ? entry.Original : entry.Parked, keptPath) };
        if (restoreHidden) moves.Add((entry.Parked, entry.Original));
        record.Local.Remove(entry);
        ApplyCopyMoves(moves, record);
        return keptPath;
    }

    string NewRecoveryPath(string key) => Path.Combine(RecoveryFolder, Guid.NewGuid().ToString("N"), key);

    public IReadOnlyList<RecoveredModCopy> RecoveredCopies(string key)
    {
        var root = new DirectoryInfo(RecoveryFolder);
        if (!root.Exists) return [];
        ValidateParents(root.FullName);
        var copies = new List<RecoveredModCopy>();
        foreach (var batch in root.EnumerateDirectories())
        {
            if (!Guid.TryParseExact(batch.Name, "N", out _) || (batch.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            var path = Path.Combine(batch.FullName, key);
            if (DirectChild(path, batch.FullName, key) && ReadRecoveredCopy(path, batch) is { } copy) copies.Add(copy);
        }
        return copies.OrderByDescending(copy => copy.RecoveredUtc).ThenBy(copy => copy.Path, Keys).ToList();
    }

    static RecoveredModCopy? ReadRecoveredCopy(string path, DirectoryInfo batch)
    {
        var folder = new DirectoryInfo(path);
        if (!folder.Exists || (folder.Attributes & FileAttributes.ReparsePoint) != 0
            || !File.Exists(Path.Combine(path, "Manifest.json"))) return null;
        // The containing GUID folder is created when Flotilla recovers the copy,
        // whereas moving the mod folder itself preserves its original timestamps.
        return new(path, Manifest.Read(path)?.Version ?? "", batch.CreationTimeUtc);
    }

    public void RestoreRecoveredCopy(ModFolder current, RecoveredModCopy selected)
    {
        if (current.Source is not (ModSource.Local or ModSource.Download) || current.Path is null)
            throw new IOException("Only a local mod folder can be swapped with a recovered copy.");
        var batch = new DirectoryInfo(Path.GetDirectoryName(selected.Path)!);
        if (!Guid.TryParseExact(batch.Name, "N", out _) || !DirectChild(batch.FullName, RecoveryFolder, batch.Name)
            || !DirectChild(selected.Path, batch.FullName, current.Key))
            throw new IOException("The selected copy is outside this mod's recovery folder.");
        ValidateParents(batch.FullName);
        if (ReadRecoveredCopy(selected.Path, batch) != selected)
            throw new IOException("The recovered copy changed. Open the list again and choose a copy.");
        ValidateTree(selected.Path);

        var record = Read();
        var entry = record.Local.FirstOrDefault(item => Keys.Equals(item.Key, current.Key));
        var original = Path.GetFullPath(Path.Combine(mods, current.Key));
        var currentPath = Path.GetFullPath(current.Path);
        var parked = entry is not null && Keys.Equals(currentPath, entry.Parked);
        if (!DirectChild(original, mods, current.Key) || !parked && !Keys.Equals(currentPath, original)
            || parked && Directory.Exists(original))
            throw new IOException("The current mod location changed. Refresh the Installed list and try again.");
        ValidateTree(currentPath);
        var moves = new List<(string From, string To)> { (currentPath, NewRecoveryPath(current.Key)) };
        var recordChanged = false;
        if (!parked && entry is not null)
        {
            if (Directory.Exists(entry.Parked))
            {
                ValidateTree(entry.Parked);
                moves.Add((entry.Parked, NewRecoveryPath(current.Key)));
            }
            recordChanged = record.Local.Remove(entry);
        }
        moves.Add((selected.Path, currentPath));
        ApplyCopyMoves(moves, recordChanged ? record : null);
    }

    void ApplyCopyMoves(List<(string From, string To)> moves, VisibilityRecord? next)
    {
        var writes = new Dictionary<string, byte[]>(Keys);
        if (next is not null) writes.Add(RecordFile, Encode(next));
        using var change = new Change(writes, moves, [], Path.Combine(appData, "visibility backups"),
            false, RecordFile, writeRecordAfterMoves: true);
        change.Apply();
        change.Commit();
    }

    public HashSet<string> HiddenKeys(IReadOnlyList<string> subscriptionFiles)
    {
        var record = Read();
        var steam = subscriptionFiles.SelectMany(file => SteamOrder.HiddenStates(File.ReadAllText(file)))
            .Where(item => item.Value).Select(item => ModFolder.SteamPrefix + item.Key).ToHashSet(Keys);
        return steam
            .Concat(record.Local.Where(e => Directory.Exists(e.Parked) && !Directory.Exists(e.Original)).Select(e => e.Key)).ToHashSet(Keys);
    }

    public Change Begin(IReadOnlyList<VisibilitySelection> selections, IReadOnlyList<string> subscriptionFiles,
        bool reorder, IEnumerable<string>? capture = null)
    {
        var record = Read();
        var next = new VisibilityRecord(selections.Where(s => s.Folder.Source == ModSource.Steam && s.State == ModActivation.Hidden)
            .Select(s => s.Folder.Key).Distinct(Keys).ToList(), [.. record.Local]);
        var moves = new List<(string From, string To)>();
        foreach (var selection in selections)
        {
            var folder = selection.Folder;
            if (folder.Source == ModSource.Steam && selection.State == ModActivation.Hidden && folder.WorkshopId is not > 0)
                throw new IOException("This Steam entry has no valid Workshop ID and cannot be hidden.");
            if (folder.Source == ModSource.Missing && selection.State == ModActivation.Hidden)
                throw new IOException("Missing files cannot be hidden from the launcher.");
            if (folder.Source is not (ModSource.Local or ModSource.Download)) continue;
            var entry = next.Local.FirstOrDefault(e => Keys.Equals(e.Key, folder.Key));
            if (entry is not null && HasTwoCopies(entry)) continue;
            if (selection.State == ModActivation.Hidden)
            {
                entry ??= new(folder.Key, folder.Source, Path.Combine(mods, folder.Key), Path.Combine(HoldingFolder, folder.Key));
                if (!DirectChild(entry.Original, mods, folder.Key) || !DirectChild(entry.Parked, HoldingFolder, folder.Key))
                    throw new IOException("Refused an unsafe local hiding path.");
                ValidateParents(Path.GetDirectoryName(entry.Parked)!);
                if (Directory.Exists(entry.Original) && Directory.Exists(entry.Parked))
                    throw new IOException($"Both copies of {folder.Key} exist. Nothing was overwritten; resolve the local folder conflict first.");
                if (!Directory.Exists(entry.Parked))
                {
                    ValidateTree(entry.Original);
                    moves.Add((entry.Original, entry.Parked));
                }
                if (!next.Local.Any(e => Keys.Equals(e.Key, folder.Key))) next.Local.Add(entry);
            }
            else if (entry is not null)
            {
                if (Directory.Exists(entry.Parked))
                {
                    if (Directory.Exists(entry.Original)) throw new LocalRestoreFolderOccupiedException(folder.Key);
                    ValidateTree(entry.Parked);
                    ValidateParents(Path.GetDirectoryName(entry.Original)!);
                    moves.Add((entry.Parked, entry.Original));
                }
                else if (!Directory.Exists(entry.Original)) throw new IOException($"The hidden files for {folder.Key} could not be found. The record was kept.");
                next.Local.Remove(entry);
            }
        }
        var writes = new Dictionary<string, byte[]>(Keys);
        var wanted = selections.Where(s => s.Folder.Source == ModSource.Steam && s.Folder.WorkshopId is > 0)
            .Select(s => (Id: s.Folder.WorkshopId!.Value, Hidden: s.State == ModActivation.Hidden)).ToList();
        var known = new HashSet<ulong>();
        foreach (var file in subscriptionFiles)
        {
            var text = File.ReadAllText(file);
            known.UnionWith(SteamOrder.HiddenStates(text).Keys);
            var updated = SteamOrder.ArrangeVisibility(text, wanted, reorder);
            if (text != updated) writes.Add(file, new UTF8Encoding(false).GetBytes(updated));
        }
        foreach (var (id, hidden) in wanted)
            if (hidden && !known.Contains(id)) throw new IOException($"Steam has no subscription record for {id}. It was not marked hidden.");
        var steamChanged = writes.Count > 0 || !new HashSet<string>(record.HiddenSteam, Keys).SetEquals(next.HiddenSteam);
        var json = Encode(next);
        if (!File.Exists(RecordFile) || !File.ReadAllBytes(RecordFile).SequenceEqual(json)) writes[RecordFile] = json;
        return new Change(writes, moves, capture ?? [], Path.Combine(appData, "visibility backups"), steamChanged, RecordFile);
    }

    static byte[] Encode(VisibilityRecord record) =>
        JsonSerializer.SerializeToUtf8Bytes(record, new JsonSerializerOptions { WriteIndented = true });

    static bool DirectChild(string path, string root, string key) =>
        !string.IsNullOrWhiteSpace(key) && Keys.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))), key)
        && Keys.Equals(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))), Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));

    static void ValidateTree(string path)
    {
        if (!File.Exists(Path.Combine(path, "Manifest.json"))) throw new IOException("No Manifest.json was found. This may be a data folder and was kept.");
        for (var parent = new DirectoryInfo(path); parent is not null; parent = parent.Parent)
            if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked folders cannot be hidden or restored automatically.");
        var pending = new Stack<string>(); pending.Push(path);
        while (pending.TryPop(out var directory))
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                var flags = File.GetAttributes(entry);
                if ((flags & FileAttributes.ReparsePoint) != 0) throw new IOException("This mod contains a linked file or folder. It was kept for manual handling.");
                if ((flags & FileAttributes.Directory) != 0) pending.Push(entry);
            }
    }

    static void ValidateParents(string path)
    {
        for (var parent = new DirectoryInfo(path); parent is not null; parent = parent.Parent)
            if (parent.Exists && (parent.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("A destination contains a linked folder. Files were kept for manual handling.");
    }

    public sealed class Change : IDisposable
    {
        readonly Dictionary<string, byte[]?> before = new(Keys);
        readonly Dictionary<string, byte[]> writes;
        readonly List<(string From, string To)> moves;
        readonly List<(string From, string To)> moved = [];
        readonly HashSet<string> written = new(Keys);
        readonly string recordFile;
        readonly bool writeRecordAfterMoves;
        bool applied;
        bool committed;
        public bool SteamChanged { get; }
        public bool LocalChanged => moves.Count > 0;
        public string BackupFolder { get; }

        internal Change(Dictionary<string, byte[]> writes, List<(string From, string To)> moves,
            IEnumerable<string> capture, string backups, bool steamChanged, string recordFile, bool writeRecordAfterMoves = false)
        {
            this.writes = writes; this.moves = moves; SteamChanged = steamChanged;
            this.recordFile = recordFile;
            this.writeRecordAfterMoves = writeRecordAfterMoves;
            foreach (var path in writes.Keys.Concat(capture).Distinct(Keys)) before[path] = File.Exists(path) ? File.ReadAllBytes(path) : null;
            BackupFolder = Path.Combine(backups, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
        }

        public void Apply()
        {
            if (applied) throw new InvalidOperationException("Visibility change was already applied.");
            if (writes.Count == 0 && moves.Count == 0 && before.Count == 0) { applied = true; return; }
            // Snapshot before any move/write. The mapping is written before moves
            // so parked files remain discoverable if the process stops mid-change.
            Directory.CreateDirectory(BackupFolder);
            var index = 0;
            foreach (var (path, bytes) in before)
            {
                if (bytes is not null) File.WriteAllBytes(Path.Combine(BackupFolder, $"{index}-{Path.GetFileName(path)}"), bytes);
                index++;
            }
            File.WriteAllText(Path.Combine(BackupFolder, "paths.json"), JsonSerializer.Serialize(before.Keys));
            if (writeRecordAfterMoves)
                File.WriteAllText(Path.Combine(BackupFolder, "moves.json"),
                    JsonSerializer.Serialize(moves.Select(move => new { move.From, move.To })));
            applied = true;
            if (!writeRecordAfterMoves && writes.TryGetValue(recordFile, out var recordBytes))
            { Write(recordFile, recordBytes); written.Add(recordFile); }
            foreach (var move in moves)
            {
                if (Directory.Exists(move.To)) throw new IOException("The destination folder became occupied; nothing was overwritten.");
                ValidateParents(Path.GetDirectoryName(move.To)!);
                Directory.CreateDirectory(Path.GetDirectoryName(move.To)!);
                Directory.Move(move.From, move.To); moved.Add(move);
            }
            foreach (var (path, bytes) in writes.Where(p => writeRecordAfterMoves || !Keys.Equals(p.Key, recordFile)))
            {
                var current = File.Exists(path) ? File.ReadAllBytes(path) : null;
                if (!(current is null && before[path] is null) && !(current?.SequenceEqual(before[path] ?? []) ?? false))
                    throw new IOException(Keys.Equals(path, recordFile) ? "The Hidden mod record changed during saving. Try again."
                        : "Steam's subscription data changed during saving. Retry after Steam settles.");
                Write(path, bytes); written.Add(path);
            }
        }

        public void Commit() { if (!applied) throw new InvalidOperationException("Change was not applied."); committed = true; }

        public void Dispose()
        {
            if (!applied || committed) return;
            var failures = new List<string>();
            foreach (var move in moved.AsEnumerable().Reverse())
                try
                {
                    if (Directory.Exists(move.From)) throw new IOException("Original path is occupied: " + move.From);
                    Directory.Move(move.To, move.From);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failures.Add(e.Message); }
            foreach (var (path, bytes) in before)
                try
                {
                    if (writes.ContainsKey(path) && !written.Contains(path)) continue;
                    if (Path.GetFileName(path) == "launcher-visibility.json" && failures.Count > 0) continue;
                    if (written.Contains(path) && (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(writes[path])))
                        throw new IOException("A file changed outside Flotilla and was kept: " + path);
                    if (bytes is null) File.Delete(path); else Write(path, bytes);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failures.Add(e.Message); }
            if (failures.Count > 0) throw new IOException("Couldn't completely restore the visibility change. Files were kept. Backup: " + BackupFolder + ". " + string.Join("; ", failures));
        }

        static void Write(string path, byte[] bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".visibility-" + Guid.NewGuid().ToString("N");
            try { File.WriteAllBytes(temporary, bytes); File.Move(temporary, path, true); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}

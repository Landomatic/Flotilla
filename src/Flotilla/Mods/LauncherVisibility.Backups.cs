using System.IO;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Flotilla.UI;

namespace Flotilla.Mods;

public sealed record RecoveryRestoreSpace(long Needed, ulong Available)
{
    public bool Fits => (ulong)Needed <= Available;

    public string Summary => string.Format(CultureInfo.GetCultureInfo(AppLanguage.Current.Code),
        AppLanguage.Text("Estimated space needed: {0:N2} MiB. Available: {1:N2} MiB."),
        Needed / (1024d * 1024), Available / (1024d * 1024));
}

public sealed partial class LauncherVisibility
{
    const string WorkshopCopyMarker = ".flotilla-workshop-copy";
    const long CompressionThreshold = 10_000_000;
    const string RecoveryArchive = "Backup.zip";
    const string RecoveryChecksum = "Backup.sha256";
    const string RecoveryDateFormat = "yyyy-MM-dd HHmmssfff'Z'";
    string WorkshopRecoveryFolder => Path.Combine(RecoveryFolder, "Workshop");
    string WorkshopRecoveryFor(ulong id) => Path.Combine(WorkshopRecoveryFolder, id.ToString(CultureInfo.InvariantCulture));

    public static string WorkshopLocalKey(ulong id) => $"FlotillaWorkshop-{id.ToString(CultureInfo.InvariantCulture)}";

    static string NewRecoveryPath(string root, string key, Manifest? manifest)
    {
        var name = SafeRecoveryLabel(manifest?.Name, SafeRecoveryLabel(key, "Mod", 64), 64);
        var version = SafeRecoveryLabel(manifest?.Version, "version unknown", 24);
        var date = DateTime.UtcNow.ToString(RecoveryDateFormat, CultureInfo.InvariantCulture);
        string path;
        do
        {
            var suffix = Guid.NewGuid().ToString("N")[..8];
            path = Path.Combine(root, $"{name} - {version} - {date} [{suffix}]");
        }
        while (Path.Exists(path));
        return Path.Combine(path, key);
    }

    static string SafeRecoveryLabel(string? value, string fallback, int limit)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        var invalid = Path.GetInvalidFileNameChars();
        var label = new string(value.Select(character => invalid.Contains(character) || char.IsControl(character)
            ? '-' : character).ToArray()).Trim(' ', '.');
        if (label.Length > limit)
            label = label[..(char.IsHighSurrogate(label[limit - 1]) ? limit - 1 : limit)].TrimEnd(' ', '.');
        return label.Length == 0 ? fallback : label;
    }

    [GeneratedRegex(@" - (?<date>[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{9}Z) \[[0-9a-f]{8}\]\z", RegexOptions.CultureInvariant)]
    private static partial Regex RecoveryBatchSuffix();

    static DateTime? RecoveryBatchDate(string name)
    {
        var match = RecoveryBatchSuffix().Match(name);
        return match.Success && DateTime.TryParseExact(match.Groups["date"].Value, RecoveryDateFormat,
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
            ? date : null;
    }

    static bool IsRecoveryBatchName(string name) => Guid.TryParseExact(name, "N", out _) || RecoveryBatchDate(name).HasValue;

    public long EstimateCopy(ModFolder source, string? workshopFolder = null) =>
        CopyInventory(BackupSource(source, workshopFolder, out _)).Sum(file => file.Length);

    public void SaveCurrentCopy(ModFolder source, string? workshopFolder = null, Func<bool>? sourceStillReady = null,
        bool compress = false)
    {
        var path = BackupSource(source, workshopFolder, out var manifest);
        var destination = source.Source == ModSource.Steam && source.WorkshopId is { } id
            ? NewRecoveryPath(WorkshopRecoveryFor(id), id.ToString(CultureInfo.InvariantCulture), manifest)
            : NewRecoveryPath(RecoveryFolder, source.Key, manifest);
        var inventory = CopyInventory(path);
        WithRecoveryStaging(staged =>
        {
            var size = inventory.Sum(file => file.Length);
            if (!(compress && size > CompressionThreshold && TryStageRecoveryArchive(path, staged, inventory, size)))
                StageFolderCopy(path, staged, inventory);
            if (!CopyInventory(path).SequenceEqual(inventory)) throw new IOException("The mod files changed during backup.");
            if (sourceStillReady?.Invoke() == false) throw new IOException("Steam changed the installed files during backup.");
            ValidateParents(Path.GetDirectoryName(destination)!);
            // Rename the whole batch so readers never see a partially copied entry.
            var batch = Path.GetDirectoryName(destination)!;
            Directory.CreateDirectory(Path.GetDirectoryName(batch)!);
            var stagedEntry = Path.Combine(Path.GetDirectoryName(staged)!, Path.GetFileName(destination));
            if (!Keys.Equals(staged, stagedEntry)) Directory.Move(staged, stagedEntry);
            Directory.Move(Path.GetDirectoryName(stagedEntry)!, batch);
        });
    }

    public IReadOnlyList<RecoveredModCopy> RecoveredWorkshopCopies(ulong? id = null)
    {
        if (!Directory.Exists(WorkshopRecoveryFolder)) return [];
        ValidateParents(WorkshopRecoveryFolder);
        var ids = id is { } one ? [one] : Directory.EnumerateDirectories(WorkshopRecoveryFolder)
            .Select(path => ulong.TryParse(Path.GetFileName(path), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0)
            .Where(number => number > 0).Distinct().ToArray();
        return ids.SelectMany(number => ReadWorkshopCopies(number))
            .OrderByDescending(copy => copy.RecoveredUtc).ThenBy(copy => copy.Path, Keys).ToList();
    }

    IEnumerable<RecoveredModCopy> ReadWorkshopCopies(ulong id)
    {
        var root = WorkshopRecoveryFor(id);
        if (!Directory.Exists(root) || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) yield break;
        foreach (var batch in new DirectoryInfo(root).EnumerateDirectories())
        {
            if (!IsRecoveryBatchName(batch.Name) || (batch.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            var path = Path.Combine(batch.FullName, id.ToString(CultureInfo.InvariantCulture));
            if (ReadRecoveredCopy(path, batch) is { } copy)
                yield return copy with { WorkshopId = id };
        }
    }

    public string OpenableRecoveryFolder(RecoveredModCopy? copy)
    {
        if (copy is not null) return ValidateRecoveryEntry(copy);
        ValidateParents(RecoveryFolder);
        return Directory.CreateDirectory(RecoveryFolder).FullName;
    }

    public long RecoveredStoredSize(RecoveredModCopy copy)
    {
        if (!copy.IsZip) return RecoveredCopySize(copy);
        var folder = ValidateRecoveryEntry(copy);
        ValidateUnlinkedTree(folder);
        return new FileInfo(Path.Combine(folder, RecoveryArchive)).Length;
    }

    public long RecoveredCopySize(RecoveredModCopy copy)
    {
        var path = ValidateRecoveryEntry(copy);
        ValidateUnlinkedTree(path);
        return new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
    }

    public RecoveryRestoreSpace EstimateRecoveryRestore(RecoveredModCopy copy)
    {
        var path = ValidateRecoveryEntry(copy, forRestore: true);
        if (!copy.IsZip) return RestoreSpace(CopyInventory(path).Sum(file => file.Length));

        using var archive = ZipFile.OpenRead(Path.Combine(path, RecoveryArchive));
        return RestoreSpace(UnpackedSize(archive));
    }

    RecoveryRestoreSpace RestoreSpace(long needed)
    {
        // The staged restore sits next to the Mods folder. Query its actual volume, including network paths.
        if (!GetDiskFreeSpaceExW(Path.TrimEndingDirectorySeparator(RecoveryFolder) + Path.DirectorySeparatorChar,
            out var available, out _, out _))
            throw new IOException(AppLanguage.Text("Could not check available disk space."),
                new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
        return new(needed, available);
    }

    void RequireRestoreSpace(long needed)
    {
        var space = RestoreSpace(needed);
        if (!space.Fits)
            throw new IOException(AppLanguage.Text("There is not enough disk space to restore this copy.") + " " + space.Summary);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetDiskFreeSpaceExW(string directory, out ulong available, out ulong total, out ulong free);

    public void RecycleRecoveredCopy(RecoveredModCopy copy, Action<string> recycle)
    {
        var path = ValidateRecoveryEntry(copy);
        ValidateUnlinkedTree(path);
        recycle(path);
        if (Directory.Exists(path)) throw new IOException("The recovered copy was not moved to the Recycle Bin.");
        var batch = Path.GetDirectoryName(path)!;
        try
        {
            ValidateParents(batch);
            if (Directory.Exists(batch) && !Directory.EnumerateFileSystemEntries(batch).Any())
                Directory.Delete(batch, recursive: false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The copy was already recycled. A busy or repopulated batch can be kept.
        }
    }

    string ValidateRecoveryEntry(RecoveredModCopy copy, bool forRestore = false)
    {
        var batch = new DirectoryInfo(Path.GetDirectoryName(copy.Path)!);
        var root = copy.WorkshopId is { } id ? WorkshopRecoveryFor(id) : RecoveryFolder;
        var key = copy.WorkshopId?.ToString(CultureInfo.InvariantCulture) ?? Path.GetFileName(copy.Path);
        if (!IsRecoveryBatchName(batch.Name) || !DirectChild(batch.FullName, root, batch.Name)
            || !DirectChild(copy.Path, batch.FullName, key))
            throw new IOException("The selected folder is outside Flotilla's recovery archive.");
        ValidateParents(batch.FullName);
        var found = ReadRecoveredCopy(copy.Path, batch);
        if (forRestore && found?.ChecksumMissing == true)
            throw new IOException(AppLanguage.Text("Restore requires the matching Backup.sha256 file."));
        if (found is null || (found with { WorkshopId = copy.WorkshopId }) != copy)
            throw new IOException("The selected recovered copy changed. Open the list and select it again.");
        return copy.Path;
    }

    public void RestoreWorkshopCopy(RecoveredModCopy selected, IEnumerable<string> capture, Action verify, Action<string> saveOff)
    {
        if (selected.WorkshopId is not > 0)
            throw new IOException("The selected Workshop backup changed. Open the list again.");
        var recoveryPath = ValidateRecoveryEntry(selected, forRestore: true);
        var id = selected.WorkshopId.Value;
        var key = WorkshopLocalKey(id);
        var target = Path.GetFullPath(Path.Combine(mods, key));
        var record = Read();
        var parked = record.Local.FirstOrDefault(entry => Keys.Equals(entry.Key, key));
        var moves = new List<(string From, string To)>();
        foreach (var current in new[] { target, parked?.Parked })
        {
            if (current is null || !Directory.Exists(current)) continue;
            ValidateTree(current);
            var marker = Path.Combine(current, WorkshopCopyMarker);
            if (!File.Exists(marker) || File.ReadAllText(marker) != id.ToString(CultureInfo.InvariantCulture))
                throw new IOException("An unrelated local folder already uses this mod name. Both folders were kept.");
            moves.Add((current, NewRecoveryPath(RecoveryFolder, key, Manifest.Read(current))));
        }
        if (parked is not null) record.Local.Remove(parked);
        WithStagedRecovery(recoveryPath, staged =>
        {
            using (var marker = new FileStream(Path.Combine(staged, WorkshopCopyMarker), FileMode.CreateNew))
            using (var writer = new StreamWriter(marker)) writer.Write(id.ToString(CultureInfo.InvariantCulture));
            // Imported local copies can still identify their original Workshop item.
            var manifestPath = Path.Combine(staged, "Manifest.json");
            var options = new System.Text.Json.JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = System.Text.Json.JsonCommentHandling.Skip };
            var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(manifestPath), documentOptions: options)?.AsObject()
                ?? throw new IOException("The Workshop mod manifest is invalid.");
            manifest["steamFileId"] = id;
            File.WriteAllText(manifestPath, manifest.ToJsonString());
            verify();
            moves.Add((staged, target));
            ApplyCopyMoves(moves, parked is null ? null : record, capture, verify, () => saveOff(key));
        });
    }

    string BackupSource(ModFolder source, string? workshopFolder, out Manifest manifest)
    {
        if (source.Path is not { } path || Manifest.Read(path) is not { } found)
            throw new IOException("The mod has no complete folder with a readable manifest.");
        manifest = found;
        if (source.Source == ModSource.Steam && workshopFolder is not null && source.WorkshopId is > 0
            && DirectChild(path, workshopFolder, source.WorkshopId.Value.ToString(CultureInfo.InvariantCulture))) return path;
        if (source.Source is ModSource.Local or ModSource.Download)
        {
            if (DirectChild(path, mods, source.Key)) return path;
            if (DirectChild(path, HoldingFolder, source.Key)
                && Read().Local.Any(entry => Keys.Equals(entry.Key, source.Key) && Keys.Equals(entry.Parked, path))) return path;
        }
        throw new IOException("The mod is outside its expected local or Workshop folder.");
    }

    static List<(string Relative, long Length, DateTime Modified)> CopyInventory(string root)
    {
        ValidateTree(root);
        return new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories)
            .Select(file => (Path.GetRelativePath(root, file.FullName), file.Length, file.LastWriteTimeUtc))
            .OrderBy(file => file.Item1, Keys).ToList();
    }

    static void StageFolderCopy(string source, string copy, List<(string Relative, long Length, DateTime Modified)> inventory)
    {
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(copy, Path.GetRelativePath(source, directory)));
        foreach (var file in inventory)
        {
            var from = CheckedSourceFile(source, file.Relative);
            var to = Path.Combine(copy, file.Relative);
            File.Copy(from, to);
            File.SetLastWriteTimeUtc(to, file.Modified);
        }
    }

    static string CheckedSourceFile(string source, string relative)
    {
        var path = Path.Combine(source, relative);
        ValidateParents(Path.GetDirectoryName(path)!);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("A source file became a link during backup.");
        return path;
    }

    static bool TryStageRecoveryArchive(string source, string staged,
        List<(string Relative, long Length, DateTime Modified)> inventory, long originalSize)
    {
        var path = Path.Combine(staged, RecoveryArchive);
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
                archive.CreateEntry(ZipEntryName(Path.GetRelativePath(source, directory)) + "/");
            foreach (var file in inventory)
                archive.CreateEntryFromFile(CheckedSourceFile(source, file.Relative), ZipEntryName(file.Relative), CompressionLevel.Optimal);
        }

        const int checksumSize = 64;
        if (new FileInfo(path).Length >= originalSize - checksumSize)
        {
            File.Delete(path);
            return false;
        }
        using var stream = File.OpenRead(path);
        File.WriteAllText(Path.Combine(staged, RecoveryChecksum), ArchiveChecksum(stream));
        return true;
    }

    static string ZipEntryName(string relative) => relative.Replace(Path.DirectorySeparatorChar, '/');

    static string ArchiveChecksum(Stream stream) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));

    static bool IsRegularFile(string path) =>
        File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;

    static long UnpackedSize(ZipArchive archive) =>
        archive.Entries.Where(entry => entry.Name.Length != 0).Sum(entry => entry.Length);

    static Manifest? ReadRecoveryArchiveManifest(string folder)
    {
        var path = Path.Combine(folder, RecoveryArchive);
        try
        {
            using var archive = ZipFile.OpenRead(path);
            if (archive.GetEntry("Manifest.json") is not { } entry) return null;
            using var reader = new StreamReader(entry.Open());
            return Manifest.Parse(reader.ReadToEnd());
        }
        catch (Exception error) when (error is IOException or InvalidDataException
            or System.Text.Json.JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    void ExtractRecoveryArchive(string source, string staged)
    {
        ValidateUnlinkedTree(source);
        var checksumPath = Path.Combine(source, RecoveryChecksum);
        if (!IsRegularFile(checksumPath))
            throw new IOException(AppLanguage.Text("Restore requires the matching Backup.sha256 file."));
        var checksum = File.ReadAllText(checksumPath);
        using var stream = File.OpenRead(Path.Combine(source, RecoveryArchive));
        if (!StringComparer.Ordinal.Equals(ArchiveChecksum(stream), checksum))
            throw new IOException(UI.AppLanguage.Text("The recovered ZIP failed its integrity check."));
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        RequireRestoreSpace(UnpackedSize(archive));
        archive.ExtractToDirectory(staged);
        if (Manifest.Read(staged) is null)
            throw new IOException(UI.AppLanguage.Text("The recovered ZIP does not have a readable mod manifest."));
    }

    void WithStagedRecovery(string source, Action<string> apply) => WithRecoveryStaging(staged =>
    {
        if (File.Exists(Path.Combine(source, "Manifest.json")))
        {
            var inventory = CopyInventory(source);
            RequireRestoreSpace(inventory.Sum(file => file.Length));
            StageFolderCopy(source, staged, inventory);
            if (!CopyInventory(source).SequenceEqual(inventory)) throw new IOException("The mod files changed during backup.");
        }
        else
            ExtractRecoveryArchive(source, staged);
        apply(staged);
    });

    void WithRecoveryStaging(Action<string> apply)
    {
        var staging = Path.Combine(RecoveryFolder, ".staging-" + Guid.NewGuid().ToString("N"));
        ValidateParents(RecoveryFolder);
        Directory.CreateDirectory(staging);
        var copy = Path.Combine(staging, "copy");
        try
        {
            Directory.CreateDirectory(copy);
            apply(copy);
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}

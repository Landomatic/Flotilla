using System.IO;
using Flotilla.Mods;
using Flotilla.Steam;
using Flotilla.UI;
using Microsoft.VisualBasic.FileIO;

namespace Flotilla;

public sealed record ModBackupTarget(ModFolder Folder, string Name, string? WorkshopFolder, ulong SteamManifest);
public sealed record ModBackupPlan(IReadOnlyList<ModBackupTarget> Targets, IReadOnlyList<string> Skipped, long Bytes);
public sealed record ModBackupResult(IReadOnlyList<string> Saved, IReadOnlyList<string> Failed);
public sealed record RecoveredCopyRemovalResult(int Removed, IReadOnlyList<string> Failed);

public sealed partial class Library
{
    static bool BackupError(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or System.Text.Json.JsonException or InvalidOperationException or OverflowException or OperationCanceledException;

    public void OpenRecoveredModsFolder(RecoveredModCopy? copy = null)
    {
        try
        {
            var path = visibility.OpenableRecoveryFolder(copy);
            if (!Shell.Open(path)) throw new IOException(path);
        }
        catch (Exception error) when (BackupError(error))
        { Status.Warn(string.Format(AppLanguage.Text("Could not open the recovery folder: {0}"), error.Message)); }
    }

    public Task<long> RecoveredCopySizeAsync(IReadOnlyList<RecoveredModCopy> copies) =>
        Task.Run(() => copies.Sum(visibility.RecoveredCopySize));

    public Task<long> RecoveredStoredSizeAsync(RecoveredModCopy copy) =>
        Task.Run(() => visibility.RecoveredStoredSize(copy));

    public Task<RecoveryRestoreSpace> EstimateRecoveryRestoreAsync(RecoveredModCopy copy) =>
        Task.Run(() => visibility.EstimateRecoveryRestore(copy));

    public async Task<RecoveredCopyRemovalResult> RecycleRecoveredCopiesAsync(IReadOnlyList<RecoveredModCopy> copies)
    {
        if (Busy) throw new InvalidOperationException(AppLanguage.Text("Wait for the current mod operation to finish."));
        if (!Environment.UserInteractive) throw new InvalidOperationException("The Recycle Bin requires an interactive Windows session.");
        Importing = true;
        try
        {
            return await Task.Run(() =>
            {
                var removed = 0;
                var failed = new List<string>();
                foreach (var copy in copies)
                {
                    var name = copy.Name.Length > 0 ? copy.Name : Path.GetFileName(copy.Path);
                    var label = $"{name} · {DisplayCopyVersion(copy.Version)} · {copy.RecoveredUtc.ToLocalTime():g}";
                    try
                    {
                        visibility.RecycleRecoveredCopy(copy, path => FileSystem.DeleteDirectory(path,
                            UIOption.AllDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException));
                        removed++;
                    }
                    catch (Exception error) when (BackupError(error)) { failed.Add($"{label} — {error.Message}"); }
                }
                return new RecoveredCopyRemovalResult(removed, failed);
            });
        }
        finally { Importing = false; }
    }

    ModBackupTarget BackupTarget(ModFolder source, string name, IReadOnlyList<string> workshopFolders)
    {
        if (source.Source != ModSource.Steam) return new(source, name, null, 0);
        var parent = Path.GetDirectoryName(source.Path);
        if (parent is null || !workshopFolders.Contains(parent, StringComparer.OrdinalIgnoreCase) || source.WorkshopId is not > 0)
            throw new IOException(AppLanguage.Text("Steam has not finished installing this mod."));
        var manifest = SteamLibrary.InstalledWorkshopManifest(parent, source.WorkshopId.Value);
        if (manifest == 0) throw new IOException(AppLanguage.Text("Steam has not finished installing this mod."));
        return new(source, name, parent, manifest);
    }

    void SaveBackup(ModBackupTarget target, bool compress)
    {
        bool Ready() => target.WorkshopFolder is null || SteamLibrary.InstalledWorkshopManifest(
            target.WorkshopFolder, target.Folder.WorkshopId!.Value) == target.SteamManifest;
        if (!Ready()) throw new IOException(AppLanguage.Text("Steam changed the installed version. Try again."));
        visibility.SaveCurrentCopy(target.Folder, target.WorkshopFolder, Ready, compress);
    }

    public async Task<string?> SaveCurrentCopyAsync(InstalledMod mod)
    {
        if (Busy) return AppLanguage.Text("Wait for the current mod operation to finish.");
        Importing = true;
        try
        {
            var source = mod.Folder;
            var name = mod.Name;
            var compress = Settings.CompressRecoveredCopies;
            await Task.Run(() => SaveBackup(BackupTarget(source, name,
                source.Source == ModSource.Steam ? SteamLibrary.WorkshopFolders() : []), compress));
            return null;
        }
        catch (Exception error) when (BackupError(error))
        { return string.Format(AppLanguage.Text("Could not save the current copy: {0}"), error.Message); }
        finally { Importing = false; }
    }

    public Task<ModBackupPlan> PlanBackupsAsync(bool enabledOnly)
    {
        var candidates = Installed.Where(mod => !enabledOnly || mod.Enabled).Select(mod => (mod.Folder, mod.Name)).ToList();
        return Task.Run(() =>
        {
            List<string> folders = [];
            string? steamLookupError = null;
            if (candidates.Any(candidate => candidate.Folder.Source == ModSource.Steam))
            {
                try { folders = SteamLibrary.WorkshopFolders(); }
                catch (Exception error) when (BackupError(error)) { steamLookupError = error.Message; }
            }
            var targets = new List<ModBackupTarget>();
            var skipped = new List<string>();
            var bytes = 0L;
            foreach (var (folder, name) in candidates)
            {
                try
                {
                    if (folder.Source == ModSource.Steam && steamLookupError is not null) throw new IOException(steamLookupError);
                    var target = BackupTarget(folder, name, folders);
                    bytes = checked(bytes + visibility.EstimateCopy(folder, target.WorkshopFolder));
                    targets.Add(target);
                }
                catch (Exception error) when (BackupError(error))
                { skipped.Add($"{name} — {error.Message}"); }
            }
            return new ModBackupPlan(targets, skipped, bytes);
        });
    }

    public async Task<ModBackupResult> BackUpModsAsync(ModBackupPlan plan)
    {
        if (Busy) throw new InvalidOperationException(AppLanguage.Text("Wait for the current mod operation to finish."));
        Importing = true;
        try
        {
            var compress = Settings.CompressRecoveredCopies;
            return await Task.Run(() =>
            {
                var saved = new List<string>();
                var failed = new List<string>();
                foreach (var target in plan.Targets)
                {
                    try { SaveBackup(target, compress); saved.Add(target.Name); }
                    catch (Exception error) when (BackupError(error))
                    { failed.Add($"{target.Name} — {error.Message}"); }
                }
                return new ModBackupResult(saved, failed);
            });
        }
        finally { Importing = false; }
    }

    public bool WorkshopCopyEnabled(ulong id) =>
        modList.Enabled().Contains(ModFolder.SteamPrefix + id, StringComparer.OrdinalIgnoreCase);

    public async Task RestoreWorkshopCopyAsync(RecoveredModCopy copy)
    {
        if (Busy) { Status.Warn(AppLanguage.Text("Wait for the current mod operation to finish.")); return; }
        if (GameIsRunning()) { Status.Warn(AppLanguage.Text("Close UBOAT and its launcher before changing mods.")); return; }
        Importing = true;
        try
        {
            var active = modList.Enabled();
            var planned = MergeModFolders(Scan().Keys);
            await Task.Run(() => visibility.RestoreWorkshopCopy(copy,
                [Paths.ModList, Path.Combine(Paths.AppData, "order.txt"), Path.Combine(Paths.Game, "Launcher", "launcherdata")], () =>
                {
                    if (GameIsRunning() || !active.SequenceEqual(modList.Enabled(), StringComparer.OrdinalIgnoreCase))
                        throw new IOException(AppLanguage.Text("The active mod list changed. Try again."));
                }, key =>
                {
                    var order = planned.Select(item => (item.Key, item.Enabled && !item.Key.Equals(key, StringComparison.OrdinalIgnoreCase))).ToList();
                    if (!order.Any(item => item.Key.Equals(key, StringComparison.OrdinalIgnoreCase))) order.Add((key, false));
                    modList.Save(order);
                }));
            Settings.CacheStamp = null;
            Settings.Save();
            Reload();
            Status.Say(AppLanguage.Text("Workshop copy restored as a local mod and left Off."));
        }
        catch (Exception error) when (BackupError(error))
        {
            Status.Warn(string.Format(AppLanguage.Text("Could not restore the recovered copy: {0}"), error.Message));
            Rescan();
        }
        finally { Importing = false; }
    }
}

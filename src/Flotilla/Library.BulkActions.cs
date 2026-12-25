using System.IO;
using System.Text.Json;
using Flotilla.Mods;
using Flotilla.Steam;
using Flotilla.UI;
using Microsoft.VisualBasic.FileIO;

namespace Flotilla;

public sealed partial class Library
{
    public HashSet<ulong> ManagedDownloadIds()
    {
        var previous = new SteamCmd(Path.Combine(Paths.ImportTestData, "steamcmd"));
        return steam.InstalledManifests().Concat(previous.InstalledManifests())
            .Where(item => item.Key > 0 && item.Value > 0).Select(item => item.Key).ToHashSet();
    }

    public InstalledMod? ManagedDownloadForDetails(ulong id)
    {
        var mod = Installed.FirstOrDefault(mod => mod.Source == ModSource.Download && mod.WorkshopId == id
            && !mod.IsHidden && mod.CopyConflict is null);
        return mod is not null && ManagedDownloadIds().Contains(id) ? mod : null;
    }

    public async Task RemoveManagedDownloadFromDetailsAsync(InstalledMod mod)
    {
        if (Busy) { Status.Warn(AppLanguage.Text("Wait for the current mod operation to finish.")); return; }
        if (GameIsRunning()) { Status.Warn(AppLanguage.Text("Close UBOAT and its launcher before removing mods.")); return; }
        if (mod.Source != ModSource.Download || mod.IsHidden || mod.WorkshopId is not > 0 || !Installed.Contains(mod)) return;

        Importing = true;
        try
        {
            var managed = ManagedDownloadIds();
            var conflicts = visibility.LocalCopyConflicts().Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!BulkModRemoval.CanRemove(mod.Folder, managed, conflicts)) return;
            var result = await BulkModRemoval.RunAsync([mod.Folder], SteamDirectImport.UnsubscribeAsync, GameIsRunning,
                managedDownloads: managed, mods: Paths.Mods, conflicts: conflicts,
                recycleDownload: path => FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs,
                    RecycleOption.SendToRecycleBin, UICancelOption.ThrowException));
            if (result.Failures.FirstOrDefault() is { } failure)
            {
                Status.Warn(failure.Reason);
                return;
            }
            if (!result.Removed.Contains(mod.Key)) return;
            Installed.Remove(mod);
            if (Save($"Uninstalled {mod.Name}")) Status.Say(string.Format(AppLanguage.Text("Uninstalled {0}."), mod.Name));
            SyncTiles();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Status.Warn(error.Message);
        }
        finally { Importing = false; }
    }

    public void DisableAllMods()
    {
        if (Busy) { Status.Warn(AppLanguage.Text("Wait for the current mod operation to finish.")); return; }
        if (GameIsRunning()) { Status.Warn(AppLanguage.Text("Close UBOAT and its launcher before changing mod states.")); return; }
        foreach (var mod in Installed) mod.Enabled = false;
        if (Save("Disabled all mods")) Status.Say(AppLanguage.Text("Disabled all mods. Files and saved profiles were kept."));
    }

    public void HideAllMods()
    {
        if (Busy) { Status.Warn(AppLanguage.Text("Wait for the current mod operation to finish.")); return; }
        if (GameIsRunning()) { Status.Warn(AppLanguage.Text("Close UBOAT and its launcher before changing mod states.")); return; }
        var targets = Installed.Where(m => m.CanHide).ToList();
        if (targets.Count == 0) { Status.Say(AppLanguage.Text("No installed mods can be changed.")); return; }
        var skipped = Installed.Count - targets.Count;
        foreach (var mod in targets) mod.IsHidden = true;
        if (Save("Hid all installed mods"))
            SayBulkActivation("Available mods hidden. Local copies were moved to the Hidden folder. Play UBOAT refreshes Steam if needed.", skipped);
    }

    public void TurnOnAllMods()
    {
        if (Busy) { Status.Warn(AppLanguage.Text("Wait for the current mod operation to finish.")); return; }
        if (GameIsRunning()) { Status.Warn(AppLanguage.Text("Close UBOAT and its launcher before changing mod states.")); return; }
        var targets = Installed.Where(m => m.CanHide).ToList();
        if (targets.Count == 0) { Status.Say(AppLanguage.Text("No installed mods can be changed.")); return; }
        foreach (var mod in targets) mod.Enabled = true;
        if (Save("Turned on all installed mods"))
            SayBulkActivation("Available mods turned on. Play UBOAT refreshes Steam if needed.", Installed.Count - targets.Count);
    }

    void SayBulkActivation(string message, int skipped)
    {
        var text = AppLanguage.Text(message);
        if (skipped > 0) text += " " + string.Format(AppLanguage.Text("Skipped missing or invalid entries: {0}."), skipped);
        Status.Say(text);
    }

    public async Task<string?> DeleteAllModsAsync(IReadOnlyList<ModFolder> confirmed, IReadOnlySet<ulong> managedDownloads,
        IReadOnlySet<string> keptConflicts)
    {
        if (Busy) return "Wait for the current mod operation to finish.";
        if (GameIsRunning()) return AppLanguage.Text("Close UBOAT and its launcher before removing mods.");
        // Reject a stale confirmation if the library changed while the dialog was open.
        var current = Installed.Select(m => m.Folder).ToList();
        if (!confirmed.SequenceEqual(current)) return "The installed list changed. Review Delete all mods again.";
        if (confirmed.Count == 0) return "There are no mods to delete.";
        // Use the exact ownership snapshot from the confirmation, and require its
        // supporting record still to exist before any recorded download is removed.
        var receipts = ManagedDownloadIds();
        if (confirmed.Any(m => m.Source == ModSource.Download && managedDownloads.Contains(m.WorkshopId ?? 0) && !receipts.Contains(m.WorkshopId ?? 0)))
            return "Download records changed. Nothing was deleted; review the confirmation again.";
        var conflicts = visibility.LocalCopyConflicts().Keys.Concat(keptConflicts).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!confirmed.Any(m => BulkModRemoval.CanRemove(m, managedDownloads, conflicts))) return "Only protected local mods remain. Nothing was changed.";
        var backup = Path.Combine(Paths.AppData, "bulk removal backups", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(backup);
            foreach (var path in new[] { Paths.ModList, profilesFile, Path.Combine(Paths.AppData, "order.txt") })
                if (File.Exists(path)) File.Copy(path, Path.Combine(backup, Path.GetFileName(path)));
            File.WriteAllText(Path.Combine(backup, "inventory.json"), JsonSerializer.Serialize(confirmed, new JsonSerializerOptions { WriteIndented = true }));
            File.WriteAllText(Path.Combine(backup, "managed-download-ids.json"), JsonSerializer.Serialize(managedDownloads));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { return "Nothing was deleted: couldn't back up the current lists. " + e.Message; }

        foreach (var mod in Installed.Where(m => BulkModRemoval.CanRemove(m.Folder, managedDownloads, conflicts)))
        { mod.Enabled = false; mod.IsHidden = false; }
        if (!Save("Disabled removable Workshop mods before bulk removal")) return "Nothing was deleted: couldn't save the updated setup.";
        var actualTargets = confirmed.Select(m => Installed.FirstOrDefault(current => current.Key.Equals(m.Key, StringComparison.OrdinalIgnoreCase))?.Folder ?? m).ToList();
        Importing = true;
        RemovalResult result;
        try
        {
            result = await BulkModRemoval.RunAsync(actualTargets, SteamDirectImport.UnsubscribeAsync,
                GameIsRunning, (done, total) => Status.Work("Deleting all mods", $"Removing {done} of {total}", (double)done / total),
                managedDownloads, Paths.Mods,
                path => FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException),
                conflicts);
            // Record failures before updating the UI so a partial result is reviewable.
            File.WriteAllText(Path.Combine(backup, "result.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            Reload();
            return "Removal stopped: " + e.Message + " Some mods may already have been removed. Lists were backed up in: " + backup;
        }
        finally { Importing = false; Status.Idle(); }

        Reload();
        var removed = result.Removed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in Installed.Where(m => removed.Contains(m.Key)).ToList()) Installed.Remove(mod);
        var saved = Save("Removed all confirmed mods that could be removed");
        SyncTiles();
        var message = $"Removed {result.Removed.Count} of {confirmed.Count - result.Kept.Count} removable entries. Kept all {result.Kept.Count} local mods. " +
            "Protected local mod files and their enabled/disabled states were kept. Recorded Flotilla downloads were sent to the Recycle Bin. Steam manages removal of unsubscribed Workshop files. " +
            "Settings/data-only folders, saved profiles and update backups were kept. " +
            "A saved profile does not back up mod files. List backup and removal report: " + backup;
        if (!saved) message += " The final mod-list save failed; check the active setup before launching UBOAT.";
        if (result.Failures.Count > 0)
            message += "\n\nCould not remove:\n" + string.Join("\n", result.Failures.Take(12).Select(f => f.Key + ": " + f.Reason)) +
                (result.Failures.Count > 12 ? "\nSee result.json for the remaining failures." : "");
        Status.Say($"Bulk removal: {result.Removed.Count} removed; {result.Failures.Count} failed; {result.Kept.Count} local mods kept.");
        return message;
    }
}

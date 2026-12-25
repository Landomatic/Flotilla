using Flotilla.Mods;
using Flotilla.UI;

namespace Flotilla;

public sealed partial class Library
{
    public void OpenWorkshopFolder()
    {
        try
        {
            var folders = Steam.SteamLibrary.WorkshopFolders();
            if (folders.Count == 0)
            {
                Status.Warn("No UBOAT Workshop folder was found in Steam's libraries. Check that Steam is installed and has downloaded at least one UBOAT Workshop mod.");
                return;
            }
            if (!Shell.Open(folders[0])) { Status.Warn("Couldn't open the Workshop folder: " + folders[0]); return; }
            Status.Say("Opened UBOAT's Workshop folder: " + folders[0]
                + (folders.Count > 1 ? " — other detected locations: " + string.Join("; ", folders.Skip(1)) : ""));
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { Status.Warn("Couldn't locate Steam's Workshop folder: " + e.Message); }
    }

    public void OpenHiddenModsFolder()
    {
        if (System.IO.Directory.Exists(visibility.HoldingFolder)) Shell.Open(visibility.HoldingFolder);
        else Status.Say("No local mods have been moved to the hidden holding folder yet.");
    }

    public void SetActivation(InstalledMod mod, ModActivation state, string? copyRecovery = null)
    {
        if (!Enum.IsDefined(state)) { Status.Warn(AppLanguage.Text("Unknown mod state.")); return; }
        if (Busy) { Status.Warn(AppLanguage.Text("Wait for the current mod operation to finish.")); return; }
        if (GameIsRunning()) { Status.Warn(AppLanguage.Text("Close UBOAT and its launcher before changing mod states.")); return; }
        if (state != ModActivation.Off && !mod.CanHide) { Status.Warn(AppLanguage.Text("Missing files can't be loaded or hidden from the launcher.")); return; }
        if (state == ModActivation.On) mod.Enabled = true;
        else { mod.Enabled = false; mod.IsHidden = state == ModActivation.Hidden; }
        if (!Save("Changed " + mod.Name + " to " + state)) return;
        var message = ActivationMessage(mod.Source, state);
        Status.Say(copyRecovery is null ? message : message + " " + copyRecovery);
    }

    internal static string DisplayCopyVersion(string version) => version.Length > 0 ? version : AppLanguage.Text("No version given");

    public IReadOnlyList<RecoveredModCopy> RecoveredCopies(InstalledMod mod) =>
        mod.Source == ModSource.Steam && mod.WorkshopId is { } id
            ? visibility.RecoveredWorkshopCopies(id) : visibility.RecoveredCopies(mod.Key);

    public IReadOnlyList<RecoveredModCopy> AllRecoveredCopies() => visibility.AllRecoveredCopies();

    public async Task RestoreRecoveredCopyAsync(InstalledMod mod, RecoveredModCopy copy)
    {
        if (Busy) { Status.Warn(AppLanguage.Text("Wait for the current mod operation to finish.")); return; }
        if (GameIsRunning()) { Status.Warn(AppLanguage.Text("Close UBOAT and its launcher before changing mods.")); return; }
        Importing = true;
        try
        {
            await Task.Run(() => visibility.RestoreRecoveredCopy(mod.Folder, copy, () =>
            {
                if (GameIsRunning()) throw new System.IO.IOException(AppLanguage.Text("Close UBOAT and its launcher before changing mods."));
            }));
        }
        catch (Exception e) when (BackupError(e))
        {
            Status.Warn(string.Format(AppLanguage.Text("Could not restore the recovered copy: {0}"), e.Message));
            Rescan();
            return;
        }
        finally { Importing = false; }
        Settings.CacheStamp = null;
        Settings.Save();
        Reload();
        Status.Say(AppLanguage.Text("Recovered copy restored. Your previous copy is in Recovered Copies."));
    }

    internal static string ModListSaveWarning(Exception error)
    {
        var reason = error is LocalRestoreFolderOccupiedException occupied
            ? string.Format(AppLanguage.Text("Can't restore {0}: its original folder is occupied. Both copies were kept."), occupied.ModKey)
            : error.Message;
        return string.Format(AppLanguage.Text("Couldn't save UBOAT's mod list: {0}"), reason);
    }

    public void ResolveLocalCopy(InstalledMod mod, bool restoreHidden, ModActivation? requested)
    {
        if (mod.CopyConflict is not { } conflict) return;
        if (Busy) { Status.Warn(AppLanguage.Text("Wait for the current mod operation to finish.")); return; }
        if (GameIsRunning()) { Status.Warn(AppLanguage.Text("Close UBOAT and its launcher before changing mod states.")); return; }
        string kept;
        try { kept = visibility.ResolveLocalCopy(conflict, restoreHidden); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            Status.Warn(string.Format(AppLanguage.Text("Couldn't choose the local copy: {0}"), e.Message));
            Reload();
            return;
        }
        Reload();
        var note = string.Format(AppLanguage.Text("The other local copy was saved in {0}"), kept);
        if (requested is { } state && Installed.FirstOrDefault(item => item.Key.Equals(mod.Key, StringComparison.OrdinalIgnoreCase)) is { } chosen)
            SetActivation(chosen, state, note);
        else Status.Say(note);
    }

    internal static string ActivationMessage(ModSource source, ModActivation state) => state switch
        {
            ModActivation.Hidden when source == ModSource.Steam => AppLanguage.Text("Disabled and marked hidden from the launcher. Play UBOAT restarts Steam if needed."),
            ModActivation.Hidden => AppLanguage.Text("Disabled and hidden from the launcher. Choose Off or On to restore the files."),
            _ when source == ModSource.Steam => string.Format(AppLanguage.Text("Saved “{0}”. Play UBOAT restarts Steam if needed."), AppLanguage.Text(state.ToString())),
            _ => string.Format(AppLanguage.Text("Saved “{0}”. The mod stays listed in the launcher."), AppLanguage.Text(state.ToString()))
        };
}

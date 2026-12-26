using System.IO;
using System.Text.Json;
using Flotilla.Mods;
using Flotilla.Steam;
using Flotilla.UI;

var passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception(name); passed++; Console.WriteLine("ok " + name); }
string Vdf() => "\"494840\"\n{\n\t\"0\"\n\t{\n\t\t\"publishedfileid\" \"1\"\n\t\t\"disabled_locally\" \"0\"\n\t\t\"time_subscribed\" \"12\"\n\t}\n\t\"1\"\n\t{\n\t\t\"publishedfileid\" \"2\"\n\t\t\"disabled_locally\" \"1\"\n\t}\n\t\"2\"\n\t{\n\t\t\"publishedfileid\" \"3\"\n\t\t\"disabled_locally\" \"1\"\n\t}\n}\n";
var root = Path.Combine(Path.GetTempPath(), "FlotillaVisibilityFixtures-" + Guid.NewGuid().ToString("N"));
var mods = Directory.CreateDirectory(Path.Combine(root, "Game", "Mods")).FullName;
var appData = Directory.CreateDirectory(Path.Combine(root, "AppData")).FullName;
var vdfPath = Path.Combine(root, "subscriptions.vdf");
File.WriteAllText(vdfPath, Vdf());
var visibility = new LauncherVisibility(mods, appData);
var steam = new ModFolder("steam:1", ModSource.Steam, Path.Combine(root, "Workshop", "1"), null);
var model = new InstalledMod(steam) { Enabled = true };
Check(ModActivationRules.FromSaved(true, true, ModSource.Steam) == ModActivation.On, "existing enabled Steam entries are preserved when legacy visibility data disagrees");
Check(ModActivationRules.FromSaved(false, true, ModSource.Steam) == ModActivation.Hidden, "already hidden disabled Steam entries retain their current launcher state");
Check(ModActivationRules.FromSaved(false, false, ModSource.Local) == ModActivation.Off, "ordinary disabled local mods default to the middle position");
Check(ModActivationRules.FromSaved(true, true, ModSource.Local) == ModActivation.Hidden, "parked local files are not falsely shown as loadable before restoration");
Check(ModActivationRules.FromSaved(false, true, ModSource.Missing) == ModActivation.Off, "a missing entry cannot claim hidden-file operations succeeded");
Check(visibility.HiddenKeys([vdfPath]).Contains("steam:2"), "legacy launcher-hidden entries can be recognized without inventing new visibility metadata");
Check(model.Activation == ModActivation.On && model.ActivationToolTip == "Load this mod when UBOAT starts", "existing enabled mods retain On and its tooltip");
model.Enabled = false;
Check(model.IsOff && model.ActivationToolTip == "Disable this Mod", "middle Off gets its own tooltip");
model.IsHidden = true;
Check(!model.Enabled && !model.IsOff && model.ActivationToolTip == "Disable and Hide this Mod from the Launcher", "Hidden is disabled with a distinct tooltip");
model.Enabled = true;
Check(!model.IsHidden && model.Activation == ModActivation.On, "enabling a profile/import member clears its hidden state");
model.IsHidden = true; model.Enabled = false;
Check(model.IsHidden, "disabling all does not unhide a hidden mod");
Check(!new InstalledMod(ModFolder.Missing("gone")).CanHide, "missing files cannot claim successful hiding");
Check(!new InstalledMod(new ModFolder("steam:0", ModSource.Steam, null, null)).CanHide, "invalid Steam IDs cannot claim successful hiding or loading");
Check(InstalledFilters.Matches(false, ModSource.Steam, InstalledStatusFilter.Hidden, InstalledSourceFilter.Workshop, hidden: true), "Hidden combines with Workshop source");
Check(!InstalledFilters.Matches(false, ModSource.Steam, InstalledStatusFilter.Off, InstalledSourceFilter.All, hidden: true), "Off selects middle-state mods rather than Hidden");
Check(!InstalledFilters.Matches(false, ModSource.Local, InstalledStatusFilter.Hidden, InstalledSourceFilter.All), "Hidden excludes ordinary Off entries");
Check(InstalledFilters.Matches(false, ModSource.Local, InstalledStatusFilter.On, InstalledSourceFilter.Workshop, "patch", "Patch", "local", true), "search still overrides Hidden, status and source filters");
var visible = SteamOrder.ArrangeVisibility(Vdf(), [(1, false), (2, false)], false);
var states = SteamOrder.HiddenStates(visible);
Check(!states[1] && !states[2] && states[3], "Off and On stay launcher-visible; unknown subscriptions keep their visibility");
Check(visible.IndexOf("\"1\"", visible.IndexOf("publishedfileid")) < visible.IndexOf("\"2\"", visible.IndexOf("publishedfileid")), "visibility changes need not reorder Steam subscriptions");
Check(visible.Contains("\"time_subscribed\" \"12\""), "Steam timestamps and other metadata are retained");
using (var change = visibility.Begin([new(steam, ModActivation.Hidden)], [vdfPath], false))
{ change.Apply(); change.Commit(); Check(change.SteamChanged, "explicit Hidden updates Steam even when order synchronization is off"); }
Check(SteamOrder.HiddenStates(File.ReadAllText(vdfPath))[1] && visibility.HiddenKeys([vdfPath]).Contains("steam:1"), "Steam Hidden persists and is verified against its actual VDF flag");
var external = File.ReadAllText(vdfPath);
File.WriteAllText(vdfPath, SteamOrder.ArrangeVisibility(external, [(1, false)], false));
Check(!visibility.HiddenKeys([vdfPath]).Contains("steam:1"), "a metadata-only hidden intent cannot falsely claim Steam actually hid it");
using (var change = visibility.Begin([new(steam, ModActivation.Off)], [vdfPath], false)) { change.Apply(); change.Commit(); }
Check(!visibility.HiddenKeys([vdfPath]).Contains("steam:1") && !SteamOrder.HiddenStates(File.ReadAllText(vdfPath))[1], "Off restores launcher visibility without enabling the mod");
try { using var bad = visibility.Begin([new(new("steam:99", ModSource.Steam, null, null), ModActivation.Hidden)], [vdfPath], false); Check(false, "unknown Steam item accepted"); }
catch (IOException) { Check(true, "unknown Steam subscriptions are refused instead of falsely marked hidden"); }

var localPath = Directory.CreateDirectory(Path.Combine(mods, "MyPatch")).FullName;
File.WriteAllText(Path.Combine(localPath, "Manifest.json"), "{\"name\":\"My patch\"}");
File.WriteAllText(Path.Combine(localPath, "Settings.txt"), "my settings");
var local = new ModFolder("MyPatch", ModSource.Local, localPath, Manifest.Read(localPath));
using (var change = visibility.Begin([new(local, ModActivation.Hidden), new(steam, ModActivation.Off)], [vdfPath], false)) { change.Apply(); change.Commit(); }
var parked = visibility.ParkedFolders().Single();
Check(!Directory.Exists(localPath) && Directory.Exists(parked.Path), "local Hidden moves the mod outside the launcher's Mods scan");
Check(File.ReadAllText(Path.Combine(parked.Path!, "Settings.txt")) == "my settings", "hiding preserves local mod files and settings");
Check(parked.Source == ModSource.Local && parked.Key == local.Key, "hidden files retain their source and stable identity in Flotilla");
Check(new LauncherVisibility(mods, appData).HiddenKeys([vdfPath]).Contains(local.Key), "local Hidden survives app restart");
using (var change = visibility.Begin([new(parked, ModActivation.Off), new(steam, ModActivation.Off)], [vdfPath], false)) { change.Apply(); change.Commit(); }
Check(Directory.Exists(localPath) && !visibility.ParkedFolders().Any() && !visibility.HiddenKeys([vdfPath]).Contains(local.Key), "Off restores a local mod to the same folder without enabling it");
using (var change = visibility.Begin([new(local, ModActivation.Hidden)], [vdfPath], false)) { change.Apply(); change.Commit(); }
parked = visibility.ParkedFolders().Single();
Directory.CreateDirectory(localPath); File.WriteAllText(Path.Combine(localPath, "Unrelated.txt"), "keep me");
try { using var blocked = visibility.Begin([new(parked, ModActivation.On)], [vdfPath], false); Check(false, "collision accepted"); }
catch (LocalRestoreFolderOccupiedException error)
{
    Check(error.ModKey == local.Key && File.ReadAllText(Path.Combine(localPath, "Unrelated.txt")) == "keep me"
        && Directory.Exists(parked.Path), "the occupied-folder error identifies the mod and keeps both folders");
}
var conflictStore = File.ReadAllText(visibility.RecordFile);
Directory.Move(localPath, Path.Combine(root, "ConflictKept"));
using (var change = visibility.Begin([new(parked, ModActivation.On)], [vdfPath], false)) { change.Apply(); change.Commit(); }
Check(Directory.Exists(localPath), "On can restore a hidden local mod after its path conflict is resolved");

foreach (var restoreHidden in new[] { false, true })
{
    File.WriteAllText(Path.Combine(localPath, "Manifest.json"), "{\"version\":\"1.0\"}");
    using (var hide = visibility.Begin([new(local, ModActivation.Hidden)], [vdfPath], false))
    { hide.Apply(); hide.Commit(); }
    Directory.CreateDirectory(localPath);
    var installedManifest = Path.Combine(localPath, "Manifest.json");
    File.WriteAllText(installedManifest, "{\"version\":\"2.0\"}");
    var conflict = new LauncherVisibility(mods, appData).LocalCopyConflicts()[local.Key];
    Check(conflict.InstalledVersion == "2.0" && conflict.HiddenVersion == "1.0"
        && !visibility.HiddenKeys([vdfPath]).Contains(local.Key), "two copies stay flagged after reopening even though the installed copy is visible");
    using (var otherChange = visibility.Begin([new(local, ModActivation.Off), new(steam, ModActivation.Hidden)], [vdfPath], false))
    { otherChange.Apply(); otherChange.Commit(); }
    Check(visibility.LocalCopyConflicts().ContainsKey(local.Key) && SteamOrder.HiddenStates(File.ReadAllText(vdfPath))[1],
        "an unresolved local conflict does not block another mod's visibility change");
    File.WriteAllText(installedManifest, "{\"version\":\"2.1\"}");
    try { visibility.ResolveLocalCopy(conflict, restoreHidden); Check(false, "changed copy accepted"); }
    catch (IOException) { Check(Directory.Exists(conflict.Entry.Parked) && Directory.Exists(localPath), "a stale choice preserves both folders"); }
    var recovery = visibility.ResolveLocalCopy(visibility.LocalCopyConflicts()[local.Key], restoreHidden);
    Check(Manifest.Read(localPath)?.Version == (restoreHidden ? "1.0" : "2.1")
        && Manifest.Read(recovery)?.Version == (restoreHidden ? "2.1" : "1.0")
        && !visibility.LocalCopyConflicts().ContainsKey(local.Key)
        && !Directory.Exists(conflict.Entry.Parked), "both copy choices preserve the other copy and clear the conflict");
}
using (var resetSteam = visibility.Begin([new(steam, ModActivation.Off)], [vdfPath], false))
{ resetSteam.Apply(); resetSteam.Commit(); }

var originalBackup = visibility.RecoveredCopies(local.Key).Single(copy => copy.Version == "2.1");
var originalBatch = Path.GetDirectoryName(originalBackup.Path)!;
var legacyBatch = Path.Combine(Path.GetDirectoryName(originalBatch)!, Guid.NewGuid().ToString("N"));
Directory.Move(originalBatch, legacyBatch);
var recovered = visibility.RecoveredCopies(local.Key);
Check(recovered.Count == 2 && recovered.Select(copy => copy.Version).ToHashSet().SetEquals(["1.0", "2.1"])
    && recovered[0].RecoveredUtc >= recovered[1].RecoveredUtc, "the existing recovery folders are listed by date and version");
var chosen = recovered.Single(copy => copy.Version == "2.1");
var untouched = recovered.Single(copy => copy != chosen);
Check(Path.GetDirectoryName(chosen.Path) == legacyBatch
    && Path.GetFileName(Path.GetDirectoryName(untouched.Path))!.StartsWith($"{local.Key} - 1.0 - "),
    "existing GUID and readable local backups appear together");
File.WriteAllText(Path.Combine(localPath, "Manifest.json"), "{\"version\":\"3.0\"}");
visibility.RestoreRecoveredCopy(local, chosen);
var afterRecovery = visibility.RecoveredCopies(local.Key);
Check(Manifest.Read(localPath)?.Version == "2.1" && afterRecovery.Contains(untouched)
    && afterRecovery.Any(copy => copy.Version == "3.0"),
    "restoring a selected copy preserves the previous installed copy and every other recovery");
Check(afterRecovery.Contains(chosen), "the selected recovery stays available after restoration");
try { visibility.RestoreRecoveredCopy(local, chosen with { Version = "stale" }); Check(false, "a stale recovered entry was accepted"); }
catch (IOException) { Check(Manifest.Read(localPath)?.Version == "2.1", "a stale choice leaves the installed copy in place"); }

using (var hide = visibility.Begin([new(local, ModActivation.Hidden)], [vdfPath], false))
{ hide.Apply(); hide.Commit(); }
var hiddenCurrent = visibility.ParkedFolders().Single();
visibility.RestoreRecoveredCopy(hiddenCurrent, untouched);
Check(!Directory.Exists(localPath) && visibility.ParkedFolders().Single().Manifest?.Version == "1.0"
    && visibility.RecoveredCopies(local.Key).Any(copy => copy.Version == "2.1"),
    "restoring a copy while a mod is Hidden preserves the Hidden state");
var returnCopy = visibility.ParkedFolders().Single();
using (var show = visibility.Begin([new(returnCopy, ModActivation.Off)], [vdfPath], false))
{ show.Apply(); show.Commit(); }
using (var hide = visibility.Begin([new(local, ModActivation.Hidden)], [vdfPath], false))
{ hide.Apply(); hide.Commit(); }
Directory.CreateDirectory(localPath);
File.WriteAllText(Path.Combine(localPath, "Manifest.json"), "{\"version\":\"4.0\"}");
var fromArchive = visibility.RecoveredCopies(local.Key).Single(copy => copy.Version == "3.0");
visibility.RestoreRecoveredCopy(local, fromArchive);
Check(Manifest.Read(localPath)?.Version == "3.0"
    && visibility.RecoveredCopies(local.Key).Select(copy => copy.Version).ToHashSet().SetEquals(["1.0", "2.1", "3.0", "4.0"])
    && !visibility.LocalCopyConflicts().ContainsKey(local.Key),
    "restoring an archived version keeps both current copies when a Hidden conflict is pending");

var manualCount = visibility.RecoveredCopies(local.Key).Count;
var currentManifest = File.ReadAllText(Path.Combine(localPath, "Manifest.json"));
visibility.SaveCurrentCopy(local);
visibility.SaveCurrentCopy(local);
Check(visibility.RecoveredCopies(local.Key).Count == manualCount + 2
    && File.ReadAllText(Path.Combine(localPath, "Manifest.json")) == currentManifest
    && visibility.EstimateCopy(local) > 0, "manual local saves keep the source and make independent entries for the same version");
try { visibility.SaveCurrentCopy(local, sourceStillReady: () => false); Check(false, "a changing source was backed up"); }
catch (IOException)
{
    Check(visibility.RecoveredCopies(local.Key).Count == manualCount + 2, "failed saves publish no partial recovery");
}

var workshopRoot = Directory.CreateDirectory(Path.Combine(root, "Workshop")).FullName;
var steamPath = Directory.CreateDirectory(Path.Combine(workshopRoot, "4321")).FullName;
var workshopManifest = Path.Combine(steamPath, "Manifest.json");
File.WriteAllText(workshopManifest, "{\"name\":\"Workshop test\",\"version\":\"1.0\"}");
var workshopMod = new ModFolder("steam:4321", ModSource.Steam, steamPath, Manifest.Read(steamPath));
visibility.SaveCurrentCopy(workshopMod, workshopRoot);
var firstWorkshopBatch = Path.GetDirectoryName(visibility.RecoveredWorkshopCopies(4321).Single().Path)!;
Directory.Move(firstWorkshopBatch, Path.Combine(Path.GetDirectoryName(firstWorkshopBatch)!, Guid.NewGuid().ToString("N")));
File.WriteAllText(workshopManifest, "{\"name\":\"Workshop test\",\"version\":\"2.0\"}");
visibility.SaveCurrentCopy(workshopMod, workshopRoot);
var workshopCopies = visibility.RecoveredWorkshopCopies();
Check(workshopCopies.Count == 2 && workshopCopies.All(copy => copy.WorkshopId == 4321 && copy.Name == "Workshop test"),
    "Workshop archives retain ID and version in the standalone list");
var namedWorkshop = workshopCopies.Single(copy => copy.Version == "2.0");
Check(Path.GetFileName(Path.GetDirectoryName(namedWorkshop.Path))!.StartsWith("Workshop test - 2.0 - "),
    "new Workshop recovery folders display the name and version");
Directory.SetCreationTimeUtc(Path.GetDirectoryName(namedWorkshop.Path)!, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
Check(visibility.RecoveredWorkshopCopies(4321).Contains(namedWorkshop), "a copied backup keeps its date from its readable folder name");
Directory.Move(steamPath, Path.Combine(root, "WorkshopNoLongerInstalled"));
var restoredKey = LauncherVisibility.WorkshopLocalKey(4321);
var restoredPath = Path.Combine(mods, restoredKey);
var restoreList = Path.Combine(root, "restore-list.txt");
File.WriteAllText(restoreList, "steam:4321");
var firstWorkshop = workshopCopies.Single(copy => copy.Version == "1.0");
var secondWorkshop = workshopCopies.Single(copy => copy.Version == "2.0");
visibility.RestoreWorkshopCopy(firstWorkshop, [restoreList], () => { }, key =>
    Check(key == restoredKey && File.ReadAllText(restoreList) == "steam:4321", "Workshop restore receives a distinct Off key"));
Check(Manifest.Read(restoredPath) is { Version: "1.0", SteamId: 4321 }
    && File.ReadAllText(Path.Combine(firstWorkshop.Path, "Manifest.json")).Contains("1.0"),
    "restores a Workshop backup as a local mod after Steam files disappear and keeps the archive");
try
{
    var validation = 0;
    visibility.RestoreWorkshopCopy(secondWorkshop, [restoreList], () =>
    {
        if (++validation == 1) return;
        File.WriteAllText(restoreList, "launcher changed it");
        throw new IOException();
    }, _ => { });
    Check(false, "a concurrent launcher edit was accepted");
}
catch (IOException)
{
    Check(Manifest.Read(restoredPath)?.Version == "1.0" && File.ReadAllText(restoreList) == "launcher changed it",
        "a failed Workshop restore rolls back folders and keeps a concurrent launcher edit");
}
visibility.RestoreWorkshopCopy(secondWorkshop, [], () => { }, _ => { });
Check(Manifest.Read(restoredPath)?.Version == "2.0" && visibility.RecoveredCopies(restoredKey).Any(copy => copy.Version == "1.0")
    && visibility.RecoveredWorkshopCopies(4321).SequenceEqual(workshopCopies),
    "replacing a restored Workshop mod saves the previous local copy and keeps all original snapshots");

var combined = visibility.AllRecoveredCopies();
var localRecovery = visibility.RecoveredCopies(local.Key).First();
Check(combined.Contains(localRecovery) && workshopCopies.All(combined.Contains) && combined.Count > workshopCopies.Count,
    "the all-mod recovery list includes local and Workshop archives together");
Check(visibility.OpenableRecoveryFolder(localRecovery) == localRecovery.Path && visibility.RecoveredCopySize(localRecovery) > 0,
    "opening a selected recovery and estimating its size use only its validated folder");
var recycled = Path.Combine(root, "recycled-fixture");
visibility.RecycleRecoveredCopy(localRecovery, path => Directory.Move(path, recycled));
Check(Directory.Exists(recycled) && !visibility.AllRecoveredCopies().Contains(localRecovery)
    && !Directory.Exists(Path.GetDirectoryName(localRecovery.Path))
    && visibility.AllRecoveredCopies().Count == combined.Count - 1
    && workshopCopies.All(visibility.AllRecoveredCopies().Contains)
    && Directory.Exists(localPath) && Directory.Exists(restoredPath),
    "recycling one recovery leaves installed mods and every other recovery in place");
try
{
    visibility.RecycleRecoveredCopy(localRecovery with { Path = localPath }, _ => throw new Exception("unsafe path reached recycle"));
    Check(false, "a live mod folder could be recycled");
}
catch (IOException) { Check(Directory.Exists(localPath), "an installed path cannot be recycled through recovered copies"); }

Check(!System.Text.Json.JsonSerializer.Deserialize<Flotilla.Settings>("{}")!.CompressRecoveredCopies,
    "older settings load with compression off");
var zipLocalPath = Directory.CreateDirectory(Path.Combine(mods, "ZipLocal")).FullName;
var zipLocal = new ModFolder("ZipLocal", ModSource.Local, zipLocalPath, null);
var zipManifest = Path.Combine(zipLocalPath, "Manifest.json");
File.WriteAllText(zipManifest, """{"name":"ZIP local test","version":"1.0"}""");
var payload = Path.Combine(zipLocalPath, "payload.bin");
var thresholdPayload = new byte[10_000_000 - new FileInfo(zipManifest).Length];
File.WriteAllBytes(payload, thresholdPayload);
visibility.SaveCurrentCopy(zipLocal, compress: true);
var exactCutoff = visibility.RecoveredCopies(zipLocal.Key).Single();
Check(File.Exists(Path.Combine(exactCutoff.Path, "Manifest.json")), "exactly 10 MB stays a folder");
var largePayload = new byte[11_000_000];
new Random(42).NextBytes(largePayload);
File.WriteAllBytes(payload, largePayload);
File.WriteAllText(zipManifest, """{"name":"ZIP local test","version":"1.1"}""");
visibility.SaveCurrentCopy(zipLocal, compress: true);
Check(File.Exists(Path.Combine(visibility.RecoveredCopies(zipLocal.Key).Single(copy => copy.Version == "1.1").Path, "Manifest.json")),
    "ZIPs that would take more space stay as folders");
Array.Clear(largePayload);
largePayload[500] = 42;
File.WriteAllBytes(payload, largePayload);
Directory.CreateDirectory(Path.Combine(zipLocalPath, "Empty folder"));
File.WriteAllText(zipManifest, """{"name":"ZIP local test","version":"2.0"}""");
visibility.SaveCurrentCopy(zipLocal);
File.WriteAllText(zipManifest, """{"name":"ZIP local test","version":"2.1"}""");
visibility.SaveCurrentCopy(zipLocal, compress: true);
var localZip = visibility.RecoveredCopies(zipLocal.Key).Single(copy => copy.Version == "2.1");
var zipFile = Path.Combine(localZip.Path, "Backup.zip");
var checksumFile = Path.Combine(localZip.Path, "Backup.sha256");
var zipSpace = visibility.EstimateRecoveryRestore(localZip);
Check(localZip.IsZip && !localZip.ChecksumMissing && !exactCutoff.IsZip
    && zipSpace.Needed == visibility.EstimateCopy(zipLocal) && zipSpace.Available > 0
    && visibility.EstimateRecoveryRestore(exactCutoff).Needed == 10_000_000,
    "restore estimates use unpacked ZIP size or folder size and check free space on the staging volume");
Check(!new RecoveryRestoreSpace(11_000_000, 10_000_000).Fits && new RecoveryRestoreSpace(10_000_000, 10_000_000).Fits,
    "an estimate requires at least as many free bytes as the restore needs");
Check(visibility.RecoveredStoredSize(localZip) == new FileInfo(zipFile).Length &&
    visibility.RecoveredStoredSize(exactCutoff) == visibility.RecoveredCopySize(exactCutoff),
    "stored size uses compressed bytes for ZIPs and sums files for folders");
Check(File.Exists(zipFile) && visibility.RecoveredCopySize(localZip) < 100_000
    && visibility.AllRecoveredCopies().Contains(localZip)
    && File.Exists(Path.Combine(visibility.RecoveredCopies(zipLocal.Key).Single(copy => copy.Version == "2.0").Path, "Manifest.json")),
    "large local backups compress only when enabled and appear in both lists");
File.WriteAllText(zipManifest, """{"name":"ZIP local test","version":"3.0"}""");
File.WriteAllText(payload, "installed copy");
var heldChecksum = Path.Combine(root, "held-checksum");
File.Move(checksumFile, heldChecksum);
var missingChecksum = visibility.RecoveredCopies(zipLocal.Key).Single(copy => copy.Version == "2.1");
Check(missingChecksum is { IsZip: true, ChecksumMissing: true, Name: "ZIP local test" }
    && visibility.AllRecoveredCopies().Contains(missingChecksum)
    && visibility.OpenableRecoveryFolder(missingChecksum) == localZip.Path,
    "a ZIP with no checksum is listed with metadata and can be opened in Explorer");
try
{
    visibility.RestoreRecoveredCopy(zipLocal, localZip);
    Check(false, "a ZIP with a newly missing checksum was restored");
}
catch (IOException error)
{
    Check(error.Message.Contains("Backup.sha256") && File.ReadAllText(payload) == "installed copy",
        "a checksum removed after selection still blocks restore and leaves the installed copy in place");
}
File.Move(heldChecksum, checksumFile);
Check(visibility.RecoveredCopies(zipLocal.Key).Contains(localZip), "putting the matching checksum back clears the warning on reload");
using (var corruptZip = new FileStream(zipFile, FileMode.Open, FileAccess.Write))
    corruptZip.WriteByte(0);
try
{
    visibility.RestoreRecoveredCopy(zipLocal, localZip);
    Check(false, "a changed ZIP was restored");
}
catch (IOException)
{
    Check(Manifest.Read(zipLocalPath)?.Version == "3.0" && File.ReadAllText(payload) == "installed copy",
        "a damaged ZIP leaves the installed copy in place");
}
visibility.RecycleRecoveredCopy(visibility.RecoveredCopies(zipLocal.Key).Single(copy => copy.Path == localZip.Path),
    path => Directory.Move(path, Path.Combine(root, "recycled-zip")));
Check(!Directory.Exists(localZip.Path) && Directory.Exists(exactCutoff.Path), "recycling a ZIP keeps earlier folder backups");
File.WriteAllBytes(payload, largePayload);
File.WriteAllText(zipManifest, """{"name":"ZIP local test","version":"4.0"}""");
visibility.SaveCurrentCopy(zipLocal, compress: true);
File.WriteAllText(zipManifest, """{"name":"ZIP local test","version":"5.0"}""");
File.WriteAllText(payload, "next installed copy");
Directory.Delete(Path.Combine(zipLocalPath, "Empty folder"));
var validZip = visibility.RecoveredCopies(zipLocal.Key).Single(copy => copy.Version == "4.0");
visibility.RestoreRecoveredCopy(zipLocal, validZip);
Check(Manifest.Read(zipLocalPath)?.Version == "4.0" && File.ReadAllBytes(payload).SequenceEqual(largePayload)
    && Directory.Exists(Path.Combine(zipLocalPath, "Empty folder")) && visibility.RecoveredCopies(zipLocal.Key).Contains(validZip),
    "restoring a local ZIP preserves file contents, empty directories and the archive itself");

var zipSteamPath = Directory.CreateDirectory(Path.Combine(workshopRoot, "4322")).FullName;
File.WriteAllText(Path.Combine(zipSteamPath, "Manifest.json"), """{"name":"ZIP Workshop test","version":"7.0"}""");
File.WriteAllBytes(Path.Combine(zipSteamPath, "payload.bin"), largePayload);
var zipSteam = new ModFolder("steam:4322", ModSource.Steam, zipSteamPath, null);
try
{
    visibility.SaveCurrentCopy(zipSteam, workshopRoot, () => false, compress: true);
    Check(false, "a ZIP from a changed Workshop source was published");
}
catch (IOException)
{
    Check(visibility.RecoveredWorkshopCopies(4322).Count == 0, "a changed Workshop source leaves no partial ZIP");
}
visibility.SaveCurrentCopy(zipSteam, workshopRoot, () => true, compress: true);
var steamZip = visibility.RecoveredWorkshopCopies(4322).Single();
var steamChecksum = Path.Combine(steamZip.Path, "Backup.sha256");
File.Move(steamChecksum, heldChecksum);
var missingSteamChecksum = visibility.RecoveredWorkshopCopies(4322).Single();
try
{
    visibility.RestoreWorkshopCopy(missingSteamChecksum, [], () => { }, _ => { });
    Check(false, "a Workshop ZIP with a missing checksum was restored");
}
catch (IOException error)
{
    Check(missingSteamChecksum.ChecksumMissing && error.Message.Contains("Backup.sha256"),
        "a Workshop ZIP stays visible without its checksum and the restore is blocked");
}
File.Move(heldChecksum, steamChecksum);
Directory.Move(zipSteamPath, Path.Combine(root, "ZipWorkshopNoLongerInstalled"));
var zipSteamLocalKey = LauncherVisibility.WorkshopLocalKey(4322);
visibility.RestoreWorkshopCopy(steamZip, [], () => { }, key => Check(key == zipSteamLocalKey, "the Workshop ZIP restores under the local Off key"));
var localFromZip = Path.Combine(mods, zipSteamLocalKey);
Check(Manifest.Read(localFromZip) is { Version: "7.0", SteamId: 4322 }
    && File.ReadAllBytes(Path.Combine(localFromZip, "payload.bin")).SequenceEqual(largePayload)
    && File.Exists(Path.Combine(steamZip.Path, "Backup.zip")),
    "the Workshop ZIP restores with its ID even after Steam files are removed");

var unsafeLabelPath = Directory.CreateDirectory(Path.Combine(mods, "SafeLabel")).FullName;
File.WriteAllText(Path.Combine(unsafeLabelPath, "Manifest.json"),
    JsonSerializer.Serialize(new { name = "Fleet: Hecht/Alpha?", version = "2.0|beta" + new string('0', 250) }));
var unsafeLabelMod = new ModFolder("SafeLabel", ModSource.Local, unsafeLabelPath, null);
visibility.SaveCurrentCopy(unsafeLabelMod);
var safeLabel = Path.GetFileName(Path.GetDirectoryName(visibility.RecoveredCopies("SafeLabel").Single().Path))!;
Check(safeLabel.StartsWith("Fleet- Hecht-Alpha- - 2.0-beta") && safeLabel.Length < 110,
    "readable folders sanitize unsafe characters and limit long fields");

var modList = Path.Combine(root, "Game", "modlist.txt"); File.WriteAllText(modList, "MyPatch\nsteam:1");
var beforeList = File.ReadAllText(modList); var beforeRecord = File.ReadAllText(visibility.RecordFile); var beforeSteam = File.ReadAllText(vdfPath);
using (var change = visibility.Begin([new(local, ModActivation.Hidden), new(steam, ModActivation.Hidden)], [vdfPath], false, [modList]))
{ change.Apply(); File.WriteAllText(modList, "temporary failure state"); }
Check(Directory.Exists(localPath) && !visibility.ParkedFolders().Any(), "an uncommitted change moves parked files back");
Check(File.ReadAllText(modList) == beforeList && File.ReadAllText(visibility.RecordFile) == beforeRecord && File.ReadAllText(vdfPath) == beforeSteam, "failed saves restore modlist, visibility record and Steam data together");
var concurrent = visibility.Begin([new(local, ModActivation.Hidden), new(steam, ModActivation.Hidden)], [vdfPath], false);
File.WriteAllText(vdfPath, beforeSteam + "\n// Steam updated this file externally");
var externalSteam = File.ReadAllText(vdfPath);
try { using (concurrent) concurrent.Apply(); Check(false, "concurrent Steam change accepted"); }
catch (IOException) { Check(Directory.Exists(localPath) && File.ReadAllText(vdfPath) == externalSteam, "a concurrent Steam write is preserved while local moves are rolled back"); }
File.WriteAllText(vdfPath, beforeSteam);
var locked = visibility.Begin([new(local, ModActivation.Hidden), new(steam, ModActivation.Hidden)], [vdfPath], false);
using (var hold = new FileStream(vdfPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
    try { using (locked) locked.Apply(); Check(false, "locked Steam file accepted"); }
    catch (IOException) { Check(Directory.Exists(localPath), "an unreadable Steam file cannot strand a moved local mod"); }
Check(File.ReadAllText(visibility.RecordFile) == beforeRecord, "failed visibility writes restore the previous local-state record");
Check(Directory.EnumerateFiles(Path.Combine(appData, "visibility backups"), "paths.json", SearchOption.AllDirectories).Any(), "visibility changes keep recovery snapshots before writing");
var race = visibility.Begin([new(local, ModActivation.Hidden)], [vdfPath], false);
var parkedTarget = Path.Combine(visibility.HoldingFolder, local.Key);
Directory.CreateDirectory(parkedTarget); File.WriteAllText(Path.Combine(parkedTarget, "Foreign.txt"), "new folder");
try { using (race) race.Apply(); Check(false, "new collision accepted"); }
catch (IOException) { Check(Directory.Exists(localPath) && File.ReadAllText(Path.Combine(parkedTarget, "Foreign.txt")) == "new folder", "a destination appearing after preparation is kept without overwriting files"); }
Directory.Move(parkedTarget, Path.Combine(root, "RaceFolderKept"));
var outside = new ModFolder("..", ModSource.Local, root, null);
try { using var bad = visibility.Begin([new(outside, ModActivation.Hidden)], [vdfPath], false); Check(false, "unsafe path accepted"); }
catch (IOException) { Check(true, "local hiding cannot target the Mods root or an outside path"); }
var secondLocalPath = Directory.CreateDirectory(Path.Combine(mods, "SecondPatch")).FullName;
File.WriteAllText(Path.Combine(secondLocalPath, "Manifest.json"), "{}");
var secondLocal = new ModFolder("SecondPatch", ModSource.Local, secondLocalPath, null);
var batch = new[] { local, secondLocal, steam };
using (var change = visibility.Begin(batch.Select(m => new VisibilitySelection(m, ModActivation.Hidden)).ToList(), [vdfPath], false))
{ change.Apply(); change.Commit(); }
Check(!Directory.Exists(localPath) && !Directory.Exists(secondLocalPath) && visibility.ParkedFolders().Count() == 2
    && SteamOrder.HiddenStates(File.ReadAllText(vdfPath))[1], "bulk Hidden parks multiple local mods and hides Steam entries in one save");
var restoreBatch = visibility.ParkedFolders().Append(steam).ToList();
using (var change = visibility.Begin(restoreBatch.Select(m => new VisibilitySelection(m, ModActivation.On)).ToList(), [vdfPath], false))
{ change.Apply(); change.Commit(); }
Check(Directory.Exists(localPath) && Directory.Exists(secondLocalPath) && !visibility.ParkedFolders().Any()
    && !SteamOrder.HiddenStates(File.ReadAllText(vdfPath))[1], "bulk On restores every parked folder and clears Steam hiding together");
var malformed = Path.Combine(appData, "launcher-visibility.json");
File.WriteAllText(malformed, "broken JSON");
try { visibility.ParkedFolders().ToList(); Check(false, "broken record accepted"); }
catch (IOException) { Check(Directory.Exists(localPath), "a broken visibility record cannot delete or relocate local files"); }
Console.WriteLine($"{passed} visibility assertions passed. Temporary fixture files only; no live game files or Steam subscriptions changed.");

using Flotilla.Mods;
using System.Windows.Media.Imaging;

namespace Flotilla.UI;

public sealed class InstalledMod(ModFolder folder) : Observable
{
    readonly Lazy<BitmapSource?> localThumbnail = new(() =>
        folder.Source is ModSource.Local or ModSource.Download && folder.Path is { } path ? Images.LocalPreview(path) : null);

    public ModFolder Folder { get; } = folder;
    public string Key => Folder.Key;
    public ModSource Source => Folder.Source;
    public bool IsLocalCopy => Source is ModSource.Local or ModSource.Download;
    public bool HasRecoveryMenu => IsLocalCopy || Source == ModSource.Steam;
    public BitmapSource? LocalThumbnail => localThumbnail.Value;
    public ulong? WorkshopId => Folder.WorkshopId;

    public ModTile? Tile
    {
        get;
        set
        {
            if (Set(ref field, value)) Raise(nameof(Name));
        }
    }

    public bool Enabled
    {
        get;
        set
        {
            if (!Set(ref field, value)) return;
            if (value) IsHidden = false;
            NotifyActivation();
        }
    }
    public bool IsHidden
    {
        get;
        set
        {
            if (!Set(ref field, value)) return;
            if (value) Enabled = false;
            NotifyActivation();
        }
    }
    public bool IsOff => !Enabled && !IsHidden;
    public ModActivation Activation => Enabled ? ModActivation.On : IsHidden ? ModActivation.Hidden : ModActivation.Off;
    public string ActivationToolTip => Activation switch
    {
        ModActivation.Hidden => "Disable and Hide this Mod from the Launcher",
        ModActivation.Off => "Disable this Mod",
        _ => "Load this mod when UBOAT starts"
    };
    public bool CanHide => Source != ModSource.Missing && (Source != ModSource.Steam || WorkshopId is > 0);
    public void NotifyActivation()
    {
        Raise(nameof(Activation)); Raise(nameof(IsOff)); Raise(nameof(ActivationToolTip));
    }
    public string Ordinal { get; set => Set(ref field, value); } = "";

    public bool Confirming { get; set => Set(ref field, value); }

    public string? Issue
    {
        get;
        set
        {
            if (Set(ref field, value)) Raise(nameof(Summary));
        }
    }

    public bool IsError { get; set => Set(ref field, value); }
    public bool HasErrorReport { get; set => Set(ref field, value); }
    public bool HasPreviousErrorReport { get; set => Set(ref field, value); }
    public bool HasSettings { get; set => Set(ref field, value); }
    public string? RollbackNote { get; set => Set(ref field, value); }
    public bool CanFix { get; set => Set(ref field, value); }
    public LocalCopyConflict? CopyConflict { get; internal set; }

    public string Summary => Issue?.Split('\n')[0] ?? Details;

    internal void RefreshLanguage()
    {
        Raise(nameof(Details));
        Raise(nameof(Summary));
    }

    public string Name => Tile?.Title ?? (Folder.Manifest?.Name is { Length: > 0 } name ? name : Key);

    public string Details
    {
        get
        {
            if (Source == ModSource.Missing) return AppLanguage.Text("Its files are gone. Remove it from the list, or reinstall it.");
            if (Folder.Manifest is not { } manifest) return AppLanguage.Text("No manifest");

            var parts = new List<string>();
            if (manifest.Version.Length > 0) parts.Add(string.Format(AppLanguage.Text("Version {0}"), manifest.Version));
            var releases = manifest.GameVersions.Select(v => v.Split(' ')[0]).Distinct().ToList();
            if (releases.Count > 0)
                parts.Add(string.Format(AppLanguage.Text("made for {0}"),
                    AppLanguage.Current.Code == "en" ? string.Join(" and ", releases) : string.Join(", ", releases)));
            return parts.Count > 0 ? string.Join(", ", parts) : AppLanguage.Text("No version given");
        }
    }

    public string SourceLabel => Source switch
    {
        ModSource.Steam => "Steam mod",
        ModSource.Download => "Flotilla",
        ModSource.Local => "Local mod",
        _ => "Missing",
    };

    public string SourceTip => Source switch
    {
        ModSource.Steam => "Subscribed in Steam. Steam keeps it up to date.",
        ModSource.Download => "Installed by Flotilla with SteamCMD.",
        ModSource.Local => "A folder you put in UBOAT's Mods folder yourself.",
        _ => "Listed in modlist.txt, but its files aren't on this PC.",
    };

    public string RemoveTip => Source switch
    {
        ModSource.Steam => "Uninstall Steam Workshop mod",
        ModSource.Missing => "Remove from the list",
        _ => "Uninstall",
    };
}

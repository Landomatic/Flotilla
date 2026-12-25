using System.IO;
using System.Windows;
using System.Windows.Controls;
using Flotilla.UI;
using Microsoft.Win32;

namespace Flotilla.Views;

public partial class SettingsView : UserControl
{
    long? cacheSize;
    long? backupSize;

    public SettingsView()
    {
        InitializeComponent();
        RefreshLanguage();
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible) await RefreshAsync();
        };
    }

    public async Task RefreshAsync()
    {
        if (DataContext is not Library library) return;
        RefreshLanguage();
        ResetFolder.Visibility = library.Settings.DataFolder is { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        var sizes = await Task.WhenAll(Task.Run(library.CacheSize), Task.Run(library.BackupSize));
        ShowCacheSize(sizes[0]);
        ShowBackupSize(sizes[1]);
    }

    public void RefreshLanguage()
    {
        VersionText.Text = string.Format(AppLanguage.Text("Flotilla version {0}"), Updater.Current);
        if (DataContext is Library { Settings: var settings })
            FolderText.Text = settings.DataFolder is { Length: > 0 } custom && custom != Paths.Game
                ? string.Format(AppLanguage.Text("{0} (used after Flotilla restarts)"), custom)
                : Paths.Game;
        ShowCacheSize(cacheSize);
        ShowBackupSize(backupSize);
    }

    void ShowCacheSize(long? size)
    {
        cacheSize = size;
        ClearNow.Content = size switch
        {
            > 0 => string.Format(AppLanguage.Text("Clear now ({0:0} MB)"), size.Value / (1024.0 * 1024)),
            0 => AppLanguage.Text("Clear now (empty)"),
            _ => AppLanguage.Text("Clear now"),
        };
    }

    void ShowBackupSize(long? size)
    {
        backupSize = size;
        DeleteBackups.Content = size switch
        {
            > 0 => string.Format(AppLanguage.Text("Delete backups ({0:0} MB)"), size.Value / (1024.0 * 1024)),
            0 => AppLanguage.Text("Delete backups (none)"),
            _ => AppLanguage.Text("Delete backups"),
        };
        DeleteBackups.IsEnabled = size > 0;
    }

    void OnDeleteBackups(object sender, RoutedEventArgs e)
    {
        if (Library.DeleteBackups()) ShowBackupSize(0);
    }

    void OnOpenRecoveryFolder(object sender, RoutedEventArgs e) => Library.OpenRecoveredModsFolder();

    void OnDeleteRecoveredCopies(object sender, RoutedEventArgs e)
    {
        try
        {
            new DeleteRecoveredCopiesWindow(Library, Library.AllRecoveredCopies()) { Owner = Window.GetWindow(this) }.ShowDialog();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { Library.Status.Warn(string.Format(AppLanguage.Text("Could not read the recovered copies: {0}"), error.Message)); }
    }

    public event Action? TourRequested;
    public event Action? UpdateCheckRequested;
    public event Action? RestartRequested;
    public event Action? CountMeChanged;

    Library Library => (Library)DataContext;

    void OnChanged(object sender, RoutedEventArgs e) => Library.SettingsChanged();

    void OnCountMe(object sender, RoutedEventArgs e)
    {
        Library.SettingsChanged();
        CountMeChanged?.Invoke();
    }

    void OnClearCache(object sender, RoutedEventArgs e)
    {
        if (Library.ClearCache()) ShowCacheSize(0);
    }

    void OnCheckUpdates(object sender, RoutedEventArgs e) => UpdateCheckRequested?.Invoke();

    void OnTour(object sender, RoutedEventArgs e) => TourRequested?.Invoke();

    void OnLegacyUpgradeNotice(object sender, RoutedEventArgs e) =>
        new LegacyUpgradeNoticeWindow { Owner = Window.GetWindow(this) }.ShowDialog();

    void OnChangeFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = AppLanguage.Text("Choose UBOAT's data folder"), InitialDirectory = Paths.Game };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        var folder = dialog.FolderName;
        if (!File.Exists(Path.Combine(folder, "modlist.txt")) && !Directory.Exists(Path.Combine(folder, "Mods")) && !Directory.Exists(Path.Combine(folder, "Saves")))
        {
            Library.Status.Warn(AppLanguage.Text("That doesn't look like UBOAT's data folder. It should have Mods, Saves or modlist.txt in it."));
            return;
        }
        UseFolder(folder);
    }

    void OnResetFolder(object sender, RoutedEventArgs e) => UseFolder(null);

    void UseFolder(string? folder)
    {
        Library.Settings.DataFolder = folder;
        Library.SettingsChanged();
        RestartRequested?.Invoke();
    }

    void OnOpenData(object sender, RoutedEventArgs e) => Shell.Open(Paths.Game);

    void OnOpenMods(object sender, RoutedEventArgs e) => Library.OpenModsFolder();
    void OnOpenWorkshop(object sender, RoutedEventArgs e) => Library.OpenWorkshopFolder();

    void OnOpenFlotilla(object sender, RoutedEventArgs e) => Shell.Open(Paths.AppData);

    void OnOpenLog(object sender, RoutedEventArgs e)
    {
        if (File.Exists(Paths.GameLog)) Shell.Open(Paths.GameLog);
        else Library.Status.Say(AppLanguage.Text("There's no game log yet. UBOAT writes one when it runs."));
    }
}

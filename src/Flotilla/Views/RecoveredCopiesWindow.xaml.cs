using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Flotilla.Mods;
using Flotilla.UI;

namespace Flotilla.Views;

public partial class RecoveredCopiesWindow : Window
{
    sealed class CopyRow(RecoveredModCopy copy, string version, string date, string format) : Observable
    {
        public RecoveredModCopy Copy { get; } = copy;
        public string Version { get; } = version;
        public string Date { get; } = date;
        public string Format { get => field ?? format; set => Set(ref field, value); }
    }

    public RecoveredModCopy? SelectedCopy => (Copies.SelectedItem as CopyRow)?.Copy;
    readonly bool workshop;
    readonly Func<Task<string?>>? save;
    readonly Func<IReadOnlyList<RecoveredModCopy>>? reload;
    readonly Library? library;
    readonly bool showNames;
    IReadOnlyList<RecoveredModCopy> displayed = [];
    bool saving;
    bool checkingSpace;

    public RecoveredCopiesWindow(string name, IReadOnlyList<RecoveredModCopy> copies, bool workshop = false,
        Func<Task<string?>>? save = null, Func<IReadOnlyList<RecoveredModCopy>>? reload = null,
        Library? library = null, bool showNames = false)
    {
        this.workshop = workshop;
        this.save = save;
        this.reload = reload;
        this.library = library;
        this.showNames = showNames;
        InitializeComponent();
        ModName.Text = name;
        SaveButton.Visibility = save is null ? Visibility.Collapsed : Visibility.Visible;
        OpenButton.Visibility = DeleteButton.Visibility = library is null ? Visibility.Collapsed : Visibility.Visible;
        if (workshop) RestoreButton.Content = AppLanguage.Text("Restore as local mod");
        Closing += (_, e) => e.Cancel = saving || checkingSpace;
        ShowCopies(copies);
    }

    void ShowCopies(IReadOnlyList<RecoveredModCopy> copies)
    {
        displayed = copies;
        Instructions.Text = AppLanguage.Text(copies.Count == 0
            ? showNames ? "No recovered copies were found." : "No recovered copies were found for this mod."
            : workshop ? "Choose a Workshop version to restore as a local mod."
            : "Choose a version by its recovery date. Flotilla will save the current copy before restoring it.");
        var culture = CultureInfo.GetCultureInfo(AppLanguage.Current.Code);
        var rows = copies.Select(copy => new CopyRow(copy,
            showNames || copy.WorkshopId is not null ? RecoveredCopyLabel(copy) : Library.DisplayCopyVersion(copy.Version),
            copy.RecoveredUtc.ToLocalTime().ToString("G", culture), RecoveredCopyFormat(copy))).ToList();
        Copies.ItemsSource = rows;
        if (library is not null) _ = ShowStoredSizesAsync(rows, culture);
        Copies.Visibility = RestoreButton.Visibility = copies.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        DeleteButton.IsEnabled = copies.Count > 0;
    }

    async Task ShowStoredSizesAsync(IReadOnlyList<CopyRow> rows, CultureInfo culture)
    {
        foreach (var row in rows)
        {
            if (!ReferenceEquals(Copies.ItemsSource, rows)) return;
            try
            {
                var bytes = await library!.RecoveredStoredSizeAsync(row.Copy);
                var size = bytes >= 1024L * 1024
                    ? (bytes / (1024d * 1024)).ToString("0.##", culture) + " MiB"
                    : (bytes / 1024d).ToString("0.##", culture) + " KiB";
                row.Format = $"{RecoveredCopyFormat(row.Copy)} · {size}";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            { row.Format = $"{RecoveredCopyFormat(row.Copy)} · {AppLanguage.Text("Size unavailable")}"; }
        }
    }

    internal static string RecoveredCopyLabel(RecoveredModCopy copy)
    {
        var name = copy.Name.Length > 0 ? copy.Name : Path.GetFileName(copy.Path);
        var source = copy.WorkshopId is { } id ? $"{AppLanguage.Text("Workshop")} {id}" : AppLanguage.Text("Local mod");
        return $"{name} · {source} · {Library.DisplayCopyVersion(copy.Version)}";
    }

    internal static string RecoveredCopyFormat(RecoveredModCopy copy) => !copy.IsZip
        ? AppLanguage.Text("Folder")
        : copy.ChecksumMissing ? $"ZIP · {AppLanguage.Text("Missing Backup.sha256")}" : "ZIP";

    void OnOpenFolder(object sender, RoutedEventArgs e) => library?.OpenRecoveredModsFolder(SelectedCopy);

    void OnDeleteCopies(object sender, RoutedEventArgs e)
    {
        if (library is null || reload is null || saving) return;
        new DeleteRecoveredCopiesWindow(library, displayed, SelectedCopy) { Owner = this }.ShowDialog();
        try { ShowCopies(reload()); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { Feedback.Text = string.Format(AppLanguage.Text("Could not read the recovered copies: {0}"), error.Message); }
    }

    async void OnSaveCopy(object sender, RoutedEventArgs e)
    {
        if (save is null || reload is null || saving) return;
        saving = true;
        SaveButton.IsEnabled = CloseButton.IsEnabled = RestoreButton.IsEnabled = Copies.IsEnabled = OpenButton.IsEnabled = DeleteButton.IsEnabled = false;
        Feedback.Text = AppLanguage.Text("Saving copies…");
        try
        {
            var error = await save();
            if (error is null) ShowCopies(reload());
            Feedback.Text = error ?? AppLanguage.Text("Current copy saved.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { Feedback.Text = string.Format(AppLanguage.Text("Could not read the recovered copies: {0}"), error.Message); }
        finally
        {
            saving = false;
            SaveButton.IsEnabled = CloseButton.IsEnabled = Copies.IsEnabled = OpenButton.IsEnabled = true;
            UpdateRestoreButton();
            DeleteButton.IsEnabled = displayed.Count > 0;
        }
    }

    void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!saving && !checkingSpace)
            Feedback.Text = SelectedCopy?.ChecksumMissing == true
                ? AppLanguage.Text("Restore requires the matching Backup.sha256 file.") : "";
        UpdateRestoreButton();
    }

    void UpdateRestoreButton()
    {
        RestoreButton.Content = AppLanguage.Text(workshop || SelectedCopy?.WorkshopId is not null
            ? "Restore as local mod" : "Restore selected copy");
        RestoreButton.IsEnabled = !saving && !checkingSpace && SelectedCopy is { ChecksumMissing: false };
    }

    async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (library is null || saving || checkingSpace || SelectedCopy is not { ChecksumMissing: false } copy) return;
        checkingSpace = true;
        CloseButton.IsEnabled = Copies.IsEnabled = SaveButton.IsEnabled = OpenButton.IsEnabled =
            DeleteButton.IsEnabled = RestoreButton.IsEnabled = false;
        Feedback.Text = AppLanguage.Text("Checking folders and estimating space…");
        var confirmed = false;
        try
        {
            var space = await library.EstimateRecoveryRestoreAsync(copy);
            Feedback.Text = space.Summary;
            if (!space.Fits)
            {
                Feedback.Text = AppLanguage.Text("There is not enough disk space to restore this copy.") + "\n" + space.Summary;
                return;
            }
            var prompt = space.Summary;
            var warnSteam = copy.WorkshopId is { } id && library.WorkshopCopyEnabled(id);
            if (warnSteam)
                prompt += "\n\n" + AppLanguage.Text("The Steam copy is still On. The restored local mod will be Off so both copies do not load together.");
            confirmed = MessageBox.Show(this, prompt, RestoreButton.Content.ToString(),
                MessageBoxButton.OKCancel, warnSteam ? MessageBoxImage.Warning : MessageBoxImage.Information,
                MessageBoxResult.Cancel) == MessageBoxResult.OK;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException)
        {
            Feedback.Text = string.Format(AppLanguage.Text("Could not restore the recovered copy: {0}"), error.Message);
        }
        finally
        {
            checkingSpace = false;
            CloseButton.IsEnabled = Copies.IsEnabled = SaveButton.IsEnabled = OpenButton.IsEnabled = true;
            DeleteButton.IsEnabled = displayed.Count > 0;
            UpdateRestoreButton();
        }
        if (confirmed) DialogResult = true;
    }
}

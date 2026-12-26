using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Flotilla.Mods;
using Flotilla.UI;

namespace Flotilla.Views;

public partial class DeleteRecoveredCopiesWindow : Window
{
    sealed record Entry(RecoveredModCopy Copy, string Label);
    readonly Library library;
    readonly ObservableCollection<Entry> entries;
    int selection;
    bool deleting;
    bool closed;

    public DeleteRecoveredCopiesWindow(Library library, IReadOnlyList<RecoveredModCopy> copies, RecoveredModCopy? selected = null)
    {
        this.library = library;
        InitializeComponent();
        var culture = CultureInfo.GetCultureInfo(AppLanguage.Current.Code);
        entries = new(copies.Select(copy => new Entry(copy,
            $"{RecoveredCopiesWindow.RecoveredCopyLabel(copy)} · {RecoveredCopiesWindow.RecoveredCopyFormat(copy)} · {copy.RecoveredUtc.ToLocalTime().ToString("G", culture)}")));
        Copies.ItemsSource = entries;
        Summary.Text = AppLanguage.Text(entries.Count == 0 ? "No recovered copies were found." : "No copies selected.");
        if (selected is not null) Copies.SelectedItem = entries.FirstOrDefault(entry => entry.Copy == selected);
        Closing += (_, e) => e.Cancel = deleting;
        Closed += (_, _) => closed = true;
    }

    async void OnSelection(object sender, SelectionChangedEventArgs e)
    {
        if (deleting) return;
        var request = ++selection;
        var picked = Copies.SelectedItems.Cast<Entry>().Select(entry => entry.Copy).ToList();
        DeleteButton.IsEnabled = false;
        if (picked.Count == 0) { Summary.Text = AppLanguage.Text("No copies selected."); return; }
        Summary.Text = AppLanguage.Text("Checking folders and estimating space…");
        try
        {
            var bytes = await library.RecoveredCopySizeAsync(picked);
            if (closed || request != selection) return;
            Summary.Text = string.Format(CultureInfo.GetCultureInfo(AppLanguage.Current.Code),
                AppLanguage.Text("{0} copies selected · about {1:N2} MiB"), picked.Count, bytes / (1024d * 1024));
            DeleteButton.IsEnabled = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!closed && request == selection)
                Summary.Text = string.Format(AppLanguage.Text("Could not read the recovered copies: {0}"), error.Message);
        }
    }

    async void OnDelete(object sender, RoutedEventArgs e)
    {
        var picked = Copies.SelectedItems.Cast<Entry>().ToList();
        if (deleting || picked.Count == 0) return;
        var confirm = AppLanguage.Text("Send the selected recovered copies to the Recycle Bin?") + "\n\n" + Summary.Text;
        if (MessageBox.Show(this, confirm, Title, MessageBoxButton.OKCancel, MessageBoxImage.Warning,
            MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        deleting = true;
        Copies.IsEnabled = CloseButton.IsEnabled = DeleteButton.IsEnabled = false;
        try
        {
            var outcome = await library.RecycleRecoveredCopiesAsync(picked.Select(entry => entry.Copy).ToList());
            var remaining = library.AllRecoveredCopies().Select(copy => copy.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in picked.Where(entry => !remaining.Contains(entry.Copy.Path))) entries.Remove(entry);
            Summary.Text = string.Format(AppLanguage.Text("{0} copies recycled · {1} failed"), outcome.Removed, outcome.Failed.Count);
            Result.Text = string.Join(Environment.NewLine, outcome.Failed);
            Result.Visibility = outcome.Failed.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        { Summary.Text = string.Format(AppLanguage.Text("Could not delete the recovered copies: {0}"), error.Message); }
        finally
        {
            Copies.UnselectAll();
            deleting = false;
            Copies.IsEnabled = CloseButton.IsEnabled = true;
        }
    }
}

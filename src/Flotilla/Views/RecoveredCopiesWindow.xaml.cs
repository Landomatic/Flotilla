using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Flotilla.Mods;
using Flotilla.UI;

namespace Flotilla.Views;

public partial class RecoveredCopiesWindow : Window
{
    sealed record CopyRow(RecoveredModCopy Copy, string Version, string Date);

    public RecoveredModCopy? SelectedCopy => (Copies.SelectedItem as CopyRow)?.Copy;

    public RecoveredCopiesWindow(string name, IReadOnlyList<RecoveredModCopy> copies)
    {
        InitializeComponent();
        ModName.Text = name;
        Instructions.Text = AppLanguage.Text(copies.Count == 0
            ? "No recovered copies were found for this mod."
            : "Choose a version by its recovery date. Flotilla will save the current copy before restoring it.");
        var culture = CultureInfo.GetCultureInfo(AppLanguage.Current.Code);
        Copies.ItemsSource = copies.Select(copy => new CopyRow(copy, Library.DisplayCopyVersion(copy.Version),
            copy.RecoveredUtc.ToLocalTime().ToString("G", culture))).ToList();
        Copies.Visibility = RestoreButton.Visibility = copies.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => RestoreButton.IsEnabled = SelectedCopy is not null;

    void OnRestore(object sender, RoutedEventArgs e)
    {
        if (SelectedCopy is not null) DialogResult = true;
    }
}

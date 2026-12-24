using System.Windows;
using Flotilla.Mods;
using Flotilla.UI;

namespace Flotilla.Views;

public partial class LocalCopyConflictWindow : Window
{
    public bool RestoreHidden { get; private set; }

    public LocalCopyConflictWindow(LocalCopyConflict conflict)
    {
        InitializeComponent();
        InstalledLabel.Text = string.Format(AppLanguage.Text("Installed copy ({0})"), Library.DisplayCopyVersion(conflict.InstalledVersion));
        HiddenLabel.Text = string.Format(AppLanguage.Text("Hidden copy ({0})"), Library.DisplayCopyVersion(conflict.HiddenVersion));
        InstalledPath.Text = conflict.Entry.Original;
        HiddenPath.Text = conflict.Entry.Parked;
    }

    void OnUseInstalled(object sender, RoutedEventArgs e) => DialogResult = true;

    void OnRestoreHidden(object sender, RoutedEventArgs e)
    {
        RestoreHidden = true;
        DialogResult = true;
    }
}

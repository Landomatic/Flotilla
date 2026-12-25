using System.Globalization;
using System.IO;
using System.Windows;
using Flotilla.UI;

namespace Flotilla.Views;

public partial class BulkBackupWindow : Window
{
    readonly Library library;
    ModBackupPlan? plan;
    int preview;
    bool saving;
    bool closed;

    public BulkBackupWindow(Library library)
    {
        this.library = library;
        InitializeComponent();
        Loaded += async (_, _) => await PreviewAsync();
        Closing += (_, e) => e.Cancel = saving;
        Closed += (_, _) => closed = true;
    }

    async void OnScope(object sender, RoutedEventArgs e) => await PreviewAsync();

    async Task PreviewAsync()
    {
        var request = ++preview;
        plan = null;
        BackUpButton.IsEnabled = false;
        Summary.Text = AppLanguage.Text("Checking folders and estimating space…");
        ShowReport("");
        try
        {
            var result = await library.PlanBackupsAsync(EnabledScope.IsChecked == true);
            if (closed || request != preview) return;
            plan = result;
            Summary.Text = string.Format(CultureInfo.GetCultureInfo(AppLanguage.Current.Code),
                AppLanguage.Text("{0} mods to back up · about {1:N2} MiB · {2} skipped"),
                result.Targets.Count, result.Bytes / (1024d * 1024), result.Skipped.Count);
            ShowReport(Section("Skipped", result.Skipped));
            BackUpButton.IsEnabled = result.Targets.Count > 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!closed && request == preview)
                Summary.Text = string.Format(AppLanguage.Text("Could not prepare the backup: {0}"), error.Message);
        }
    }

    async void OnBackUp(object sender, RoutedEventArgs e)
    {
        if (plan is not { Targets.Count: > 0 } selected || saving) return;
        saving = true;
        BackUpButton.IsEnabled = CloseButton.IsEnabled = EnabledScope.IsEnabled = AllScope.IsEnabled = false;
        Summary.Text = AppLanguage.Text("Saving copies…");
        try
        {
            var result = await library.BackUpModsAsync(selected);
            Summary.Text = string.Format(AppLanguage.Text("{0} saved · {1} skipped · {2} failed"),
                result.Saved.Count, selected.Skipped.Count, result.Failed.Count);
            ShowReport(string.Join(Environment.NewLine + Environment.NewLine,
                new[] { Section("Saved", result.Saved), Section("Skipped", selected.Skipped), Section("Failed", result.Failed) }
                    .Where(section => section.Length > 0)));
        }
        catch (InvalidOperationException error)
        { Summary.Text = string.Format(AppLanguage.Text("Could not prepare the backup: {0}"), error.Message); }
        finally
        {
            saving = false;
            CloseButton.IsEnabled = true;
        }
    }

    void ShowReport(string text)
    {
        Report.Text = text;
        Report.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    static string Section(string label, IReadOnlyList<string> names) => names.Count == 0 ? ""
        : AppLanguage.Text(label) + Environment.NewLine + string.Join(Environment.NewLine, names);
}

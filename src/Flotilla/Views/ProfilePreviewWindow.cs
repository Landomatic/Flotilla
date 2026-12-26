using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Flotilla.Mods;
using Flotilla.UI;

namespace Flotilla.Views;

public sealed record ProfilePreviewRow(int Position, string Name, string Key, bool IsInstalled, string CurrentState, string Version)
{
    public string Availability => AppLanguage.Text(IsInstalled ? "Installed" : "Missing on this PC");
    public string LocalizedState => AppLanguage.Text(CurrentState);
    public ulong? MissingWorkshopId => !IsInstalled && ModFolder.Missing(Key).WorkshopId is > 0 and var id ? id : null;
}

public sealed class ProfilePreviewWindow : Window
{
    public ProfilePreviewWindow(string name, IReadOnlyList<ProfilePreviewRow> rows, Action apply)
    {
        Title = string.Format(AppLanguage.Text("Profile preview – {0}"), name);
        Width = 1100; Height = 650; MinWidth = 850; MinHeight = 450;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("Bg");
        Foreground = (Brush)Application.Current.FindResource("Text");
        var panel = new DockPanel { Margin = new Thickness(20) };
        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 15) };
        heading.Children.Add(new TextBlock
        {
            Text = string.Format(AppLanguage.Text("Saved load order for {0}"), name),
            FontSize = 24, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap
        });
        var missing = rows.Count(row => !row.IsInstalled);
        heading.Children.Add(new TextBlock
        {
            Text = $"{AppLanguage.Text("Installed")} {rows.Count - missing}  ·  {AppLanguage.Text("Missing on this PC")} {missing}",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0)
        });
        DockPanel.SetDock(heading, Dock.Top); panel.Children.Add(heading);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 15, 0, 0) };
        var use = new Button { Content = AppLanguage.Text("Switch to this profile"), Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 12, 0) };
        use.Click += (_, _) => { Close(); apply(); };
        buttons.Children.Add(use);
        var close = new Button { Content = AppLanguage.Text("Close preview"), Padding = new Thickness(14, 8, 14, 8) };
        close.Click += (_, _) => Close();
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons);
        var view = new GridView();
        view.Columns.Add(Column("#", nameof(ProfilePreviewRow.Position), 42));
        view.Columns.Add(Column("Mod", nameof(ProfilePreviewRow.Name), 265));
        view.Columns.Add(Column("ID / folder", nameof(ProfilePreviewRow.Key), 150));
        view.Columns.Add(Column("Availability", nameof(ProfilePreviewRow.Availability), 175, "PreviewAvailability"));
        view.Columns.Add(Column("Current setup", nameof(ProfilePreviewRow.LocalizedState), 120, "PreviewActivation"));
        view.Columns.Add(Column("Installed version", nameof(ProfilePreviewRow.Version), 160));
        var list = new ListView { ItemsSource = rows, View = view,
            Background = (Brush)Application.Current.FindResource("Card"), Foreground = Foreground };
        list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "ProfilePreviewRow");
        if (rows.Any(row => row.MissingWorkshopId is not null))
        {
            var workshop = new Button
            {
                Content = AppLanguage.Text("View on the Workshop"),
                Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(12, 0, 0, 0),
                IsEnabled = false
            };
            list.SelectionChanged += (_, _) =>
                workshop.IsEnabled = list.SelectedItem is ProfilePreviewRow { MissingWorkshopId: not null };
            workshop.Click += (_, _) =>
            {
                if (list.SelectedItem is ProfilePreviewRow { MissingWorkshopId: { } id }) Shell.OpenInSteam(id);
            };
            buttons.Children.Add(workshop);
        }
        panel.Children.Add(list);
        Content = panel;
    }

    static GridViewColumn Column(string label, string path, double width, string? style = null)
    {
        var column = new GridViewColumn { Header = AppLanguage.Text(label), Width = width };
        if (style is null) column.DisplayMemberBinding = new Binding(path);
        else
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding(path));
            text.SetResourceReference(FrameworkElement.StyleProperty, style);
            column.CellTemplate = new DataTemplate { VisualTree = text };
        }
        return column;
    }
}

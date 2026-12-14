using System.Windows;
using System.Windows.Controls;
using Flotilla.UI;

namespace Flotilla.Views;

public partial class CreditsView : UserControl
{
    public CreditsView()
    {
        InitializeComponent();
        RefreshLanguage();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible || DataContext is not Library { Settings: var settings }) return;
            StatInstalled.Text = settings.ModsInstalled.ToString("N0");
            StatUpdated.Text = settings.UpdatesApplied.ToString("N0");
            StatLaunched.Text = settings.GamesLaunched.ToString("N0");
            StatErrors.Text = settings.ErrorsCaught.ToString("N0");
        };
    }

    public void RefreshLanguage() => VersionText.Text = string.Format(
        AppLanguage.Text("Flotilla {0} · Original app by Harry149 · Maintained by Landomatic"), Updater.Current);

    void OnGitHub(object sender, RoutedEventArgs e) => Shell.Open("https://github.com/Harry149");

    void OnFlotillaGitHub(object sender, RoutedEventArgs e) => Shell.Open("https://github.com/Landomatic/Flotilla");

    void OnKoFi(object sender, RoutedEventArgs e) => Shell.Open("https://ko-fi.com/landomatic");

    void OnPayPal(object sender, RoutedEventArgs e) => Shell.Open("https://paypal.me/QuinnZoie");

    void OnPingu(object sender, RoutedEventArgs e) => Shell.Open("https://buymeacoffee.com/pingu565");
}

using System.Windows;
using Flotilla.UI;

namespace Flotilla.Views;

public partial class LegacyUpgradeNoticeWindow : Window
{
    public LegacyUpgradeNoticeWindow()
    {
        InitializeComponent();
        NoticeHeading.Text = AppLanguage.Text("Upgrading from Harry's earlier amazing version 1.4 or older?");
        InstallParagraph.Text = AppLanguage.Text("Your existing local mods will remain where they're currently located. Steam can now manage future Workshop installs and updates via it's subscribe function for you automatically. This setting can be toggled, and does not move your existing local mod copies into or from your local Steam Workshop Repository. It is STRONGLY recommended to use the subscription setting to maximize joiner/host mod and session compatilbity.");
        DuplicatesParagraph.Text = AppLanguage.Text("If you have both copies of a mod and your group uses the Workshop version, disable the duplicate local copies via the installed tab, or move/delete them from the Local Mods folder before testing. You could also keep them as a backup copy. This notice will be in the settings menu for additional reference.");
    }

    void OnClose(object sender, RoutedEventArgs e) => Close();
}

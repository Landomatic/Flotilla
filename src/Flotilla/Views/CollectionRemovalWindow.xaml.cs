using System.Windows;
using Flotilla.Mods;
using Flotilla.UI;

namespace Flotilla.Views;

public partial class CollectionRemovalWindow : Window
{
    sealed class Choice(CollectionRemovalMod mod)
    {
        public CollectionRemovalMod Mod { get; } = mod;
        public bool Selected { get; set; } = mod.CanUnsubscribe;
        public string Protection => AppLanguage.Text(Mod.Protection switch
        {
            CollectionModProtection.SharedCollection => "Used by another subscribed collection",
            CollectionModProtection.SavedProfile => "Used by a saved profile",
            CollectionModProtection.PreExisting => "Subscription was already present",
            CollectionModProtection.AlreadyUnsubscribed => "Already unsubscribed",
            CollectionModProtection.Unverified => "Could not verify this subscription or whether another collection uses it",
            _ => "Added by Flotilla for this collection"
        });
    }

    readonly IReadOnlyList<Choice> choices;
    public IReadOnlyList<ulong> SelectedMods => choices.Where(choice => choice.Selected && choice.Mod.CanUnsubscribe)
        .Select(choice => choice.Mod.Id).ToList();

    public CollectionRemovalWindow(string name, IReadOnlyList<CollectionRemovalMod> mods)
    {
        InitializeComponent();
        choices = mods.Select(mod => new Choice(mod)).ToList();
        CollectionTitle.Text = name;
        Mods.ItemsSource = choices;
        RemoveButton.IsEnabled = choices.Any(choice => choice.Selected);
    }

    void OnSelectionChanged(object sender, RoutedEventArgs e) => RemoveButton.IsEnabled = SelectedMods.Count > 0;

    void OnUnsubscribe(object sender, RoutedEventArgs e)
    {
        if (SelectedMods.Count > 0) DialogResult = true;
    }
}

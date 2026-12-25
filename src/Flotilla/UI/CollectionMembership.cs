using System.Globalization;
using System.Windows;
using System.Windows.Data;
using Flotilla.Mods;

namespace Flotilla.UI;

public sealed class CollectionMembership : IMultiValueConverter
{
    public static bool AllSubscribed(IReadOnlyCollection<ulong>? ids, IReadOnlySet<ulong>? subscribed) =>
        ids is { Count: > 0 } && subscribed is not null && ids.All(subscribed.Contains);

    public static string Describe(IReadOnlyCollection<ulong>? ids, IReadOnlySet<ulong>? subscribed)
    {
        if (ids is null || subscribed is null) return "";
        return string.Format(CultureInfo.GetCultureInfo(AppLanguage.Current.Code),
            AppLanguage.Text("{0:N0} of {1:N0} subscribed"), ids.Count(subscribed.Contains), ids.Count);
    }

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [IReadOnlyList<PackEntry> mods, IReadOnlySet<ulong> subscribed]
            && AllSubscribed(mods.Select(mod => mod.WorkshopId ?? 0).ToList(), subscribed)
            ? Visibility.Visible : Visibility.Collapsed;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

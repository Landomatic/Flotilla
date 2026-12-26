using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace Flotilla.UI;

[MarkupExtensionReturnType(typeof(object))]
public sealed class TranslateExtension(string text) : MarkupExtension
{
    static readonly IValueConverter Translator = new TranslationConverter();
    static readonly IMultiValueConverter BoundTranslator = new BoundTranslationConverter();

    public bool IsPath { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) => CreateBinding().ProvideValue(serviceProvider);

    internal BindingBase CreateBinding()
    {
        var language = new Binding(nameof(AppLanguage.Code))
        {
            Source = AppLanguage.Current,
            Mode = BindingMode.OneWay,
        };
        if (IsPath)
        {
            var binding = new MultiBinding { Mode = BindingMode.OneWay, Converter = BoundTranslator };
            binding.Bindings.Add(new Binding(text));
            binding.Bindings.Add(language);
            return binding;
        }

        language.Converter = Translator;
        language.ConverterParameter = text;
        return language;
    }

    sealed class TranslationConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            AppLanguage.Text((string)parameter);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }

    sealed class BoundTranslationConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
            values[0] is string english ? AppLanguage.Text(english) : System.Windows.DependencyProperty.UnsetValue;

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}

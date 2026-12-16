using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Markup;

namespace Flotilla.UI;

public sealed record LanguageChoice(string Code, string Name);

public sealed class AppLanguage : INotifyPropertyChanged
{
    static readonly LanguageChoice[] Choices =
    [
        new("en", "English"), new("fr", "Français"), new("it", "Italiano"), new("de", "Deutsch"),
        new("es-ES", "Español (España)"), new("pl", "Polski"), new("ru", "Русский"),
        new("ko", "한국어"), new("zh-CN", "简体中文"), new("tr", "Türkçe"),
        new("cs", "Čeština"), new("pt-PT", "Português (Portugal)"), new("ja", "日本語"),
        new("uk", "Українська")
    ];

    public static AppLanguage Current { get; } = new();
    public static IReadOnlyList<LanguageChoice> Languages => Choices;
    readonly Dictionary<string, string[]> entries = new(StringComparer.Ordinal);
    int selected;

    AppLanguage()
    {
        using var stream = typeof(AppLanguage).Assembly.GetManifestResourceStream("Flotilla.Translations.txt");
        if (stream is null) return;
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var columns = line.Split('|');
            if (columns.Length != Choices.Length)
                throw new InvalidDataException($"Wrong number of translations for {columns[0]}.");
            entries.Add(columns[0], columns);
        }
    }

    public string Code => Choices[selected].Code;
    public event PropertyChangedEventHandler? PropertyChanged;

    public void Select(string? code)
    {
        var next = Array.FindIndex(Choices, choice => choice.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        next = Math.Max(0, next);
        if (next == selected) return;
        selected = next;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Code)));
    }

    public static string Text(string english)
    {
        return Current.entries.TryGetValue(english, out var columns) && columns[Current.selected].Length > 0
            ? columns[Current.selected] : english;
    }
}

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

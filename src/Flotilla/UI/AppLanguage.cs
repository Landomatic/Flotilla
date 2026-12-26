using System.ComponentModel;
using System.IO;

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

    internal static bool MatchesTranslation(string english, string label) =>
        Current.entries.TryGetValue(english, out var columns) &&
        columns.Any(text => text.Equals(label, StringComparison.OrdinalIgnoreCase));

    internal static IEnumerable<string> Labels(string english) =>
        Current.entries.TryGetValue(english, out var values) ? values : [english];

    public static string Text(string english)
    {
        return Current.entries.TryGetValue(english, out var columns) && columns[Current.selected].Length > 0
            ? columns[Current.selected] : english;
    }
}

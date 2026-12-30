using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Flotilla.UI;

namespace Flotilla.Mods;

public enum FieldKind { Switch, Number, Text }

public sealed class SettingField(string key, string value, FieldKind kind, string description)
{
    public string Key { get; } = key;
    public string Label { get; } = Words(key);
    public string Description { get; } = description;
    public FieldKind Kind { get; } = kind;
    public string Original { get; } = value;
    public string Value { get; set; } = value;
    public bool IsOn
    {
        get => Value.Equals("true", StringComparison.OrdinalIgnoreCase);
        set => Value = Original.Length > 0 && char.IsUpper(Original[0]) ? (value ? "True" : "False") : (value ? "true" : "false");
    }
    public bool IsSwitch => Kind == FieldKind.Switch;
    public bool Changed => Value != Original;

    static string Words(string key)
    {
        var spaced = Regex.Replace(key.Replace('_', ' ').Replace('-', ' '), "(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ").Trim();
        return spaced.Length == 0 ? key : char.ToUpperInvariant(spaced[0]) + spaced[1..].ToLowerInvariant();
    }
}

public sealed class SettingsFile
{
    static readonly Regex Assignment = new(@"^\s*([A-Za-z_][\w.-]*)\s*[=:]\s*(.*?)\s*$", RegexOptions.Compiled);
    static readonly Regex YamlAssignment = new(@"^([ ]*)([\p{L}_][\p{L}\p{N}_-]*):(?=[ \t]|$)[ \t]*([^#]*?)[ \t]*(?:(?<=\s)#.*)?$", RegexOptions.Compiled);
    static readonly Regex YamlNumber = new(@"^[-+]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][-+]?[0-9]+)?$", RegexOptions.Compiled);
    static readonly Regex YamlText = new(@"^[\p{L}][\p{L}\p{N} _.-]*$", RegexOptions.Compiled);
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    SettingsFile(string path, string about, List<SettingField> fields, bool json)
    {
        Path = path;
        About = about;
        Fields = fields;
        IsJson = json;
    }

    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    public string About { get; }
    public IReadOnlyList<SettingField> Fields { get; }
    public bool IsJson { get; }
    bool IsYaml => YamlExtension(Path);

    public static SettingsFile? Read(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            if (YamlExtension(path)) return FromYaml(path, text);
            return path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? FromJson(path, text) : FromLines(path, text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static SettingsFile? FromJson(string path, string text)
    {
        if (JsonNode.Parse(text, documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) is not JsonObject root) return null;

        var fields = new List<SettingField>();
        foreach (var (key, node) in root)
        {
            if (node is not JsonValue value) continue;
            var kind = value.GetValueKind();
            fields.Add(kind switch
            {
                JsonValueKind.True or JsonValueKind.False => new SettingField(key, kind == JsonValueKind.True ? "true" : "false", FieldKind.Switch, ""),
                JsonValueKind.Number => new SettingField(key, value.ToJsonString(), FieldKind.Number, ""),
                JsonValueKind.String => new SettingField(key, value.GetValue<string>(), FieldKind.Text, ""),
                _ => new SettingField(key, value.ToJsonString(), FieldKind.Text, ""),
            });
        }
        return fields.Count == 0 ? null : new SettingsFile(path, "", fields, json: true);
    }

    public static SettingsFile? FromLines(string path, string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var fields = new List<SettingField>();
        var comment = new List<string>();
        var about = new List<string>();
        var heading = true;

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith('#') || trimmed.StartsWith("//") || trimmed.StartsWith(';'))
            {
                comment.Add(trimmed.TrimStart('#', '/', ';').Trim());
                continue;
            }
            if (trimmed.Length == 0)
            {
                if (heading && comment.Count > 0) about.AddRange(comment);
                heading = false;
                comment.Clear();
                continue;
            }
            if (Assignment.Match(line) is not { Success: true } match)
            {
                comment.Clear();
                continue;
            }

            heading = false;
            var value = match.Groups[2].Value;
            var kind = value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("false", StringComparison.OrdinalIgnoreCase) ? FieldKind.Switch
                : double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _) ? FieldKind.Number
                : FieldKind.Text;
            fields.Add(new SettingField(match.Groups[1].Value, value, kind, string.Join(" ", comment)));
            comment.Clear();
        }
        return fields.Count == 0 ? null : new SettingsFile(path, string.Join(" ", about), fields, json: false);
    }

    static bool YamlExtension(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() is ".yaml" or ".yml";

    static FieldKind? YamlKind(string value)
    {
        if (bool.TryParse(value, out _)) return FieldKind.Switch;
        if (YamlNumber.IsMatch(value) && double.TryParse(value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)) return FieldKind.Number;
        if (YamlText.IsMatch(value) && !value.Equals("null", StringComparison.OrdinalIgnoreCase)) return FieldKind.Text;
        return null;
    }

    static SettingsFile? FromYaml(string path, string text)
    {
        var entries = YamlEntries(text, out var skipped);
        var fields = entries?.Select(entry => new SettingField(entry.Key, entry.Value.Value, entry.Kind, entry.Help)).ToList();
        if (entries is null || skipped)
        {
            const string note = "Some YAML settings need to be edited in the original file. Choose Open the file instead to view them.";
            return new SettingsFile(path, AppLanguage.Text(note), fields ?? [], json: false);
        }
        return fields is { Count: > 0 } ? new SettingsFile(path, "", fields, json: false) : null;
    }

    static List<YamlEntry>? YamlEntries(string text, out bool skippedValues)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var entries = new List<YamlEntry>();
        var parents = new List<(int Indent, string Path)>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        int? opaqueIndent = null;
        var opaqueLine = -1;
        skippedValues = false;
        var notes = new List<string>();
        bool documentStarted = false;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            string trimmed = line.Trim();
            if (trimmed.StartsWith('#'))
            {
                notes.Add(trimmed[1..].Trim());
                continue;
            }
            if (trimmed.Length == 0)
            {
                notes.Clear();
                continue;
            }
            if (trimmed == "---" && !documentStarted)
            {
                documentStarted = true;
                continue;
            }
            if (trimmed == "..." && !lines.Skip(i + 1).Any(rest => rest.Trim().Length > 0 && !rest.TrimStart().StartsWith('#')))
                break;
            if (trimmed is "---" or "..." || trimmed.StartsWith('%')) return null;
            documentStarted = true;

            int indent = line.Length - line.TrimStart().Length;
            if (opaqueIndent is int skipped && indent > skipped)
            {
                // An indented continuation makes the preceding value unsafe to edit.
                if (entries.Count > 0 && entries[^1].Line == opaqueLine)
                    entries.RemoveAt(entries.Count - 1);
                skippedValues = true;
                notes.Clear();
                continue;
            }
            opaqueIndent = null;
            while (parents.Count > 0 && parents[^1].Indent >= indent)
                parents.RemoveAt(parents.Count - 1);

            var match = YamlAssignment.Match(line);
            if (!match.Success)
            {
                opaqueIndent = indent;
                opaqueLine = i;
                skippedValues = true;
                notes.Clear();
                continue;
            }
            var name = match.Groups[2].Value;
            var key = parents.Count > 0 ? parents[^1].Path + "." + name : name;
            if (!keys.Add(key)) return null;

            var value = match.Groups[3];
            if (value.Length == 0)
                parents.Add((indent, key));
            else
            {
                if (YamlKind(value.Value) is { } kind)
                {
                    var help = string.Join(" ", notes.Append(line[(value.Index + value.Length)..].TrimStart().TrimStart('#').Trim())
                        .Where(note => note.Length > 0));
                    entries.Add(new YamlEntry(i, key, value, kind, help));
                }
                else skippedValues = true;
                opaqueIndent = indent;
                opaqueLine = i;
            }
            notes.Clear();
        }
        return entries;
    }

    sealed record YamlEntry(int Line, string Key, Group Value, FieldKind Kind, string Help);

    public string? Problem(SettingField field) =>
        IsYaml && YamlKind(field.Value.Trim()) != field.Kind
            ? $"{field.Label} needs a {field.Kind switch { FieldKind.Switch => "true or false value", FieldKind.Number => "number", _ => "plain text value" }}, like {field.Original}."
        :
        field.Kind == FieldKind.Number && !double.TryParse(field.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)
            ? $"{field.Label} needs a number, like {field.Original}."
            : null;

    public string Render(string original)
    {
        var changed = Fields.Where(f => f.Changed).ToDictionary(f => f.Key);
        if (changed.Count == 0) return original;

        if (IsYaml)
        {
            var entries = YamlEntries(original, out _) ?? throw new IOException("The YAML settings structure changed.");
            var yamlNewline = original.Contains("\r\n") ? "\r\n" : "\n";
            var yamlLines = original.Replace("\r\n", "\n").Split('\n');
            foreach (var entry in entries)
            {
                if (!changed.Remove(entry.Key, out var field)) continue;
                if (entry.Kind != field.Kind || Problem(field) is not null)
                    throw new IOException($"The YAML setting {field.Key} no longer has the expected value type.");
                var line = yamlLines[entry.Line];
                var value = entry.Value;
                yamlLines[entry.Line] = line[..value.Index] + field.Value.Trim() + line[(value.Index + value.Length)..];
            }
            if (changed.Count != 0) throw new IOException("The YAML settings structure changed.");
            return string.Join(yamlNewline, yamlLines);
        }

        if (IsJson)
        {
            var root = JsonNode.Parse(original, documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
            foreach (var field in changed.Values)
            {
                root[field.Key] = field.Kind switch
                {
                    FieldKind.Switch => JsonValue.Create(field.IsOn),
                    FieldKind.Number => JsonNode.Parse(field.Value.Trim()),
                    _ => JsonValue.Create(field.Value),
                };
            }
            return root.ToJsonString(Indented);
        }

        var newline = original.Contains("\r\n") ? "\r\n" : "\n";
        var output = new StringBuilder();
        var lines = original.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (Assignment.Match(line) is { Success: true } match && changed.TryGetValue(match.Groups[1].Value, out var field))
            {
                var at = match.Groups[2].Index;
                line = line[..at] + field.Value.Trim() + line[(at + match.Groups[2].Length)..];
            }
            output.Append(line);
            if (i < lines.Length - 1) output.Append(newline);
        }
        return output.ToString();
    }

    public void Save()
    {
        var original = File.ReadAllText(Path);
        var temporary = Path + ".tmp";
        File.WriteAllText(temporary, Render(original), new UTF8Encoding(false));
        File.Move(temporary, Path, overwrite: true);
    }

    static readonly string[] ConfigExtensions = [".txt", ".json", ".ini", ".cfg", ".yaml", ".yml"];
    static readonly string[] SettingsTerms = AppLanguage.Labels("Settings").Concat([
        "setting", "config", "configuration", "preferences", "options",
        "configurazione", "konfiguration", "configuración", "configuração",
        "konfiguracja", "конфигурация", "настройки", "конфігурація",
        "구성", "配置", "yapılandırma", "konfigurace", "環境設定"
    ]).Select(NormalizeName).Where(term => term.Length > 0).Distinct()
        .OrderByDescending(term => term.Length).ToArray();
    static readonly EnumerationOptions Nested = new()
    {
        RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint
    };

    public static Dictionary<string, List<string>> Find(string game, string modsRoot, IEnumerable<ModFolder> mods)
    {
        var installed = mods.Where(mod => mod.Path is not null && Directory.Exists(mod.Path)).ToList();
        var owners = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var aliases = installed.ToDictionary(mod => mod.Key, mod => new[] {
            mod.Key, mod.Manifest?.Name, mod.Manifest?.AssemblyName, System.IO.Path.GetFileName(mod.Path), mod.WorkshopId?.ToString()
        }.OfType<string>().Select(NormalizeName).Where(name => name.Length > 0).ToHashSet(StringComparer.Ordinal),
            StringComparer.OrdinalIgnoreCase);

        foreach (var mod in installed)
            foreach (var file in Files(mod.Path!, Nested).Where(file => IsCandidate(file) && LooksLikeSettings(file, mod.Path!)))
                Add(mod.Key, file);

        var rootFiles = Files(game, new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint });
        var shared = rootFiles.Concat(SharedFiles(game, "ModData")).Concat(SharedFiles(game, "mod-data"))
            .Concat(SharedFiles(modsRoot, excludeMods: true));
        var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in shared.Where(IsCandidate).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var filename = System.IO.Path.GetFileName(file);
            var parent = System.IO.Path.GetDirectoryName(file)!;
            if (YamlExtension(file) && !parent.Equals(game, StringComparison.OrdinalIgnoreCase) && !LooksLikeSettings(file, game)) continue;
            var identities = FileIdentities(System.IO.Path.GetFileNameWithoutExtension(file)).ToList();
            for (var dir = new DirectoryInfo(parent); dir is not null &&
                !dir.FullName.Equals(game, StringComparison.OrdinalIgnoreCase) &&
                !dir.FullName.Equals(modsRoot, StringComparison.OrdinalIgnoreCase); dir = dir.Parent)
                identities.Add(NormalizeName(dir.Name));

            var matches = installed.Where(mod => identities.Any(aliases[mod.Key].Contains)).ToList();
            if (matches.Count == 0)
            {
                if (!parent.Equals(game, StringComparison.OrdinalIgnoreCase) && !LooksLikeSettings(file, game)) continue;
                matches = installed.Where(mod =>
                {
                    if (!sources.TryGetValue(mod.Key, out var source))
                        sources[mod.Key] = source = ReadSourceHints(mod.Path!);
                    return source.Contains(filename, StringComparison.OrdinalIgnoreCase);
                }).ToList();
            }
            if (matches.Count == 1) Add(matches[0].Key, file);
            else if (matches.Count > 1 && matches[0].WorkshopId is { } id && matches.All(mod => mod.WorkshopId == id))
                foreach (var mod in matches) Add(mod.Key, file);
        }

        return owners;

        void Add(string key, string file)
        {
            var info = new FileInfo(file);
            try { if (!info.Exists || info.Length > 1024 * 1024 || Read(file) is null) return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
            if (!owners.TryGetValue(key, out var files)) owners[key] = files = [];
            if (!files.Contains(file, StringComparer.OrdinalIgnoreCase)) files.Add(file);
        }
    }

    static IEnumerable<string> SharedFiles(string root, string? folder = null, bool excludeMods = false)
    {
        var path = folder is null ? root : System.IO.Path.Combine(root, folder);
        if (!Directory.Exists(path)) return [];
        if (!excludeMods) return Files(path, Nested);

        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return Files(path, options).Concat(Directory.EnumerateDirectories(path, "*", options)
            .Where(dir => !File.Exists(System.IO.Path.Combine(dir, "Manifest.json")))
            .SelectMany(dir => Files(dir, Nested)));
    }

    static IEnumerable<string> Files(string path, EnumerationOptions options) =>
        Directory.Exists(path) ? Directory.EnumerateFiles(path, "*", options) : [];

    static string ReadSourceHints(string folder)
    {
        var result = new StringBuilder();
        foreach (var file in Files(folder, Nested).Where(file => file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).Take(400))
        {
            try { if (new FileInfo(file).Length <= 1024 * 1024) result.Append(File.ReadAllText(file)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        foreach (var dll in Files(folder, Nested).Where(file => file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).Take(50))
            result.Append(' ').Append(System.IO.Path.GetFileNameWithoutExtension(dll)).Append(' ');
        return result.ToString();
    }

    static IEnumerable<string> FileIdentities(string name)
    {
        var normalized = NormalizeName(name);
        yield return normalized;
        foreach (var term in SettingsTerms)
        {
            if (normalized.Length <= term.Length) continue;
            if (normalized.StartsWith(term, StringComparison.Ordinal)) yield return normalized[term.Length..];
            if (normalized.EndsWith(term, StringComparison.Ordinal)) yield return normalized[..^term.Length];
        }
    }

    static string NormalizeName(string name) =>
        string.Concat(name.Normalize(NormalizationForm.FormD).Where(char.IsLetterOrDigit)).ToUpperInvariant();

    static bool IsCandidate(string file)
    {
        var name = System.IO.Path.GetFileName(file);
        return ConfigExtensions.Contains(System.IO.Path.GetExtension(file), StringComparer.OrdinalIgnoreCase) &&
            !name.StartsWith("output_log", StringComparison.OrdinalIgnoreCase) &&
            !name.StartsWith("modlist", StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("Manifest.json", StringComparison.OrdinalIgnoreCase);
    }

    static bool LooksLikeSettings(string path, string root) =>
        System.IO.Path.GetExtension(path).ToLowerInvariant() is ".ini" or ".cfg" ||
        System.IO.Path.GetRelativePath(root, path).Split(System.IO.Path.DirectorySeparatorChar)
            .Select(NormalizeName).Any(part => SettingsTerms.Any(term => part.Contains(term, StringComparison.Ordinal)));
}

using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Flotilla.Mods;

public static partial class UboatVersion
{
    const int PlayerSettingsClass = 129;

    public static bool IsExpanded(string? version) =>
        version?.TrimStart().StartsWith("Uboat Expanded", StringComparison.OrdinalIgnoreCase) == true;

    public static string? Resolve(string? installed, string? reported, string? saved)
    {
        if (installed is not null) return installed;
        var version = reported ?? saved;
        return IsExpanded(version) ? null : version;
    }

    public static string? ReadPlayerSettings(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            using var reader = new BinaryReader(file);
            return ReadPlayerSettings(reader);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    static string? ReadPlayerSettings(BinaryReader reader)
    {
        // Unity serialized-file format 22 has an extended big-endian header.
        // UBOAT's standalone player uses little-endian metadata without a type tree.
        var header = reader.ReadBytes(48).AsSpan();
        if (header.Length != 48 || BinaryPrimitives.ReadUInt32BigEndian(header[8..]) != 22 || header[16] != 0)
            return null;

        var metadataSize = BinaryPrimitives.ReadUInt32BigEndian(header[20..]);
        var dataOffset = BinaryPrimitives.ReadInt64BigEndian(header[32..]);
        var stream = reader.BaseStream;
        var metadataEnd = 48L + metadataSize;
        if (metadataEnd > dataOffset || dataOffset > stream.Length)
            return null;

        var engineVersionLength = 0;
        while (reader.ReadByte() != 0 && ++engineVersionLength < 64) { }
        if (engineVersionLength == 64) return null;
        reader.ReadInt32(); // Target platform.
        if (reader.ReadBoolean()) return null;

        var typeCount = reader.ReadInt32();
        if (typeCount is < 1 or > 4096 || stream.Position + 23L * typeCount > metadataEnd)
            return null;
        var classes = new int[typeCount];
        for (var i = 0; i < classes.Length; i++)
        {
            classes[i] = reader.ReadInt32();
            stream.Position += classes[i] == 114 ? 35 : 19; // Stripped and script flags, optional script ID, type hash.
        }
        if (stream.Position + 4 > metadataEnd) return null;

        var objectCount = reader.ReadInt32();
        if (objectCount is < 1 or > 100000) return null;
        for (var i = 0; i < objectCount; i++)
        {
            stream.Position = (stream.Position + 3) & ~3L;
            if (stream.Position + 24 > metadataEnd) return null;
            reader.ReadInt64(); // Path ID.
            var offset = reader.ReadInt64();
            var count = reader.ReadUInt32();
            var type = reader.ReadInt32();
            if (type < 0 || type >= classes.Length) return null;
            if (classes[type] != PlayerSettingsClass) continue;
            if (offset < 0 || offset > stream.Length - dataOffset || count > stream.Length - dataOffset - offset || count > 65536)
                return null;
            stream.Position = dataOffset + offset;
            return FindBundleVersion(reader.ReadBytes((int)count));
        }
        return null;
    }

    static string? FindBundleVersion(ReadOnlySpan<byte> settings)
    {
        var product = false;
        var studio = false;
        string? version = null;
        // Search aligned length-prefixed strings only within PlayerSettings.
        // An unfamiliar or ambiguous version format is safer to leave unknown.
        for (var i = 0; i + 4 <= settings.Length; i += 4)
        {
            var length = BinaryPrimitives.ReadInt32LittleEndian(settings[i..]);
            if (length is < 4 or > 40 || length > settings.Length - i - 4) continue;
            var value = settings.Slice(i + 4, length);
            if (value.SequenceEqual("UBOAT"u8)) product = true;
            if (value.SequenceEqual("Deep Water Studio"u8)) studio = true;
            var match = BundleVersion().Match(Encoding.ASCII.GetString(value));
            if (!match.Success) continue;
            var parsed = match.Groups["release"].Value;
            if (match.Groups["patch"].Success) parsed += " Patch " + match.Groups["patch"].Value;
            if (version is not null && version != parsed) return null;
            version = parsed;
        }
        return product && studio ? version : null;
    }

    [GeneratedRegex(@"\A(?<release>20[0-9]{2}\.[0-9]+)(?:[- ]patch ?(?<patch>[0-9]+))?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BundleVersion();
}

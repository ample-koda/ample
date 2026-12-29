using System.Collections;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;

namespace Ample.Tracker.Tests;

/// <summary>The module files of the corpus (made byte by byte by tools/tracker-oracle/files.py, not by a writer of AMPLE) and a way to ask a
/// model for a value by its path, as the JavaScript tests do.</summary>
internal static class TrackerFixtures
{
    /// <summary>The files, with what a reader finds in them.</summary>
    public static JsonElement Files { get; } = Corpus.Json("files.json");

    /// <summary>The names of the files.</summary>
    public static IEnumerable<string> Names => Files.List("files").Select(f => f.Str("name"));

    /// <summary>One of the files.</summary>
    public static JsonElement File(string name) =>
        Files.List("files").Concat(Files.List("refused")).First(f => f.Str("name") == name);

    /// <summary>The bytes of a file.</summary>
    /// <summary>What a reader works with, over these bytes as the whole file.</summary>
    internal static Ample.Tracker.Formats.ReadContext Context(byte[] file, CancellationToken token = default) => new(
        new Ample.Tracker.Formats.Bytes(file, file.Length), new TrackerSniff(TrackerFormat.It, "", "it", "", true, ""), TrackerLimits.Default, token, null);

    public static byte[] Bytes(string name) => Unpack(File(name).Str("bytes"));

    /// <summary>Bytes that a corpus file holds as base64 of zlib data.</summary>
    public static byte[] Unpack(string text)
    {
        using MemoryStream packed = new(Convert.FromBase64String(text));
        using ZLibStream zlib = new(packed, CompressionMode.Decompress);
        using MemoryStream plain = new();
        zlib.CopyTo(plain);
        return plain.ToArray();
    }

    /// <summary>The module in a file.</summary>
    public static TrackerModule Module(string name) =>
        TrackerFormats.Read(Bytes(name), TrackerLimits.Default, CancellationToken.None).Module ?? throw new InvalidOperationException($"{name} is no module");

    /// <summary>A value of a model by its path, such as <c>samples.0.loop.start</c>.</summary>
    public static object? Dig(object? from, string path)
    {
        object? at = from;
        foreach (string part in path.Split('.'))
        {
            if (at is null) return null;
            at = Plain(at);
            if (at is IList list) at = part == "length" ? list.Count : list[int.Parse(part, CultureInfo.InvariantCulture)];
            else at = Property(at!, part).GetValue(at);
        }

        return Plain(at);
    }

    private static PropertyInfo Property(object of, string name) =>
        of.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException($"{of.GetType().Name} has no {name}");

    private static object? Plain(object? value) => value switch
    {
        ReadOnlyMemory<short> samples => samples.ToArray(),
        ReadOnlyMemory<byte> bytes => bytes.ToArray(),
        TrackerCell c => new object[] { c.Note, c.Instrument, (int)c.VolumeCommand, c.Volume, (int)c.Effect, c.Param },
        _ => value,
    };

    /// <summary>Whether a value of a model is what the corpus says.</summary>
    public static void AssertIs(JsonElement expected, object? actual, string where)
    {
        switch (expected.ValueKind)
        {
            case JsonValueKind.Null:
                Assert.True(actual is null, $"{where}: expected nothing, found {actual}");
                break;
            case JsonValueKind.String:
                Assert.Equal((where, expected.GetString()), (where, Assert.IsType<string>(actual)));
                break;
            case JsonValueKind.True or JsonValueKind.False:
                Assert.Equal((where, expected.GetBoolean()), (where, Assert.IsType<bool>(actual)));
                break;
            case JsonValueKind.Number:
                Assert.Equal((where, expected.GetDouble()), (where, Convert.ToDouble(actual, CultureInfo.InvariantCulture)));
                break;
            default:
                IList list = Assert.IsAssignableFrom<IList>(actual);
                JsonElement[] items = [.. expected.EnumerateArray()];
                Assert.Equal((where, items.Length), (where, list.Count));
                for (int i = 0; i < items.Length; i++) AssertIs(items[i], Plain(list[i]), $"{where}.{i}");
                break;
        }
    }
}

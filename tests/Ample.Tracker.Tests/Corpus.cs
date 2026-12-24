using System.Text.Json;
using Ample.Testing;

namespace Ample.Tracker.Tests;

/// <summary>The shared corpus of spec-tests/tracker, that the C# engine and its JavaScript twin both read.</summary>
internal static class Corpus
{
    /// <summary>The folder of the corpus.</summary>
    public static string Folder { get; } = Path.Combine(RepoRoot.Folder, "spec-tests", "tracker");

    /// <summary>A JSON file of the corpus.</summary>
    public static JsonElement Json(string file) => JsonDocument.Parse(File.ReadAllText(Path.Combine(Folder, file))).RootElement;

    /// <summary>A text file of the corpus.</summary>
    public static string Text(string file) => File.ReadAllText(Path.Combine(Folder, file)).ReplaceLineEndings("\n");

    /// <summary>The bytes of a file of the corpus.</summary>
    public static byte[] Bytes(string file) => File.ReadAllBytes(Path.Combine(Folder, file));

    /// <summary>The whole numbers of a list.</summary>
    public static int[] Ints(this JsonElement list) => [.. list.EnumerateArray().Select(x => x.GetInt32())];

    /// <summary>A whole number by its name.</summary>
    public static int Int(this JsonElement of, string name) => of.GetProperty(name).GetInt32();

    /// <summary>A text by its name.</summary>
    public static string Str(this JsonElement of, string name) => of.GetProperty(name).GetString()!;

    /// <summary>The parts of a list by its name.</summary>
    public static JsonElement.ArrayEnumerator List(this JsonElement of, string name) => of.GetProperty(name).EnumerateArray();
}

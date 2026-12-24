using System.Text.Encodings.Web;
using System.Text.Json;

namespace Ample.Tracker.Tests;

/// <summary>The hashes of the sound of every song of the corpus: C# and JavaScript, x64 and arm64 make the same bits. The file is made once
/// with AMPLE_TRACKER_RECORD=1, and again only when a change of the sound is meant.</summary>
public class HashTests
{
    private const string File = "hashes.json";
    private static readonly JsonSerializerOptions Lines = new() { WriteIndented = true, IndentSize = 1, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The whole song at 44,100, a second at two other rates, and at most three seconds of every case.</summary>
    private static SortedDictionary<string, string> Made()
    {
        SortedDictionary<string, string> all = new(StringComparer.Ordinal);
        foreach (string name in Songs.Names)
        {
            all[$"song {name} 44100"] = Songs.Hash(Songs.Whole(Songs.Plan(name)));
            foreach (int rate in new[] { 22050, 48000 }) all[$"song {name} {rate}"] = Songs.Hash(Songs.Next(new TrackerPlayer(Songs.Plan(name, Songs.Options(rate))), rate));
        }

        foreach (string name in CaseFiles.Names)
        {
            JsonElement one = CaseFiles.Read(name);
            TrackerPlan plan = Songs.Plan(CaseFiles.Module(one, name), CaseFiles.Options(one));
            all[$"case {name}"] = Songs.Hash(Songs.Next(new TrackerPlayer(plan), Math.Min(plan.LengthFrames, 3 * 44100)));
        }

        return all;
    }

    [Fact]
    [Trait("Matrix", "KQ-06")]
    [Trait("Speed", "Slow")]
    public void Every_song_gives_the_recorded_bits()
    {
        SortedDictionary<string, string> made = Made();
        string path = Path.Combine(Corpus.Folder, File);
        if (Environment.GetEnvironmentVariable("AMPLE_TRACKER_RECORD") == "1")
        {
            System.IO.File.WriteAllText(path, JsonSerializer.Serialize(made, Lines) + "\n");
        }

        Assert.True(System.IO.File.Exists(path), "spec-tests/tracker/hashes.json is not there: run this test once with AMPLE_TRACKER_RECORD=1");
        JsonElement known = Corpus.Json(File);
        List<string> wrong = [.. made.Where(m => !known.TryGetProperty(m.Key, out JsonElement hash) || hash.GetString() != m.Value).Select(m => m.Key)];
        wrong.AddRange(known.EnumerateObject().Where(k => !made.ContainsKey(k.Name)).Select(k => k.Name));
        Assert.True(wrong.Count == 0, $"{wrong.Count} songs sound different: {string.Join(", ", wrong.Take(20))}");
    }
}

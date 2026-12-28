using System.Globalization;
#pragma warning disable IDE0005 // the Studio tests have no implicit System.IO
using System.IO;
#pragma warning restore IDE0005
using System.IO.Compression;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Testing;

/// <summary>The tracker texts of the product tests (spec-tests/tracker-block/fixtures, TEST-MATRIX-product.md section 1), and projects with them.</summary>
internal static class TrackerSongs
{
    /// <summary>The frames of a row at speed 6, tempo 125 and 44,100 Hz.</summary>
    internal const int Row = 5_292;

    /// <summary>The frames of a 4/4 bar at 125 bpm: 16 rows.</summary>
    internal const int Bar = 16 * Row;

    /// <summary>The clock of a song in 4/4 at 125 bpm.</summary>
    internal static readonly BlockClock Clock = ClockOf(125_000, 4);

    internal static string Folder => Path.Combine(RepoRoot.Folder, "spec-tests", "tracker-block", "fixtures");

    internal static string Text(string name) => File.ReadAllText(Path.Combine(Folder, name + ".ampletracker")).ReplaceLineEndings("\n");

    internal static BlockClock ClockOf(long tempoMilli, double beats, int rate = 44_100) =>
        new(rate, (int)(rate * beats * 60_000 / tempoMilli), beats, tempoMilli, AmpleVersions.Current);

    /// <summary>A fixture, loaded from the folder of the fixtures.</summary>
    internal static TrackerLoaded Load(string name)
    {
        TrackerLoadResult result = TrackerFiles.TryLoadFile(BuildFiles.Of(Folder, null), name + ".ampletracker", null, TrackerLimits.Default, CancellationToken.None);
        return result.Loaded ?? throw new InvalidOperationException($"{name}: {result.Message}");
    }

    /// <summary>A block with these parameters, as the parser gives it.</summary>
    internal static BlockNode Block(params (string Name, string Value)[] parameters)
    {
        BlockNode block = new() { Type = "tracker", Name = "t", RawName = "t", Class = "stable", CloseLine = 1 };
        block.Parameters.AddRange(parameters.Select(p => new Parameter(p.Name, p.Value, 0)));
        return block;
    }

    /// <summary>The settings of a block over a fixture.</summary>
    internal static TrackerSettingsResult Settings(TrackerLoaded loaded, BlockNode block, long frames = Bar, BlockClock? clock = null) =>
        TrackerSettings.Read(block, loaded, clock ?? Clock, frames, TrackerLimits.Default, CancellationToken.None);

    /// <summary>Copies the fixtures into a project, as trackers/&lt;name&gt;.ampletracker and trackers/samples.</summary>
    internal static void CopyTo(string projectRoot, params string[] names)
    {
        string trackers = Path.Combine(projectRoot, "trackers"), samples = Path.Combine(trackers, "samples");
        Directory.CreateDirectory(samples);
        foreach (string wav in Directory.GetFiles(Path.Combine(Folder, "samples"))) File.Copy(wav, Path.Combine(samples, Path.GetFileName(wav)), overwrite: true);
        foreach (string name in names) File.Copy(Path.Combine(Folder, name + ".ampletracker"), Path.Combine(trackers, name + ".ampletracker"), overwrite: true);
    }

    /// <summary>A song with one tracker block that plays a file of <see cref="CopyTo"/>.</summary>
    internal static string Song(string name, string lines = "", string place = "", int version = 4, string tempo = "125", string more = "") =>
        FormattableString.Invariant($"composition \"t\" {{ ample {version}  tempo {tempo}  master-seed 1 }}\n") +
        $"tracker t {place}{(place.Length > 0 ? " " : string.Empty)}{{\n  file trackers/{name}.ampletracker\n{lines}}}\n{more}";

    /// <summary>The text of a fixture as the body of a source, with its sample paths from the project.</summary>
    internal static string Inline(string name) =>
        "  source {\n" + string.Concat(Text(name).Replace("samples/", "trackers/samples/", StringComparison.Ordinal).TrimEnd('\n').Split('\n').Select(l => "    " + l + "\n")) + "  }\n";

    /// <summary>A text with two songs that play another note and lose the same in a MOD.</summary>
    internal const string TwoThatLoseTheSame = """
        tracker 1
        format it
        channel 1 pan 0
        sample 1 "tick" file "samples/tick.wav" rate 8287 volume 64
        pattern 0 rows 64 {
          0  1 C-5 01
        }
        pattern 1 rows 64 {
          0  1 E-5 01
        }
        sequence 1 { 0 }
        sequence 2 { 1 }
        """;

    /// <summary>The first module file of the core's corpus (spec-tests/tracker/files.json) that is what a test asks for.</summary>
    internal static byte[] ModuleFile(Func<TrackerSniff, bool> wanted) => ModuleFiles().First(b => TrackerFormats.Sniff(b) is { } sniff && wanted(sniff));

    /// <summary>Every module of the shared corpus.</summary>
    /// <returns>The files.</returns>
    internal static IReadOnlyList<byte[]> ModuleFiles()
    {
        using JsonDocument files = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "tracker", "files.json")));
        return [.. files.RootElement.GetProperty("files").EnumerateArray().Select(f => Unpack(f.GetProperty("bytes").GetString()!))];
    }

    // base64 of zlib data
    private static byte[] Unpack(string text)
    {
        using MemoryStream packed = new(Convert.FromBase64String(text)), plain = new();
        using ZLibStream zlib = new(packed, CompressionMode.Decompress);
        zlib.CopyTo(plain);
        return plain.ToArray();
    }

    /// <summary>The numbers whose bit is set, from 1.</summary>
    internal static int[] Numbers(ulong[] words) =>
        [.. Enumerable.Range(0, words.Length * 64).Where(i => ((words[i / 64] >> (i % 64)) & 1) != 0).Select(i => i + 1)];

    internal static string Show(Rational r) => string.Create(CultureInfo.InvariantCulture, $"{r.Numerator}/{r.Denominator}");
}

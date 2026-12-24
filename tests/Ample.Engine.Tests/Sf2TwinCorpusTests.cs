using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Instruments;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Core.Tests.Instruments;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The corpus of the browser twin of the SoundFont player (web/lib/sf2-twin-*.mjs, run by web/lib/test/sf2-twin.test.mjs): every case is rendered here by
/// the gm renderer of the build, and its notes, controllers and the SHA-256 of its 16-bit samples (audio, send, chorus) go into
/// spec-tests/sf2-twin/corpus.json; the fonts made in code and a subset made by <see cref="Sf2Subset"/> go next to it. The cases of the MuseScore General
/// pack are added only where the pack is installed (it is not in the repository); both runners skip them, loudly, where it is not.
/// AMPLE_SF2_TWIN_WRITE=1 writes the files; otherwise the test checks that they are current.
/// </summary>
public sealed class Sf2TwinCorpusTests : IDisposable
{
    private const int Rate = 44100;

    // a bar that is not a whole number of beats, so the rounding of every position is part of the fingerprint
    private const int Bar = (Rate * 2) + 7;

    private readonly string folder = Directory.CreateTempSubdirectory("ample-sf2-twin-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string Corpus()
    {
        string? dir = global::Ample.Testing.RepoRoot.FolderOrNull;
        return Path.Combine(dir ?? throw new DirectoryNotFoundException("spec-tests not found"), "spec-tests", "sf2-twin");
    }

    /// <summary>The fonts of the corpus: name and bytes (made in code, so they are the same on every machine).</summary>
    private static IReadOnlyList<(string Name, byte[] Bytes)> Fonts()
    {
        byte[] rich24 = Sf2Fixture.Build(
            [("tone", 512, (32u, 480u), 60), ("hit", 3000, (0u, 0u), 72)],
            [("lead", [
                new Sf2Fixture.Zone((Sf2Fixture.KeyRange, Sf2Fixture.Range(0, 63)), (8, 5200), (9, 180), (17, 250), (34, -6000), (38, -1500),
                    (Sf2Fixture.SampleModes, 3), (Sf2Fixture.SampleId, 0)),
                new Sf2Fixture.Zone((Sf2Fixture.KeyRange, Sf2Fixture.Range(64, 127)), (57, 2), (Sf2Fixture.SampleId, 1))])],
            [("Lead", 5, 0, [new Sf2Fixture.Zone((Sf2Fixture.Instrument, 0))])],
            sm24: true);
        return [("rich.sf2", Sf2Songs.Rich()), ("plain.sf2", Sf2Songs.Plain()), ("rich24.sf2", rich24)];
    }

    // BeatsPerBar, Ample and SamplesPerBar: the meter cases (#2554, MidiMeter); 0 samples per bar is the corpus bar
    private sealed record Case(
        string Name, string Font, string Parameters, string Notes, MidiPerformanceEvent[] Events, int Bars = 3, double BeatsPerBar = 4, int Ample = 0,
        int SamplesPerBar = 0);

    // notes in a 3/4 bar (beats 0 to 3) and ticks of a 7/8 bar of an odd ppq, which only fit the bar of the song's meter
    private static string ThreeFourNotes() => "{\"notes\":[" + string.Join(',', [
        "{\"bar\":1,\"pitch\":60,\"beat\":0,\"beats\":1,\"velocity\":100}",
        "{\"bar\":1,\"pitch\":64,\"beat\":2,\"beats\":0.5,\"velocity\":90}",
        "{\"bar\":2,\"pitch\":67,\"beat\":1.5,\"beats\":1,\"velocity\":110}",
    ]) + "]}";

    private static string SevenEightTicks() => "{\"notes\":[" + string.Join(',', [
        "{\"bar\":1,\"pitch\":60,\"tick\":0,\"ticks\":97,\"ppq\":97,\"velocity\":100}",
        "{\"bar\":1,\"pitch\":62,\"tick\":291,\"ticks\":48,\"ppq\":97,\"velocity\":100}",
        "{\"bar\":2,\"pitch\":64,\"tick\":145,\"ticks\":194,\"ppq\":97,\"velocity\":100}",
    ]) + "]}";

    private static string HighNotes() => "{\"notes\":[" + string.Join(',', [
        "{\"bar\":1,\"pitch\":100,\"beat\":0,\"beats\":1,\"velocity\":110}",
        "{\"bar\":1,\"pitch\":115,\"beat\":1,\"beats\":1,\"velocity\":90}",
        "{\"bar\":1,\"pitch\":30,\"beat\":2,\"beats\":1.5,\"velocity\":127}",
        "{\"bar\":2,\"pitch\":62,\"beat\":0,\"beats\":3,\"velocity\":64,\"pan\":-100}",
    ]) + "]}";

    private static string PackNotes(int low) => "{\"notes\":[" + string.Join(',', [
        $"{{\"bar\":1,\"pitch\":{low},\"beat\":0,\"beats\":2,\"velocity\":100}}",
        $"{{\"bar\":1,\"pitch\":{low + 7},\"beat\":0,\"beats\":2,\"velocity\":80}}",
        $"{{\"bar\":1,\"pitch\":{low + 16},\"beat\":0.5,\"beats\":1.5,\"velocity\":120}}",
        $"{{\"bar\":2,\"pitch\":{low + 24},\"beat\":0,\"beats\":1,\"velocity\":60}}",
        $"{{\"bar\":2,\"pitch\":{low + 36},\"beat\":1,\"beats\":2,\"velocity\":127}}",
        $"{{\"bar\":2,\"pitch\":{low + 12},\"beat\":2,\"beats\":0.25,\"velocity\":30,\"pan\":60}}",
    ]) + "]}";

    private static string Drums() => "{\"notes\":[" + string.Join(',', Enumerable.Range(0, 16).Select(i => FormattableString.Invariant(
        $"{{\"bar\":{1 + (i / 8)},\"pitch\":{(i % 4 == 0 ? 36 : i % 2 == 0 ? 38 : i % 3 == 0 ? 46 : 42)},\"beat\":{(i % 8) * 0.5:0.0},\"beats\":0.25,\"velocity\":{70 + (i * 3)}}}"))) + "]}";

    private static MidiPerformanceEvent Cc(int sample, int number, int value) => new(sample, SmfEventKind.ControlChange, 0, number, value);

    // the modulation wheel, a pitch-wheel range of 7 semitones (RPN 0), a bend, expression, pan and a channel pressure
    private static MidiPerformanceEvent[] Expressive() =>
    [
        Cc(0, 101, 0), Cc(0, 100, 0), Cc(0, 6, 7), Cc(Bar / 5, 1, 127), Cc(Bar / 2, 11, 60), new(Bar - 3000, SmfEventKind.PitchBend, 0, 0, 100),
        new(Bar + 2000, SmfEventKind.PitchBend, 0, 0, 64), Cc(Bar + 4000, 10, 100), new(Bar + 8000, SmfEventKind.ChannelPressure, 0, 90, 0), Cc(Bar + 20000, 1, 0),
        Cc((Bar * 3 / 2) + 9, 93, 110), Cc(Bar * 2, 64, 127), Cc((Bar * 2) + 30000, 64, 0),
    ];

    private static IEnumerable<Case> Cases(bool withPack)
    {
        string notes = Sf2VoiceTests.Notes();
        MidiPerformanceEvent[] controls = Sf2VoiceTests.Controls();
        yield return new("rich", "rich.sf2", "program 5", notes, []);
        yield return new("rich-controls", "rich.sf2", "program 5", notes, controls);
        yield return new("rich-raw-gain", "rich.sf2", "program 5|level raw|gain 6", notes, controls);
        yield return new("rich-limiter-off", "rich.sf2", "program 0|limiter off|gain -3.5", notes, controls);
        yield return new("rich-high-notes", "rich.sf2", "program 5", HighNotes(), [], 2);
        yield return new("rich-expressive", "rich.sf2", "program 5", notes, Expressive());
        yield return new("plain", "plain.sf2", "program 5", notes, []);
        yield return new("rich-fallback-preset", "rich.sf2", "program 77|bank 3", notes, controls);
        yield return new("rich24", "rich24.sf2", "program 5", notes, controls);
        yield return new("rich24-high", "rich24.sf2", "program 5|gain -12", HighNotes(), Expressive(), 2);
        yield return new("rich-subset", "rich-subset.sf2", "program 5", notes, controls);
        yield return new("piano", "piano.sf2", "program 0", PackNotes(45), []);
        yield return new("piano-controls", "piano.sf2", "program 0|gain -6", PackNotes(57), controls);
        yield return new("rich-3-4", "rich.sf2", "program 5", ThreeFourNotes(), [], 2, 3, 3, 66_157);
        yield return new("rich-3-4-ample-2", "rich.sf2", "program 5", ThreeFourNotes(), [], 2, 3, 2, 66_157);
        yield return new("rich-3-4-legacy-word", "rich.sf2", "program 5|meter ample-legacy-v0.2.2", ThreeFourNotes(), [], 2, 3, 3, 66_157);
        yield return new("rich-7-8-ticks", "rich.sf2", "program 5", SevenEightTicks(), [], 2, 3.5, 3, 77_183);
        if (!withPack) yield break;
        foreach ((int program, int low) in new[] { (0, 48), (24, 40), (48, 48), (56, 55), (73, 60), (81, 48) })
        {
            yield return new($"pack-{program}", "pack", $"program {program}", PackNotes(low), []);
            yield return new($"pack-{program}-expressive", "pack", $"program {program}", PackNotes(low), Expressive());
        }

        yield return new("pack-drums", "pack", "channel 9", Drums(), [], 2);
        yield return new("pack-drums-controls", "pack", "channel 9|gain -2", Drums(), controls, 2);
    }

    private static string? PackFont()
    {
        try { return SoundFontAsset.Resolve(Path.GetTempPath(), null, SoundFontAsset.GeneralMidi); }
        catch (AmpleException) { return null; }
    }

    private static string Kind(SmfEventKind kind) => kind switch
    {
        SmfEventKind.ControlChange => "cc",
        SmfEventKind.PitchBend => "bend",
        SmfEventKind.ChannelPressure => "pressure",
        _ => "poly",
    };

    // the SHA-256 of the 16-bit samples of a WAV (interleaved, little-endian) and its channels; "" for a send that is silence
    private static (string Sha256, int Channels, int Peak) Digest(byte[] wav)
    {
        bool stereo = ChannelAudio.IsStereo(wav);
        short[] interleaved;
        if (stereo)
        {
            (StereoBuffer both, _) = StereoWav.Decode(wav);
            interleaved = new short[both.Left.Length * 2];
            for (int i = 0; i < both.Left.Length; i++) { interleaved[2 * i] = both.Left[i]; interleaved[(2 * i) + 1] = both.Right[i]; }
        }
        else
        {
            interleaved = Wav.Decode(wav).Samples;
        }

        int peak = 0;
        byte[] bytes = new byte[interleaved.Length * 2];
        for (int i = 0; i < interleaved.Length; i++)
        {
            bytes[2 * i] = (byte)(interleaved[i] & 0xFF);
            bytes[(2 * i) + 1] = (byte)((interleaved[i] >> 8) & 0xFF);
            peak = Math.Max(peak, Math.Abs((int)interleaved[i]));
        }

        if (peak == 0 && !stereo) return (string.Empty, 1, 0);
        return (Convert.ToHexStringLower(SHA256.HashData(bytes)), stereo ? 2 : 1, peak);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_browser_twin_corpus_is_the_build()
    {
        string corpus = Corpus();
        bool write = Environment.GetEnvironmentVariable("AMPLE_SF2_TWIN_WRITE") == "1";
        string fonts = Path.Combine(corpus, "fonts");
        if (write) Directory.CreateDirectory(fonts);
        foreach ((string name, byte[] bytes) in Fonts())
        {
            File.WriteAllBytes(Path.Combine(folder, name), bytes);
            if (write) File.WriteAllBytes(Path.Combine(fonts, name), bytes);
            else Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(fonts, name)));
        }

        // the subset the server hands the browser (Sf2Subset): the same take as the whole font
        string subset = Path.Combine(folder, "rich-subset.sf2");
        Sf2Subset.Write(Path.Combine(folder, "rich.sf2"), [(0, 5)], subset, "a subset of rich.sf2 for the sf2 twin corpus");
        if (write) File.Copy(subset, Path.Combine(fonts, "rich-subset.sf2"), true);
        else Assert.Equal(File.ReadAllBytes(subset), File.ReadAllBytes(Path.Combine(fonts, "rich-subset.sf2")));
        string piano = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(corpus))!, "web", "remix", "assets", "piano-sf2", "piano.sf2");
        File.Copy(piano, Path.Combine(folder, "piano.sf2"));
        string? pack = PackFont();

        using MemoryStream stream = new();
        using (Utf8JsonWriter json = new(stream, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteString("about", "Made by tests/Ample.Engine.Tests/Sf2TwinCorpusTests.cs (AMPLE_SF2_TWIN_WRITE=1); read by web/lib/test/sf2-twin.test.mjs.");
            json.WriteNumber("rate", Rate);
            json.WriteNumber("samplesPerBar", Bar);
            json.WriteStartArray("cases");
            foreach (Case c in Cases(pack is not null))
            {
                string file = c.Font == "pack" ? SoundFontAsset.GeneralMidi : c.Font;
                BlockNode block = Sf2VoiceTests.Block("gm", "file " + file + "|" + c.Parameters);
                RenderRequest request = new RenderRequest(
                    block, EngineRig.Spec.Templates["gm"], Rate, c.SamplesPerBar > 0 ? c.SamplesPerBar : Bar, 1, c.Bars, new HashSet<int>(Enumerable.Range(1, c.Bars)),
                    new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(c.Notes) }, 7, folder) with
                { PerformanceEvents = c.Events, BeatsPerBar = c.BeatsPerBar, AmpleVersion = c.Ample > 0 ? c.Ample : AmpleVersions.Current };
                IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.First(r => r.BlockType == "gm").RenderAsync(request, CancellationToken.None);
                json.WriteStartObject();
                json.WriteString("name", c.Name);
                json.WriteString("font", c.Font);
                json.WriteString("pack", c.Font == "pack" ? "musescore-general" : string.Empty);
                json.WriteStartObject("params");
                foreach (Parameter p in block.Parameters) json.WriteString(p.Name, p.Value);
                json.WriteEndObject();
                json.WriteNumber("bars", c.Bars);
                if (c.SamplesPerBar > 0)
                {
                    json.WriteNumber("samplesPerBar", c.SamplesPerBar);
                    json.WriteNumber("beatsPerBar", c.BeatsPerBar);
                    json.WriteNumber("ample", c.Ample);
                }
                json.WritePropertyName("input");
                using (JsonDocument parsed = JsonDocument.Parse(c.Notes)) parsed.RootElement.WriteTo(json);
                json.WriteStartArray("events");
                foreach (MidiPerformanceEvent e in c.Events)
                {
                    json.WriteStartObject();
                    json.WriteNumber("sample", e.Sample);
                    json.WriteString("kind", Kind(e.Kind));
                    json.WriteNumber("channel", e.Channel);
                    json.WriteNumber("data1", e.Data1);
                    json.WriteNumber("data2", e.Data2);
                    json.WriteEndObject();
                }

                json.WriteEndArray();
                foreach (string role in new[] { "audio", "send", "chorus" })
                {
                    (string sha, int channels, int peak) = Digest(outputs.Single(o => o.Role == role).Data);
                    json.WriteStartObject(role);
                    json.WriteString("sha256", sha);
                    json.WriteNumber("channels", channels);
                    json.WriteNumber("peak", peak);
                    json.WriteEndObject();
                }

                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        string made = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        string path = Path.Combine(corpus, "corpus.json");
        if (write)
        {
            File.WriteAllText(path, made);
            return;
        }

        string kept = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
        if (pack is null)
        {
            // without the pack the cases of the pack are not made here: compare the others only
            using JsonDocument keptDoc = JsonDocument.Parse(kept), madeDoc = JsonDocument.Parse(made);
            List<string> keptCases = [.. keptDoc.RootElement.GetProperty("cases").EnumerateArray().Where(c => c.GetProperty("pack").GetString() is { Length: 0 }).Select(c => c.GetRawText())];
            List<string> madeCases = [.. madeDoc.RootElement.GetProperty("cases").EnumerateArray().Select(c => c.GetRawText())];
            Assert.Equal(keptCases, madeCases);
            return;
        }

        Assert.Equal(kept, made);
    }
}

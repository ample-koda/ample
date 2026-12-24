using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Midi;
using Ample.Core.Tests.Instruments;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The SoundFont players (gm, midi, midi-render; W19): Build and the streaming twin share one voice stepper (<c>Sf2Voice</c>), and the renderers must give the
/// very bytes they gave before the split. The digests (audio, send and chorus) were taken with the old renderers (2026-11-26) before the refactor.
/// The rows that play the General MIDI pack have digests of the small pack (<see cref="MiniGmPack"/>) since 2026-12-24.
/// </summary>
public sealed class Sf2VoiceTests : IDisposable
{
    private const int Rate = 44100;

    // a bar that is not a whole number of beats (Rate * 2 + 7), so the rounding of every position is part of the fingerprint
    private const int Bar = (Rate * 2) + 7;

    private readonly string folder = Directory.CreateTempSubdirectory("ample-sf2-voice-").FullName;

    public Sf2VoiceTests()
    {
        MiniGmPack.Install(folder);
        File.WriteAllBytes(Path.Combine(folder, "rich.sf2"), Sf2Songs.Rich());
        File.WriteAllBytes(Path.Combine(folder, "plain.sf2"), Sf2Songs.Plain());
        File.WriteAllBytes(Path.Combine(folder, "song.mid"), SmfWriter.Write(Sf2Songs.Song(), SmfLimits.Standard));
    }

    public void Dispose()
    {
        MiniGmPack.Remove(folder);
        try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Notes over three bars: chords that overlap and clip, a note tied over a bar line, a slide, a portamento, notes with their own pan, cut, fine and release, two hits that choke each
    /// other (exclusive class), and loud ones.
    /// </summary>
    internal static string Notes() => "{\"notes\":[" + string.Join(',', [
        "{\"bar\":1,\"pitch\":48,\"beat\":0,\"beats\":2,\"velocity\":120}",
        "{\"bar\":1,\"pitch\":55,\"beat\":0,\"beats\":2,\"velocity\":110}",
        "{\"bar\":1,\"pitch\":60,\"beat\":0.5,\"beats\":1,\"velocity\":127,\"pan\":40}",
        "{\"bar\":1,\"pitch\":43,\"beat\":1,\"beats\":1,\"velocity\":90,\"cut\":40,\"fine\":-30}",
        "{\"bar\":1,\"pitch\":50,\"beat\":1,\"beats\":1,\"velocity\":100,\"slide\":true}",
        "{\"bar\":1,\"pitch\":45,\"beat\":1.5,\"beats\":0.5,\"velocity\":100,\"channel\":0}",
        "{\"bar\":2,\"pitch\":45,\"beat\":0,\"beats\":0.75,\"velocity\":100,\"tie\":true,\"channel\":0}",
        "{\"bar\":2,\"pitch\":72,\"beat\":0,\"beats\":1,\"velocity\":100}",
        "{\"bar\":2,\"pitch\":76,\"beat\":0.5,\"beats\":1,\"velocity\":80}",
        "{\"bar\":2,\"pitch\":77,\"beat\":0.0625,\"beats\":0.5,\"velocity\":90}",
        "{\"bar\":2,\"pitch\":52,\"beat\":1,\"beats\":0.5,\"velocity\":70,\"rel\":300}",
        "{\"bar\":2,\"pitch\":57,\"beat\":1.25,\"beats\":0.5,\"velocity\":96,\"port\":60}",
        "{\"bar\":3,\"pitch\":40,\"beat\":0,\"beats\":2,\"velocity\":127,\"pan\":-70}",
        "{\"bar\":3,\"pitch\":47,\"beat\":0,\"beats\":2,\"velocity\":127}",
        "{\"bar\":3,\"pitch\":52,\"beat\":0,\"beats\":2,\"velocity\":127}",
    ]) + "]}";

    /// <summary>Controllers on channel 0: volume, expression, the sustain pedal, the modulation wheel, brightness, the pitch wheel, sostenuto, the soft pedal, pan, reverb, a reset.</summary>
    internal static MidiPerformanceEvent[] Controls() =>
    [
        Cc(Bar / 8, 7, 90), Cc(Bar / 4, 11, 70), Cc(Bar / 3, 64, 127), Cc(Bar / 2, 1, 100), Cc((Bar / 2) + 11, 74, 30),
        new(Bar - 400, SmfEventKind.PitchBend, 0, 0, 80), Cc(Bar + 100, 64, 0), Cc(Bar + 900, 66, 127), Cc(Bar + 5000, 67, 127), Cc(Bar + 9000, 10, 20),
        Cc((Bar * 3 / 2) + 3, 91, 100), Cc((Bar * 3 / 2) + 50, 66, 0), Cc(Bar * 2, 121, 0), Cc((Bar * 2) + 4410, 67, 0),
    ];

    private static MidiPerformanceEvent Cc(int sample, int number, int value) => new(sample, SmfEventKind.ControlChange, 0, number, value);

    [Theory]
    [InlineData("rich.sf2", "", false, "707b14bf65a9c780")]
    [InlineData("rich.sf2", "level raw|gain 6", false, "9ca56650c99204cf")]
    [InlineData("rich.sf2", "", true, "4a179dced2804b10")]
    [InlineData("rich.sf2", "limiter off|gain -3", true, "c66d33f22e6c8d9e")]
    [InlineData("plain.sf2", "", false, "99a9a8abc718cef5")]
    [InlineData("plain.sf2", "level raw|gain 12", true, "93d738588f186885")]
    public async Task A_gm_block_renders_the_same_bytes_as_before_the_shared_voice(string font, string parameters, bool controls, string expected)
    {
        RenderRequest request = Request("gm", "program 5|file " + font + "|" + parameters, Notes(), null) with { PerformanceEvents = controls ? Controls() : null };
        Assert.Equal(expected, await Digest(request));
    }

    [Theory]
    [InlineData("midi", "file song.mid", "c4a8b5e535918be6")]
    [InlineData("midi-render", "gain 4", "1997fbe61c8c1d75")]
    [InlineData("midi-render", "program 5|limiter off|file rich.sf2", "409e8098fa330883")]
    // channels mono: the bytes of before the parts could be stereo
    [InlineData("midi", "file song.mid|channels mono", "878633b89c809703")]
    [InlineData("midi-render", "gain 4|channels mono", "d794ae4258f06f1a")]
    [InlineData("midi-render", "program 5|limiter off|file rich.sf2|channels mono", "878633b89c809703")]
    public async Task A_midi_player_renders_the_same_bytes_as_before_the_shared_voice(string type, string parameters, string expected)
    {
        byte[]? sequence = type == "midi-render" ? SmfWriter.Write(Sf2Songs.Song(), SmfLimits.Standard) : null;
        Assert.Equal(expected, await Digest(Request(type, parameters, null, sequence)));
    }

    [Fact]
    public async Task A_midi_render_without_a_file_plays_the_small_pack_of_the_tests_and_not_a_pack_of_the_machine() =>
        Assert.Equal(await Digest(MidiRender("gain 4|file rich.sf2")), await Digest(MidiRender("gain 4")));

    /// <summary>The digests of the real General MIDI pack, which the rows above had until 2026-12-24: only a machine that has the pack can check them.</summary>
    [PackFact("licensed/musescore-general/MuseScore_General.sf2")]
    public async Task The_real_pack_renders_the_same_bytes_as_before_the_shared_voice()
    {
        MiniGmPack.Remove(folder);   // the library of the machine comes before the folder of the project
        Assert.Equal("d364b8a95884774f", await Digest(Request("midi", "file song.mid", null)));
        Assert.Equal("29e3a67548936a1a", await Digest(Request("midi", "file song.mid|channels mono", null)));
        Assert.Equal("4e0ab73db1ad4483", await Digest(MidiRender("gain 4")));
        Assert.Equal("cb0ea9df993499e4", await Digest(MidiRender("gain 4|channels mono")));
    }

    private RenderRequest MidiRender(string parameters) => Request("midi-render", parameters, null, SmfWriter.Write(Sf2Songs.Song(), SmfLimits.Standard));

    [Fact]
    public async Task A_midi_render_of_notes_renders_the_same_bytes_as_before_the_shared_voice() =>
        Assert.Equal("fcc271c473586e36", await Digest(Request("midi-render", "file rich.sf2|program 5", Notes(), null)));

    internal static BlockNode Block(string type, string parameters)
    {
        BlockNode block = new() { Type = type, Name = "voice" };
        foreach (string pair in parameters.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            int space = pair.IndexOf(' ', StringComparison.Ordinal);
            block.Parameters.Add(new Parameter(pair[..space], pair[(space + 1)..], 0));
        }

        return block;
    }

    private RenderRequest Request(string type, string parameters, string? notes, byte[]? sequence = null)
    {
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal);
        if (notes is not null) inputs["notes"] = Encoding.UTF8.GetBytes(notes);
        if (sequence is not null) inputs["sequence"] = sequence;
        return new RenderRequest(Block(type, parameters), EngineRig.Spec.Templates[type], Rate, Bar, 1, 3, new HashSet<int> { 1, 2, 3 }, inputs, 7, folder);
    }

    private static async Task<string> Digest(RenderRequest request)
    {
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == request.Block.Type);
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        using System.Security.Cryptography.IncrementalHash hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (RenderOutput output in outputs.Where(o => o.Role is "audio" or "send" or "chorus").OrderBy(o => o.Role, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(output.Role));
            hash.AppendData(output.Data);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset())[..16];
    }
}

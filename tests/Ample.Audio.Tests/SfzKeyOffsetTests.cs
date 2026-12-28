using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Engine.Sfz;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>The <c>note_offset</c> and <c>octave_offset</c> of a <c>&lt;control&gt;</c>: the table that web/lib/test/sfz-keys.test.mjs reads too.</summary>
[Trait("Category", "Sampler")]
public sealed class SfzKeyOffsetTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("ample-sfz-keys-").FullName;

    public SfzKeyOffsetTests() => File.WriteAllBytes(Path.Combine(dir, "a.wav"), Wav.Encode([100, 100], 44100));

    public void Dispose()
    {
        try
        {
            Directory.Delete(dir, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    private static JsonElement[] Table()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "sfz-paths", "key-offsets.json")));
        return [.. doc.RootElement.GetProperty("cases").EnumerateArray().Select(c => c.Clone())];
    }

    public static TheoryData<string> Names() => [.. Table().Select(c => c.GetProperty("name").GetString()!)];

    private SfzReader.Result Read(string sfz, bool drums, SfzKeyReading keys)
    {
        string map = Path.Combine(dir, "k.sfz");
        File.WriteAllText(map, sfz);
        return SfzReader.Read(map, 44100, 0, drums, dir, projectJail: true, keys: keys);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void The_keys_of_every_reading_are_those_of_the_table(string name)
    {
        JsonElement c = Table().Single(x => x.GetProperty("name").GetString() == name);
        string sfz = c.GetProperty("sfz").GetString()!;
        if (c.TryGetProperty("files", out JsonElement files)) foreach (JsonProperty file in files.EnumerateObject()) File.WriteAllText(Path.Combine(dir, file.Name), file.Value.GetString());
        // two times: what is kept of one reading is not given to another
        foreach (SfzKeyReading reading in new[] { SfzKeyReading.Control, SfzKeyReading.LinuxSampler, SfzKeyReading.Written, SfzKeyReading.Control, SfzKeyReading.LinuxSampler })
        {
            string kind = reading == SfzKeyReading.Written ? "written" : reading == SfzKeyReading.LinuxSampler && c.TryGetProperty("linuxsampler", out _) ? "linuxsampler" : "moved";
            int[][] keys = [.. c.GetProperty(kind).EnumerateArray().Select(k => k.EnumerateArray().Select(n => n.GetInt32()).ToArray())];
            Assert.Equal(keys, Read(sfz, false, reading).Instrument.Regions.Select(r => new[] { r.KeyLo, r.KeyHi, r.Root }));
            string[] voices = [.. c.GetProperty(kind + "Voices").EnumerateArray().Select(v => v.GetString()!)];
            Assert.Equal(voices, Read(sfz, true, reading).Instrument.Regions.Select(r => r.Name));
        }
    }

    [Theory]
    [InlineData("note_offset=12 octave_offset=-1", null)]
    [InlineData("note_offset=1.5", "'note_offset' in <control> is not a whole number")]
    [InlineData("octave_offset=99999999999999999999", "'octave_offset' in <control> is not a whole number")]
    [InlineData("note_offset=60", "moves the keys of 1 <region>(s) outside 0-127")]
    public void What_moves_is_no_warning_and_what_cannot_move_is_one(string control, string? said)
    {
        foreach (bool drums in new[] { false, true })
        {
            SfzReader.Result read = Read($"<control> {control} <region> sample=a.wav key=36 <region> sample=a.wav key=80", drums, SfzKeyReading.Control);
            string[] warned = [.. read.Warnings.Where(w => w.Contains("offset", StringComparison.Ordinal))];
            Assert.Equal(warned, read.ControlWarnings);   // the sampler 2.0 says only these
            if (said is null) Assert.Empty(warned);
            else Assert.Contains(said, Assert.Single(warned), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_file_with_every_key_off_the_keyboard_is_refused_and_its_files_are_still_known()
    {
        foreach (bool drums in new[] { false, true })
        {
            AmpleException ex = Assert.Throws<AmpleException>(() => Read("<control> octave_offset=10 <region> sample=a.wav key=60", drums, SfzKeyReading.Control));
            Assert.Equal("AMP5395", ex.DiagnosticCode);
            Assert.Equal(["a.wav", "k.sfz"], SfzReader.UsedFiles(Path.Combine(dir, "k.sfz"), dir, drums, projectJail: true).Select(f => f.RelativePath));
        }
    }
}

using System.Globalization;
using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Instruments;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Core.Tests.Instruments;

namespace Ample.Core.Tests;

/// <summary>SA-14: a broken file is refused by its reader in the reader's own words, never with a stray exception, an endless loop or all the memory.</summary>
public sealed class BrokenFilesTests
{
    private static readonly short[] Sound = [.. Enumerable.Range(0, 600).Select(i => (short)(i * 20))];

    private static readonly float[] FloatSound = [.. Sound.Select(s => s / 32768f)];

    [Fact]
    public async Task A_broken_wav_is_a_result_or_not_a_wav_file()
    {
        byte[] mono = Wav.Encode(Sound, 8000), stereo = StereoWav.Encode(new StereoBuffer(Sound, Sound), 8000);
        await BrokenFiles.ReadAll(BrokenFiles.Of(mono, 0, 60).Concat(BrokenFiles.Of(stereo, 0, 60)), f => Wav.Decode(f), typeof(InvalidDataException));
        await BrokenFiles.ReadAll(
            BrokenFiles.Of(mono, 0, 60).Concat(BrokenFiles.Of(stereo, 0, 60)),
            f =>
            {
                SampleSet.NativeRateOf(f);
                SampleSet.ReadWav(f, 44100);
                FloatWavReader.Read(f);
            },
            typeof(InvalidDataException));
        await BrokenFiles.ReadAll(BrokenFiles.Of(stereo, 0, 60), f => StereoWav.Decode(f), typeof(InvalidDataException));
        await BrokenFiles.ReadAll(
            BrokenFiles.Of(FloatTake.Encode(FloatSound, FloatSound, 8000), 0, 60).Concat(BrokenFiles.Of(FloatTake.Encode(FloatSound, null, 8000), 0, 60)),
            f => FloatTake.Decode(f), typeof(InvalidDataException));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    [InlineData(10_737_367)]
    [InlineData(1_431_655_766)]
    public void A_loudness_at_a_senseless_sample_rate_is_no_loudness(int rate)
    {
        Assert.Null(Loudness.IntegratedLufs(Sound, rate, SampleMath.Legacy));
        Assert.Null(Loudness.IntegratedLufs(FloatSound, rate, SampleMath.Legacy));
        Assert.Null(Loudness.ShortTermMaxLufs([Sound], rate));
    }

    [Fact]
    public async Task A_broken_soundfont_is_refused_or_gives_its_zones()
    {
        byte[] font = Sf2Fixture.Tiny();
        int tables = Encoding.ASCII.GetString(font).IndexOf("pdta", StringComparison.Ordinal);
        await BrokenFiles.ReadAll(
            BrokenFiles.Of(font, 0, 90).Concat(BrokenFiles.Of(font, tables, font.Length)),
            f =>
            {
                Sf2Bank bank = Sf2Reader.Read(f);
                foreach (Sf2Preset p in bank.Presets) Sf2Program.Resolve(bank, p.Bank, p.Program);
            },
            typeof(Sf2FormatException));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_subset_of_a_broken_soundfont_is_refused_or_made()
    {
        string folder = Directory.CreateTempSubdirectory("ample-broken-sf2-").FullName;
        try
        {
            string from = Path.Combine(folder, "from.sf2"), to = Path.Combine(folder, "to.sf2");
            byte[] font = Sf2Fixture.Tiny();
            int tables = Encoding.ASCII.GetString(font).IndexOf("pdta", StringComparison.Ordinal);
            await BrokenFiles.ReadAll(
                BrokenFiles.Of(font, 0, 90).Concat(BrokenFiles.Of(font, tables, font.Length)),
                f =>
                {
                    File.WriteAllBytes(from, f);
                    Sf2Subset.Write(from, [(0, 5)], to, "test");
                },
                typeof(AmpleException));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static string Score(string notes, string measures = "") =>
        "<score-partwise><part-list><score-part id=\"P1\"><part-name>Lead</part-name></score-part></part-list><part id=\"P1\"><measure number=\"1\">"
        + "<attributes><divisions>1</divisions></attributes>" + notes + "</measure>" + measures + "</part></score-partwise>";

    private static string Note(string duration = "1", string step = "C", string octave = "4", string alter = "0") =>
        $"<note><pitch><step>{step}</step><alter>{alter}</alter><octave>{octave}</octave></pitch><duration>{duration}</duration></note>";

    [Theory]
    [InlineData("1e300", "C", "4", "0")]
    [InlineData("2000000000", "C", "4", "0")]
    [InlineData("NaN", "C", "4", "0")]
    [InlineData("1", "H", "4", "0")]
    [InlineData("1", "", "4", "0")]
    [InlineData("1", "C", "99999999999999999999", "0")]
    [InlineData("1", "C", "four", "0")]
    [InlineData("1", "C", "4", "1e300")]
    public async Task A_note_that_cannot_be_is_a_score_that_cannot_be_read(string duration, string step, string octave, string alter)
    {
        Task<FormatException> read = Task.Run(() => Assert.Throws<FormatException>(() => ScoreImport.FromMusicXml(Score(Note(duration, step, octave, alter)), "x", 4)));
        Assert.NotEmpty((await read.WaitAsync(TimeSpan.FromSeconds(20))).Message);
    }

    [Theory]
    [InlineData("<backup></backup>")]
    [InlineData("<forward><duration>99999999999999999999999</duration></forward>")]
    [InlineData("<forward><duration>far</duration></forward>")]
    [InlineData("<note><pitch><octave>4</octave></pitch><duration>1</duration></note>")]
    [InlineData("<attributes><divisions>1e-300</divisions></attributes>")]
    public async Task A_step_in_time_that_cannot_be_is_a_score_that_cannot_be_read(string piece)
    {
        Task read = Task.Run(() => Assert.Throws<FormatException>(() => ScoreImport.FromMusicXml(Score(piece + Note()), "x", 4)));
        await read.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_score_with_more_bars_or_notes_than_any_music_has_is_refused_before_it_is_built()
    {
        string many = string.Concat(Enumerable.Repeat("<measure/>", ScoreImport.MaxBars));
        Assert.Contains("bars", Assert.Throws<FormatException>(() => ScoreImport.FromMusicXml(Score(Note(), many + "<measure>" + Note() + "</measure>"), "x", 4)).Message, StringComparison.Ordinal);

        // a repeat plays what is written again, so the notes are counted as they are played
        string chord = Note() + string.Concat(Enumerable.Repeat(Note().Replace("<note>", "<note><chord/>", StringComparison.Ordinal), ScoreImport.MaxNotes / 8));
        string back = "<barline><repeat direction=\"backward\"/></barline>";
        string score = Score(chord + back, string.Concat(Enumerable.Repeat("<measure>" + back + "</measure>", 16)));
        Assert.Contains("notes", Assert.Throws<FormatException>(() => ScoreImport.FromMusicXml(score, "x", 4)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_midi_file_whose_notes_lie_years_apart_is_refused_before_it_is_built()
    {
        // one quarter has 1 tick; each wait is the longest a MIDI file can say
        List<byte> track = [];
        for (int i = 0; i < 20; i++) track.AddRange([0xFF, 0xFF, 0xFF, 0x7F, 0x90, 60, 100, 0xFF, 0xFF, 0xFF, 0x7F, 0x80, 60, 0]);
        track.AddRange([0, 0xFF, 0x2F, 0]);
        byte[] length = [(byte)(track.Count >> 24), (byte)(track.Count >> 16), (byte)(track.Count >> 8), (byte)track.Count];
        byte[] file = [.. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 0, 1, .. "MTrk"u8, .. length, .. track];
        Task<FormatException> read = Task.Run(() => Assert.Throws<FormatException>(() => ScoreImport.FromMidi(file, "x", 4)));
        FormatException refused = await read.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Contains(ScoreImport.MaxBars.ToString(CultureInfo.InvariantCulture), refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_broken_midi_file_is_a_score_or_refused()
    {
        byte[] file =
        [
            .. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 1, 0xE0, .. "MTrk"u8, 0, 0, 0, 42, 0, 0xFF, 0x58, 4, 3, 2, 24, 8, 0, 0xFF, 0x51, 3, 7, 0xA1, 0x20, 0, 0xC0, 5,
            0, 0x90, 60, 100, 0x83, 0x60, 0x80, 60, 0, 0, 0xB0, 7, 90, 0, 0xFF, 0x51, 3, 6, 0, 0, 0, 0xFF, 0x2F, 0,
        ];
        Assert.Equal(1, ScoreImport.FromMidi(file, "x", 4).Notes);
        await BrokenFiles.ReadAll(BrokenFiles.Of(file, 0, file.Length), f => ScoreImport.FromMidi(f, "x", 4), typeof(FormatException), typeof(SmfFormatException));
    }

    [Fact]
    public void A_long_ordinary_score_still_comes_in_whole()
    {
        string bars = string.Concat(Enumerable.Range(0, 1999).Select(i => "<measure>" + Note("1", "CDEFGAB"[i % 7].ToString()) + Note() + Note() + Note() + "</measure>"));
        ScoreImportResult score = ScoreImport.FromMusicXml(Score(Note(), bars), "long", 4);
        Assert.Equal(2000, score.Bars);
        Assert.Equal((1999 * 4) + 1, score.Notes);
    }
}

using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>Live notes on a streaming instrument (W16): a note sounds from the next buffer, a let-go note dies out, more than the polyphony takes the oldest place.</summary>
public sealed class LiveNotesTests
{
    private static readonly SpecData Spec = LoadSpec();

    // the General MIDI notes of the test kit's voices (kick, snare, hat, open hat)
    private static readonly int[] Kit = [36, 38, 42, 46];

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static IStreamingInstrument Synth()
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal) { ["wave"] = "saw", ["attack"] = "1", ["release"] = "20" };
        StreamTiming timing = new(1, 96000, 48000, 48000);
        return StreamingInstruments.Create("synth", n => values.GetValueOrDefault(n, string.Empty), null, timing, 4)!;
    }

    // W18, W20, W21: the instruments that add hits, made from a block with no notes (the take is silent) in a project with a sample file of a long tone
    private static IStreamingInstrument Instrument(string type, string project)
    {
        // W21: the sample-set player (a kit, keys with a release sample, an SFZ set with a pitch LFO, the guitar on a stereo set)
        (string kind, string? set) = type switch
        {
            "kit" => ("drums", "samples/kit"),
            "keys" => ("piano", "samples/keys"),
            "low" => ("bass", "samples/keys"),
            "moving" => ("piano", "samples/moving.sfz"),
            "strum" => ("guitar", "samples/keyst"),
            _ => (type, null),
        };
        if (set is not null) SampleSetFiles.WriteInto(project);
        type = kind;
        BlockNode block = new() { Type = type, Name = "voice" };
        if (set is not null) block.Parameters.Add(new Parameter(type == "drums" ? "kit" : "set", set, 0));
        if (type == "drums") block.Parameters.Add(new Parameter("pattern", "\"kick:........\"", 0));
        if (type == "sampler")
        {
            short[] tone = [.. Enumerable.Range(0, 48000 * 3).Select(i => (short)((i * 53 % 6000) - 3000))];
            File.WriteAllBytes(Path.Combine(project, "tone.wav"), Wav.Encode(tone, 48000));
            block.Parameters.Add(new Parameter("file", "tone.wav", 0));
            block.Parameters.Add(new Parameter("mode", "hold", 0));
        }

        if (type == "gm")
        {
            // W19: a SoundFont player (the stereo test font: a looped tone below key 64, a one-shot hit above)
            File.WriteAllBytes(Path.Combine(project, "font.sf2"), Ample.Core.Tests.Instruments.Sf2Songs.Rich());
            block.Parameters.Add(new Parameter("file", "font.sf2", 0));
            block.Parameters.Add(new Parameter("program", "5", 0));
        }

        return StreamingInstruments.Create(block, Spec.Templates[block.Type], null, new StreamTiming(1, 96000, 48000, 48000), 4, 5, project)!;
    }

    private static int Peak(IStreamingInstrument synth, int frames)
    {
        int[] buffer = new int[frames * 2];
        synth.Render(buffer, frames, 2);
        return buffer.Max(Math.Abs);
    }

    [Fact]
    public void A_live_instrument_starts_a_lap_at_frame_0()
    {
        // Z57: at the end of a lap the next frame is 0, not the take's length, so a lap and a jump can be told apart
        InstrumentInput input = new(Synth(), 48000, 2);
        int[] buffer = new int[4096 * 2];
        long length = input.Instrument.LengthFrames;
        while (input.Instrument.Position < length) Assert.True(input.Pull(buffer, 4096) > 0);
        Assert.Equal(0, input.NextFrame());
        int n = input.Pull(buffer, 100);
        Assert.Equal(n, input.NextFrame());
    }

    [Fact]
    public void A_live_note_sounds_and_dies_out_after_it_is_let_go()
    {
        IStreamingInstrument synth = Synth();
        Assert.Equal(0, Peak(synth, 480));   // no notes in the take
        Assert.True(synth.NoteOn(60, 100));
        Assert.True(Peak(synth, 480) > 1000, "the note sounds from the next buffer");
        synth.NoteOff(60);
        Peak(synth, 48000 * 30 / 1000);   // the release of 20 ms
        Assert.Equal(0, Peak(synth, 480));
    }

    [Fact]
    public void A_key_pressed_again_in_the_same_buffer_is_not_let_go_by_the_release_before_it()
    {
        // Z69: the presses and the releases are one queue in order, so the second press of the key stays down
        IStreamingInstrument synth = Synth();
        synth.NoteOn(60, 100);
        synth.NoteOff(60);
        synth.NoteOn(60, 100);
        Peak(synth, 48000 * 100 / 1000);   // longer than the release of 20 ms
        Assert.True(Peak(synth, 480) > 1000, "the second press still sounds");
        synth.NoteOff(60);
        Peak(synth, 48000 * 100 / 1000);
        Assert.True(Peak(synth, 480) < 20, "and its own release ends it");   // a last whisper of the envelope tail may remain
    }

    [Fact]
    public void A_sample_player_keeps_a_key_pressed_again_in_the_same_buffer()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(project);
        try
        {
            IStreamingInstrument sampler = Instrument("sampler", project);
            sampler.NoteOn(60, 100);
            sampler.NoteOff(60);
            sampler.NoteOn(60, 100);
            Peak(sampler, 48000 / 2);   // more than the fade of a let-go note
            Assert.True(Peak(sampler, 480) > 0, "the second press still sounds");
        }
        finally
        {
            Directory.Delete(project, true);
        }
    }

    [Fact]
    public void More_notes_than_the_polyphony_take_the_oldest_place()
    {
        IStreamingInstrument synth = Synth();
        for (int p = 0; p < 40; p++) Assert.True(synth.NoteOn(40 + p, 60));
        Assert.True(Peak(synth, 480) > 0);
        for (int p = 0; p < 8; p++) synth.NoteOff(40 + p);   // these were taken over already: letting go of them changes nothing that sounds
        for (int p = 8; p < 40; p++) synth.NoteOff(40 + p);
        Peak(synth, 48000 * 30 / 1000);
        Assert.Equal(0, Peak(synth, 480));
    }

    [Theory]
    [InlineData("bass")]
    [InlineData("piano")]
    [InlineData("drums")]
    [InlineData("sampler")]
    [InlineData("gm")]
    [InlineData("kit")]
    [InlineData("keys")]
    [InlineData("moving")]
    [InlineData("strum")]
    public void An_instrument_with_live_notes_does_not_allocate_on_the_audio_thread(string type)
    {
        // W69's rule for the instrument twins (W18, W20, W21): the hits of a take and the live notes are made before; rendering only steps them
        string project = Path.Combine(Path.GetTempPath(), "ample-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(project);
        try
        {
            IStreamingInstrument instrument = Instrument(type, project);
            int[] buffer = new int[480 * 2];
            for (int p = 0; p < 6; p++) instrument.NoteOn(type is "drums" or "kit" ? 36 + p : 48 + p, 100);
            for (int i = 0; i < 20; i++) instrument.Render(buffer, 480, 2);   // warm-up: JIT, first use
            instrument.NoteOff(type is "drums" or "kit" ? 36 : 48);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) instrument.Render(buffer, 480, 2);
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        finally
        {
            Directory.Delete(project, recursive: true);
        }
    }

    [Theory]
    [InlineData("bass", 60)]
    [InlineData("piano", 60)]
    [InlineData("drums", 38)]   // a General MIDI snare
    [InlineData("sampler", 60)]
    [InlineData("gm", 60)]
    [InlineData("kit", 38)]   // W21: a General MIDI snare is the kit's snare
    [InlineData("keys", 60)]
    [InlineData("low", 72)]   // a bass set plays the note an octave down (c4), and letting go of the key that was played ends it
    [InlineData("moving", 72)]
    [InlineData("strum", 60)]
    public void A_held_note_of_an_instrument_sounds_until_it_is_let_go(string type, int pitch)
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(project);
        try
        {
            IStreamingInstrument instrument = Instrument(type, project);
            Assert.Equal(0, Peak(instrument, 480));   // no notes in the take
            Assert.True(instrument.NoteOn(pitch, 110));
            Assert.True(Peak(instrument, 480) > 300, "the note sounds from the next buffer");
            if (type is not ("drums" or "kit")) Assert.True(Peak(instrument, 480) > 100, "a held note still sounds");
            instrument.NoteOff(pitch);
            Peak(instrument, 480);   // the fade of a let-go note (10 ms)
            Assert.Equal(0, Peak(instrument, 480));

            // more notes than the polyphony: the oldest places are taken over, and when all that sound are let go it is quiet
            // a kit plays the voices it has (kick, snare, hat, open), and a drum note it lacks is refused
            int[] notes = [.. Enumerable.Range(0, 40).Select(p => type switch { "drums" => 35 + (p % 20), "kit" => Kit[p % Kit.Length], _ => 40 + p })];
            foreach (int note in notes) Assert.True(instrument.NoteOn(note, 60));
            if (type == "kit") Assert.False(instrument.NoteOn(49, 60));   // a crash: the kit has none
            Assert.True(Peak(instrument, 480) > 0);
            foreach (int note in notes) instrument.NoteOff(note);
            Peak(instrument, 480);
            Assert.Equal(0, Peak(instrument, 480));
        }
        finally
        {
            Directory.Delete(project, recursive: true);
        }
    }
}

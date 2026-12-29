using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>The first recording of a song begins in the bar where the song begins, also before the window has drawn the position once.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class SoundingLineTests
{
    private static ProjectInfo Line(double tempo) => new("t", tempo, 1, 1);

    [Fact]
    public void The_line_is_that_of_the_song_that_sounds_and_else_of_the_one_that_is_shown()
    {
        ProjectInfo live = Line(64), built = Line(90), shown = Line(140);
        Assert.Same(live, SoundingLine.Of(live, true, built, shown));
        Assert.Same(built, SoundingLine.Of(null, true, built, shown));
        Assert.Same(shown, SoundingLine.Of(null, false, built, shown));
        Assert.Same(built, SoundingLine.Of(null, false, built, null));
        Assert.Equal((64, 120, 120), (SoundingLine.TempoOf(live), SoundingLine.TempoOf(null), SoundingLine.TempoOf(Line(0))));
    }

    [Fact]
    public void The_window_knows_the_tempo_of_its_song_before_anything_played() => MainWindowRig.Check(rig =>
    {
        WpfThread.PumpUntil(() => rig.Song.Parsed is not null, 0);
        Assert.Equal(90, SoundingLine.TempoOf(rig.Window.LineThatSounds()));
        Assert.Equal(90, rig.Window.Takes.Transport!.Tempo);   // what a recording counts its bars with
    });

    [Fact]
    public void A_first_recording_from_bar_16_at_64_BPM_stands_in_bar_16()
    {
        long now = 0;
        bool playing = false;
        ProjectInfo song = Line(64);
        WindowTransport window = new(new TransportHooks
        {
            Playing = () => playing,
            Loaded = () => playing,
            Recording = () => false,
            Tempo = () => SoundingLine.TempoOf(SoundingLine.Of(playing ? song : null, false, null, song)),
            Seconds = () => 56.25 + (now / 1000.0),   // bar 16
            Play = () => playing = true,
            Stop = () => playing = false,
            Record = () => { },
            SeekSeconds = _ => { },
        });
        TakeSession session = new(() => now, 1000)
        {
            Meter = () => (64, 4),
            OutputLatencyMs = () => 0,
            PlaySpeed = () => 1,
            Transport = new TakeTransport(window, () => 0),
            Settings = new TakeSettings { PlaySong = true, CountInBars = 0, Metronome = false },
        };
        session.Start();
        session.Hear(new RoutedMidi(new LiveMidiMessage("k", LiveMidiKind.NoteOn, 1, 60, 100, 3750), LiveTarget.Melody, null));   // one bar later
        session.Hear(new RoutedMidi(new LiveMidiMessage("k", LiveMidiKind.NoteOff, 1, 60, 0, 4687), LiveTarget.Melody, null));
        for (; now <= 6000; now += 100) session.Pump();
        session.Stop();
        Take take = session.Pending!;
        Assert.Equal(60, take.From, 3);
        Assert.Equal(64, take.Parts.Single().Notes.Single().Start, 2);
    }
}

using Ample.Audio.Engine;
using Ample.Engine.Tracker;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>What stands around the build of a song with later tempos and meters: a final that is cut, the notes that go to a tracker, an instrument that is recorded.</summary>
public sealed class SongMapPlacesTests
{
    // bars 1 and 2: 2 s; bars 3 and 4: 4 s; from bar 5 on three quarter notes of a second
    private const string Turns = "composition \"x\" { ample 4  tempo 120  tempo 60 at 3  meter 3/4 at 5  master-seed 1 }\n";

    private const string Song = Turns + """
        midi-clip riff at 4 for 3 {
          notes "1:0:1:60:100 2:0:1:62:100 3:1:1:64:100"
          bars 3
        }
        synth lead at 4 for 3 {
          from riff.notes -> notes
        }
        mixer mix {
          from lead.audio -> audio1
        }
        master out {
          from mix.audio -> audio
        }

        """;

    [Fact, Trait("Tracker", "T-24")]
    public void A_final_keeps_the_bars_where_the_song_has_them()
    {
        ProjectInfo project = EngineRig.Parse(Turns).Project!;
        short[] loud = [.. Enumerable.Repeat((short)10_000, 40_000)];
        float[] floats = [.. loud.Select(v => (float)v)];
        // bars 2 to 4 are 2 to 12 s; five quarter notes from bar 2 take 2 + 1 s, the last bar takes 4
        FinalSpec spec = new("t", 2, 3, 5, 1, "wav");
        StereoBuffer cut = FinalsStore.Cut(new StereoBuffer(loud, (short[])loud.Clone()), 1000, project, spec);
        Assert.Equal(10_000, cut.Length);
        Assert.True(cut.Left[2990] < 10_000);
        Assert.Equal(10_000, cut.Left[3001]);
        Assert.Equal(10_000, cut.Left[5999]);
        Assert.True(cut.Left[6010] < 10_000);
        (float[] left, _) = FinalsStore.CutFloat(floats, floats, 1000, project, spec);
        Assert.Equal(cut.Length, left.Length);
        Assert.Equal(cut.Left[7000], left[7000], 1.0);
    }

    [Fact, Trait("Tracker", "T-24")]
    public async Task The_notes_of_a_clip_go_to_a_tracker_in_the_quarter_notes_of_its_bars()
    {
        BuildFiles none = new(string.Empty, null, _ => null, _ => null);
        IReadOnlyList<PipeNote> notes = await TrackerFromSong.NotesAsync(EngineRig.Parse(Song), "riff", string.Empty, none, EngineRig.Spec, CancellationToken.None);

        // bar 4 of the song has four quarter notes, bars 5 and 6 have three
        Assert.Equal<long>([0, 4_000_000, 8_000_000], notes.Select(n => n.At));
    }

    [Fact, Trait("Tracker", "T-24")]
    public void An_instrument_is_recorded_at_the_one_tempo_it_starts_with()
    {
        TrackerSoundOfSong sounds = new(EngineRig.Parse, EngineRig.Spec, (_, _, _) => throw new InvalidOperationException("nothing is built here"));
        (string probe, int slot) = sounds.Probe(Song, EngineRig.Parse(Song), "lead", new TrackerRecordOptions(60, 62, 1, 3, 3));
        AmpleDocument recorded = EngineRig.Parse(probe);
        Assert.DoesNotContain(recorded.Diagnostics, d => d.Severity == Severity.Error);
        Assert.False(SongPlaces.Changes(recorded.Project));
        Assert.Equal(60, recorded.Project!.Tempo);
        Assert.Equal(2, slot);   // six seconds are two bars of four at 60
    }
}

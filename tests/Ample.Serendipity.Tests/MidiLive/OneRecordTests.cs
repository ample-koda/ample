using System.IO;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>
/// M25, one Record: a take goes on where the recording of Fuse went on (the sound is made again, a hand-over, another block), ends where the person stops or jumps,
/// and is not lost when its song, its project or the Studio closes. A transport and a clock of the test: 120 a minute, a beat is 500.
/// </summary>
[Collection(KnobTapeAlone.Name)]
[KnobsClean]
public sealed class OneRecordTests
{
    [Fact]
    public void A_sound_that_is_made_again_ends_no_take_and_the_beats_go_on()
    {
        Rig rig = new();
        rig.Begin(8);
        rig.Session.Start();
        rig.Run(1000);
        rig.Song.Vanish();   // two seconds without a voice: beat 10 to beat 14
        rig.Play(1500, 2000, 60);   // beat 11, while nothing is heard
        rig.Run(3000);
        Assert.Equal(TakeState.Recording, rig.Session.State);
        rig.Song.Return(14);
        rig.Play(3500, 4000, 62);   // beat 15
        rig.Run(4000);
        rig.Session.Stop();
        Assert.Equal([(11.0, 1.0, 60), (15.0, 1.0, 62)], rig.Notes());
    }

    [Fact]
    public void A_new_sound_that_starts_elsewhere_without_a_jump_does_not_move_the_notes()
    {
        Rig rig = new();
        rig.Begin(8);
        rig.Session.Start();
        rig.Run(1000);
        rig.Song.Remaking = true;
        rig.Song.Return(0);   // another block is heard from its own start
        rig.Song.Remaking = false;
        rig.Play(1500, 2000, 60);   // three beats after beat 8
        rig.Run(2000);
        Assert.Equal(TakeState.Recording, rig.Session.State);
        rig.Session.Stop();
        Assert.Equal([(11.0, 1.0, 60)], rig.Notes());
    }

    [Fact]
    public void A_take_that_waits_for_a_sound_that_never_comes_ends_with_what_was_played()
    {
        Rig rig = new();
        rig.Begin(8);
        rig.Session.Start();
        rig.Run(1000);
        rig.Song.Vanish();
        rig.Play(1500, 2000, 60);
        rig.Run(2500);
        rig.Song.Remaking = false;   // it failed: nothing plays and nothing is made
        rig.Run(2600);
        Assert.Equal(TakeState.Off, rig.Session.State);
        Assert.Equal([(11.0, 1.0, 60)], rig.Notes());
    }

    [Fact]
    public void A_stop_of_the_person_ends_the_take_at_once()
    {
        Rig rig = new();
        rig.Begin(8);
        rig.Session.Start();
        rig.Play(500, 900, 60);
        rig.Run(1000);
        rig.Song.Stop();
        Assert.Equal(TakeState.Off, rig.Session.State);
        Assert.Equal([(9.0, 0.8, 60)], rig.Notes());
    }

    [Fact]
    public void A_jump_ends_the_take_at_the_moment_of_the_jump_also_when_the_place_follows_later()
    {
        Rig rig = new();
        rig.Begin(8);
        rig.Session.Start();
        rig.Run(1000);
        rig.Play(1040, 1080, 60);   // beat 10.08
        rig.To(1090);
        rig.Song.Remaking = true;
        rig.Song.Jump();   // the new place comes when the sound is made
        Assert.Equal(TakeState.Off, rig.Session.State);
        Assert.Equal([(10.08, 0.08, 60)], rig.Notes());

        // Record again before the song is there: the take begins at the new place
        rig.Session.Start();
        rig.Run(1500);
        Assert.Equal(TakeState.Waiting, rig.Session.State);
        rig.Song.Return(40);
        rig.Song.Remaking = false;
        rig.Run(1600);
        Assert.Equal(TakeState.Recording, rig.Session.State);
        rig.Play(2000, 2500, 62);   // beat 40 was at 1500, and a beat is 500
        rig.Run(2500);
        rig.Session.Stop();
        Assert.Equal([(41.0, 1.0, 62)], rig.Notes());
    }

    [Fact]
    public void Another_song_that_plays_ends_the_take()
    {
        Rig rig = new();
        rig.Begin(8);
        rig.Session.Start();
        rig.Play(500, 900, 60);
        rig.Run(1000);
        rig.Song.Song = "b.amplet";
        rig.Run(1100);
        Assert.Equal(TakeState.Off, rig.Session.State);
        Assert.Equal("a.amplet", rig.Session.PendingSong);
    }

    [Fact]
    public void The_transport_of_the_window_tells_a_jump_from_a_sound_that_is_made_again()
    {
        bool playing = true, making = false;
        double seconds = 4;
        WindowTransport window = new(new TransportHooks
        {
            Playing = () => playing,
            Loaded = () => true,
            Recording = () => false,
            Tempo = () => 120,
            Seconds = () => seconds,
            Remaking = () => making,
            Song = () => "a",
            Play = () => { },
            Stop = () => playing = false,
            Record = () => { },
            SeekSeconds = to => seconds = to,
        });
        TakeTransport take = new(window, () => 0);
        Assert.Equal((0, false, "a"), (take.Jumps, take.IsRemaking, take.Song));
        (playing, making) = (false, true);
        window.Refresh();
        Assert.Equal((0, true), (take.Jumps, take.IsRemaking));
        window.Moved();
        window.Seek(4);
        Assert.Equal(2, take.Jumps);
    }

    [Fact]
    public void A_take_that_waits_is_there_again_after_a_restart_and_the_next_take_does_not_replace_it() => InProject(root =>
    {
        long now = 0;
        TakeSession session = new(() => now, 1000);
        session.UseProject(root, mayWrite: true);
        for (int i = 0; i < 2; i++)
        {
            session.Hear(Played.On(now + 10, 60 + i));
            session.Hear(Played.Off(now + 400, 60 + i));
            now += 200_000;   // the note before is forgotten by then
            session.Hear(Played.On(now - 1000, 70 + i));
            session.Hear(Played.Off(now - 500, 70 + i));
            Assert.True(session.KeepPlayed());
        }

        // the Studio ended without a choice
        List<string> said = [];
        TakeSession next = new(() => now, 1000);
        next.Said += said.Add;
        next.UseProject(root, mayWrite: true);
        Assert.Equal([70, 71], next.Kept.Select(k => k.Take.Parts[0].Notes[0].Pitch));
        Assert.Equal(["2 takes are not in a song yet. They are in Takes of the Keyboard panel."], said);
        Assert.True(next.Open(next.Kept[0].Take));
        next.Discard();
        Assert.Single(TakeStore.Load(root));
    });

    [Fact]
    public async Task Capture_keeps_the_knobs_that_were_turned_with_the_song()
    {
        const string text = "composition \"k\" { ample 3  tempo 120  master-seed 1 }\n\nsynth pad {\n  cutoff 800 Hz\n}\n";
        string folder = Path.Combine(Path.GetTempPath(), "ample-captured-" + Guid.NewGuid().ToString("N")[..8]);
        Func<long> clock = KnobTape.Now;
        long second = KnobTape.TicksPerSecond;
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(folder, "captured.amplet"), text);
                try
                {
                    WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                    Rig rig = new();
                    (KnobTape.Now, KnobTape.TicksPerSecond, KnobTape.Shown) = (() => rig.Time, 1000, () => doc);
                    KnobTape.ForgetPlayed();
                    (rig.Song.Song, rig.Session.ShownSong) = (doc, () => doc);
                    rig.Begin(8);
                    rig.Run(500);
                    KnobTape.Heard("pad", "cutoff", "500 Hz");   // before the first note
                    rig.Play(1000, 1400, 60);   // beat 10
                    rig.Run(1500);
                    KnobTape.Heard("pad", "cutoff", "900 Hz");    // beat 11
                    rig.Run(2000);
                    KnobTape.Heard("pad", "cutoff", "1200 Hz");   // beat 12
                    doc.SetParameter("pad", "cutoff", "1200 Hz");
                    Assert.Contains("cutoff 1200 Hz", doc.Text, StringComparison.Ordinal);   // no recording: the value is written as always
                    KnobTape.Heard("pad", "cutoff", "3000 Hz");
                    KnobTape.Cancel("pad", "cutoff");   // Esc
                    rig.Play(2500, 2900, 62);   // beat 13
                    rig.Run(3000);
                    Assert.True(rig.Session.KeepPlayed());
                    KnobLane lane = Assert.Single(rig.Session.Pending!.Knobs);
                    Assert.Equal(("pad", "cutoff"), (lane.Block, lane.Parameter));
                    Assert.Equal([(11.0, 900.0), (12.0, 1200.0)], lane.Points.Select(p => (Math.Round(p.Beat, 3), p.Value)));
                    Assert.Equal(500, lane.From);   // where the knob stood then, not the 1200 the song has by now
                    string kept = KnobTakeWriter.Into(
                        doc.Text, new Ample.Language.SongEditContext(doc.Spec, t => Ample.Language.Parser.Parse(t, doc.Spec), () => new Ample.Language.ParseOptions()), [lane]).Text;
                    Assert.Contains("cutoff auto(1:500 hold, ", kept, StringComparison.Ordinal);

                    rig.Session.Settings.KnobMoves = false;
                    Assert.True(rig.Session.KeepPlayed());
                    Assert.Empty(rig.Session.Pending!.Knobs);
                }
                finally
                {
                    (KnobTape.Now, KnobTape.TicksPerSecond, KnobTape.Shown) = (clock, second, null);
                    KnobTape.ForgetPlayed();
                    doc.Close();
                }
            });
        }

        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void A_take_that_is_in_no_song_is_not_the_one_that_goes_when_there_are_too_many()
    {
        long now = 1000;
        TakeSession session = new(() => now, 1000);
        session.Hear(Played.On(10, 60));
        session.Hear(Played.Off(400, 60));
        Assert.True(session.KeepPlayed());
        Take first = session.Pending!;
        session.PutAside();
        for (int i = 0; i < 10; i++) session.Keep(Played.Take([Played.On(0, 40 + i), Played.Off(100, 40 + i)], 200), [new WrittenClip(LiveTarget.Melody, "line", [])], "a.amplet");
        Assert.Equal(TakeStore.MostTakes, session.Kept.Count);
        Assert.Same(first, session.Kept[0].Take);
    }

    [Fact]
    public async Task A_song_that_closes_asks_about_its_take_and_every_answer_keeps_the_notes()
    {
        const string text = "composition \"k\" { ample 3  tempo 120  master-seed 1 }\n";
        string folder = Path.Combine(Path.GetTempPath(), "ample-closing-" + Guid.NewGuid().ToString("N")[..8]);
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(folder, "closing.amplet"), text), other = new(session, Path.Combine(folder, "other.amplet"), text);
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                long now = 1000;
                List<(string Question, string[] Answers)> asked = [];
                List<string> copied = [];
                TakeSession Taken(bool store)
                {
                    TakeSession takes = new(() => now, 1000) { ShownSong = () => doc };
                    if (store) takes.UseProject(folder, mayWrite: true);
                    takes.Hear(Played.On(10, 60));
                    takes.Hear(Played.Off(400, 60));
                    Assert.True(takes.KeepPlayed());
                    return takes;
                }

                bool Close(TakeSession takes, SongDocument closes, int answer) => TakeClosing.Settle(takes, closes, 2, (question, answers) =>
                {
                    asked.Add((question, [.. answers]));
                    return answer;
                }, copied.Add);

                TakeSession takes = Taken(store: true);
                Assert.True(Close(takes, other, 2));   // the take is of another song
                Assert.Empty(asked);
                Assert.False(Close(takes, doc, 2));   // Cancel: the song stays open and the take waits
                Assert.Equal("The last take (1 bar, 1 note) is not in closing.amplet yet.", asked[0].Question);
                Assert.Equal(["Keep in the song", "Leave it in Takes", "Cancel"], asked[0].Answers);
                Assert.NotNull(takes.Pending);
                Assert.True(Close(takes, doc, 1));
                Assert.Equal("closing.amplet", Assert.Single(TakeStore.Load(folder)).Path);

                TakeSession nowhere = Taken(store: false);   // a project that is only looked at: there is no next time
                Assert.True(Close(nowhere, doc, 1));
                Assert.Contains("midi-clip played-notes {", Assert.Single(copied), StringComparison.Ordinal);

                TakeSession kept = Taken(store: false);
                Assert.True(Close(kept, doc, 0));
                Assert.Contains("midi-clip played-notes", doc.Text, StringComparison.Ordinal);
                Assert.True(Close(kept, doc, 2));   // nothing waits any more
                doc.Close();
                other.Close();
            });
        }

        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // the session writes its last file a moment after it closed; the folder is temporary
        }
    }

    private static void InProject(Action<string> body)
    {
        string root = Directory.CreateTempSubdirectory("ample-one-record-").FullName;
        try
        {
            body(root);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private sealed class Rig
    {
        private long now;

        public Rig()
        {
            Song = new Transport(() => now);
            Session = new TakeSession(() => now, 1000) { Meter = () => (120, 4), Transport = Song, PlaySpeed = () => 1 };
        }

        public Transport Song { get; }

        public long Time => now;

        public TakeSession Session { get; }

        public void Begin(double beat) => Song.Return(beat);

        public void To(long at)
        {
            now = at;
            Session.Pump();
        }

        public void Run(long to)
        {
            while (now < to) To(Math.Min(to, now + 100));
        }

        public void Play(long on, long off, int pitch)
        {
            Session.Hear(Played.On(on, pitch));
            Session.Hear(Played.Off(off, pitch));
        }

        public IEnumerable<(double Start, double Length, int Pitch)> Notes() =>
            Session.Pending!.Parts.SelectMany(p => p.Notes).Select(n => (Math.Round(n.Start, 3), Math.Round(n.Length, 3), n.Pitch));
    }

    // a transport that tells what the one of the window tells
    private sealed class Transport(Func<long> clock) : IStudioTransport
    {
        private long since;
        private double from;
        private int jumps;

        public event Action? Changed;

        public bool IsPlaying { get; private set; }

        public bool IsRecording => false;

        public bool IsRemaking => Remaking;

        public bool Remaking { get; set; }

        public object? Song { get; set; } = "a.amplet";

        int? IStudioTransport.Jumps => jumps;

        public double Tempo => 120;

        public double PositionBeats => from + ((clock() - since) / 500.0);

        // the voice is gone while the next one is made
        public void Vanish()
        {
            (IsPlaying, Remaking) = (false, true);
            Changed?.Invoke();
        }

        public void Return(double beat)
        {
            (since, from, IsPlaying) = (clock(), beat, true);
            Changed?.Invoke();
            Remaking = false;
        }

        public void Jump()
        {
            jumps++;
            Changed?.Invoke();
        }

        public void Stop()
        {
            IsPlaying = false;
            Changed?.Invoke();
        }

        public void Play() => Return(from);

        public void ToggleRecord()
        {
        }

        public void Seek(double beats)
        {
            jumps++;
            Return(beats);
        }
    }
}

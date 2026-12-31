using System.IO;
using System.Reflection;
using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// An instrument whose notes come after the tree was made plays live from its bar line on, and the host learns of it: a knob is heard while it plays, and an edit of its
/// text is taken where it plays. The notes come when the test says so; the output is read by the test, so no device is needed.
/// </summary>
[Collection(SharedChainAlone.Name)]
public sealed class LateInstrumentTests : IAsyncLifetime
{
    private const string Song = """
        composition "late" { ample 4  tempo 240  master-seed 7 }

        midi-clip tune at 1 for 8 {
          notes 1:0:4:60:110 2:0:4:62:110 3:0:4:64:110 4:0:4:65:110 5:0:4:67:110 6:0:4:69:110 7:0:4:71:110 8:0:4:72:110
        }

        synth lead at 1 for 8 {
          attack 10
          from tune.notes -> notes
        }

        volume level {
          gain -6
          from lead.audio -> audio
        }

        mixer mix {
          from level.audio -> audio1
        }

        master final {
          tail off
          from mix.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-late-instrument-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    public async Task InitializeAsync() => session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);

    public Task DisposeAsync()
    {
        session!.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_knob_of_an_instrument_that_came_in_late_is_heard_while_it_plays() => await Late((host, _, tree, place) =>
    {
        object before = place.Instrument;
        Assert.True(host.PreviewValue("lead", "attack", "200"), "the turn is not taken live");
        Until(() => !ReferenceEquals(place.Instrument, before), "the new value does not play");
        Assert.Same(tree, Tree(host));
        FuseBranch[] rings = [.. tree.Branches().Where(r => r.Blocks.Contains("lead"))];
        Assert.NotEmpty(rings);
        Until(() => rings.All(r => r.Interactive), "the ring ahead of the instrument is still long");
    });

    [Fact]
    public async Task An_edit_of_an_instrument_that_came_in_late_does_not_make_the_tree_again() => await Late((host, song, tree, place) =>
    {
        object before = place.Instrument;
        song.RestoreText(Song.Replace("attack 10", "attack 200", StringComparison.Ordinal), "Edited");
        Until(() => !ReferenceEquals(place.Instrument, before) || !ReferenceEquals(Tree(host), tree), "the edit is not heard");
        Assert.Same(tree, Tree(host));
    });

    // the tree that plays was made before the edit, and so is the branch that comes in: only another tree has the option
    [Fact]
    public async Task An_option_in_a_section_that_is_edited_while_the_notes_are_awaited_makes_the_tree_again()
    {
        string text = Song.Replace("attack 10", "amp { attack 10 }", StringComparison.Ordinal);
        await Playing(text, (host, song, tree, gate) =>
        {
            song.RestoreText(text.Replace("attack 10", "attack 200", StringComparison.Ordinal), "Edited");
            Until(() => host.Making, "the edit is lost");
            gate.Open.SetResult();
            Until(() => !host.Making && Tree(host) is { } now && !ReferenceEquals(now, tree) && now.InstrumentInputs().Count == 1, "the edit is not in a new tree");
        });
    }

    // the branch of the effect is made again from the text of the start when the notes come
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_value_of_an_effect_that_is_turned_while_the_notes_are_awaited_is_heard(bool written)
    {
        float asked = 0;   // the song that has the value from the start
        await Playing(Song.Replace("gain -6", "gain -36", StringComparison.Ordinal), (_, _, tree, gate) =>
        {
            gate.Open.SetResult();
            asked = ComesIn(tree);
        });
        await Playing(Song, (host, song, tree, gate) =>
        {
            if (written)
            {
                song.RestoreText(Song.Replace("gain -6", "gain -36", StringComparison.Ordinal), "Edited");
                Until(() => Values(host).GetValueOrDefault("level")?.Contains("-36", StringComparison.Ordinal) == true, "the edit is not read");
            }
            else
            {
                Assert.True(host.PreviewValue("level", "gain", "-36"), "the turn is not taken live");
            }

            gate.Open.SetResult();
            float first = ComesIn(tree);
            Assert.True(20 * Math.Log10(first / asked) <= 1, $"it comes in with a tick: {first}, and {asked} with the value from the start");
            float low = Loudest();
            Assert.True(low > 0, "nothing is heard");
            Assert.True(host.PreviewValue("level", "gain", "-6"));
            Loudest();
            Assert.InRange(20 * Math.Log10(Loudest() / low), 27, 33);
            Assert.Same(tree, Tree(host));
        });
    }

    [Fact]
    public async Task Stop_while_the_tree_is_made_again_does_not_start_the_song_again() => await Playing(Song, (host, song, tree, gate) =>
    {
        song.RestoreText(Song.Replace("attack 10", "attack 200", StringComparison.Ordinal), "Edited");
        Until(() => host.Making, "the tree is not made again");
        Assert.Same(tree, Tree(host));
        host.Stop();
        Assert.False(host.Playing);
        gate.Open.SetResult();
        Until(() => !host.Making, "the making does not end");
        Loudest();
        Assert.False(host.Playing, "the song plays again after Stop");
    });

    // the loudest sample of the first 50 ms of the instrument; before it the song is silent
    private float ComesIn(FuseChainVoice tree)
    {
        Until(() => tree.InstrumentInputs().Count == 1 && last > 0, "the instrument does not come in");
        float most = last;
        int left = 4;
        Until(
            () =>
            {
                most = Math.Max(most, last);
                return --left < 0;
            },
            string.Empty);
        return most;
    }

    // the loudest sample of two bars: each has a note
    private float Loudest()
    {
        float most = 0;
        int left = 200;
        Until(
            () =>
            {
                most = Math.Max(most, last);
                return --left < 0;
            },
            string.Empty);
        return most;
    }

    private static Dictionary<string, string> Values(FuseChainHost host) =>
        (Dictionary<string, string>)typeof(FuseChainHost).GetField("values", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;

    // plays the song without its notes, hands them on when the tree plays, and goes on when the instrument is in it
    private async Task Late(Action<FuseChainHost, SongDocument, FuseChainVoice, InstrumentInput> then) => await Playing(Song, (host, song, tree, gate) =>
    {
        gate.Open.SetResult();
        Until(() => tree.InstrumentInputs().Count == 1, "the instrument does not come in");
        Assert.Same(tree, Tree(host));
        then(host, song, tree, tree.InstrumentInputs()[0].Played);
    });

    // plays the song without its notes: they come when the gate opens
    private async Task Playing(string text, Action<FuseChainHost, SongDocument, FuseChainVoice, Gate> then)
    {
        string path = session!.FirstSong;
        await File.WriteAllTextAsync(path, text);
        PulsePass whole = (await session.PulsePassAsync(path, text, FuseChainHost.NotesOf(session.Parse(text))))!;
        Gate gate = new(session, whole);
        try
        {
            WpfThread.Run(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                FuseChainHost? shared = FuseChainHost.Shared;
                StudioAudioOutput.Shared.SilentDevice = false;   // this test hears what the device gets, whatever a test before it left
                device = StudioAudioOutput.Shared.AttachForTests(new AudioMix(44100, 2));
                Assert.True(StudioAudioOutput.Shared.AddAsync(new KeepsOpen()).GetAwaiter().GetResult());
                FuseChainHost host = new(() => gate, () => { });
                FuseChainHost.Shared = host;
                try
                {
                    SongDocument song = new(session, path, text);
                    Assert.True(host.PlayPulse(song));
                    Until(() => host.Playing && !host.Making, "the song does not play");
                    FuseChainVoice tree = Tree(host)!;
                    Assert.Empty(tree.InstrumentInputs());   // or this test proves nothing
                    then(host, song, tree, gate);
                }
                finally
                {
                    host.Stop();
                    FuseChainHost.Shared = shared;
                    StudioAudioOutput.Shared.CloseForTests();
                }
            });
        }
        finally
        {
            gate.Open.TrySetResult();
        }
    }

    private IWaveProvider? device;
    private float last;   // the loudest sample of the last buffer that was read

    // the window's thread goes on and the output is read, 10 ms of sound at a time
    private void Until(Func<bool> done, string otherwise)
    {
        byte[] buffer = new byte[441 * 8];
        DateTime end = DateTime.UtcNow.AddSeconds(60);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < end, otherwise);
            DispatcherFrame frame = new();
            DispatcherTimer timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
            device!.Read(buffer, 0, buffer.Length);
            last = 0;
            foreach (float s in System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(buffer)) last = Math.Max(last, Math.Abs(s));
        }
    }

    private static FuseChainVoice? Tree(FuseChainHost host) =>
        typeof(FuseChainHost).GetField("voice", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host) as FuseChainVoice;

    private sealed class KeepsOpen : IAudioVoice
    {
        public string Name => "open";

        public bool Render(Span<float> interleaved, int frames) => true;
    }

    // the project; the notes of its songs come when the gate opens
    private sealed class Gate(IFuseProject inner, PulsePass whole) : IFuseProject
    {
        public TaskCompletionSource Open { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

        public AmpleDocument Parse(string text) => inner.Parse(text);

        public AmpleDocument ParseForPlay(string text) => inner.ParseForPlay(text);

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null) =>
            inner.BuildBlockAsync(songPath, text, block, port, cancellationToken, run);

        public Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default) =>
            inner.CachedBlockAsync(songPath, text, block, port, cancellationToken);

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            inner.BuildBlockDataAsync(songPath, text, block, output, cancellationToken);

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => inner.OpenBlockSound(source, cancellationToken);

        public async Task<PulsePass?> PulsePassAsync(
            string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, Action<string, byte[]>? ready,
            CancellationToken cancellationToken = default)
        {
            await Open.Task;
            return whole;
        }
    }
}

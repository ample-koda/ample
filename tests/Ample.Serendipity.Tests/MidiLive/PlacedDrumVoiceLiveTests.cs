using System.IO;
using Ample.Audio.Live;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>Drum-voice blocks in several places of a song, with voices of their own and no kit: the keys play them, the song plays them live, and a refusal says why.</summary>
[Collection(SharedChainAlone.Name)]
public sealed class PlacedDrumVoiceLiveTests : IAsyncLifetime
{
    private const string Sticks = """
        drum-voice sticks at 2 for 3, 6 for 1, 8 for 2 {
          voice rim { preset 808-rim }
          voice zap { preset chip-snare  pitch 800Hz..500Hz  noise 20 %  decay 50ms }
          voice wood { preset 808-tom  pitch 400Hz..280Hz  decay 80ms }
          pattern rim:x..x..x...x..x..x...x..x..x..x.. zap:......o.....o.........o....o...o wood:..........x..............x..x...
        }

        """;

    private const string Thump = """
        drum-voice thump at 1 for 2, 5 for 3, 9 for 1 {
          voice kick { preset 909-kick }
          pattern kick:x...x...x...x...
        }

        """;

    private const string Roll = """
        drum-voice roll at 4 for 4 {
          voice snare { preset 909-snare }
          pattern snare:x...x...x...x...x.x.x.x.x.x.x.x.xxxxxxxxxxxxxxxxxxxxxxxxxxxxr2r2r2r2........
        }

        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-placed-drums-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    public async Task InitializeAsync() => session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    private static string Song(params string[] blocks) => "composition \"placed\" { ample 4  tempo 128  master-seed 7 }\n\n" + string.Concat(blocks)
        + "mixer tops {\n" + string.Concat(blocks.Select((b, i) => $"  from {b.Split(' ')[1]}.audio -> audio{i + 1}\n")) + "}\n\nmaster out {\n  tail on\n  from tops.audio -> audio\n}\n";

    [Theory]
    [InlineData(Sticks, "sticks", 44100)]
    [InlineData(Sticks, "sticks", 48000)]
    [InlineData(Thump, "thump", 48000)]
    [InlineData(Roll, "roll", 48000)]
    public void The_keys_play_it(string text, string block, int rate)
    {
        AmpleDocument doc = session!.Parse(Song(text));
        foreach (LiveTarget target in new[] { LiveTarget.Melody, LiveTarget.Drums })
        {
            LiveSound sound = LiveSounds.Choose(target, doc, block, 0);
            Assert.Equal(block, sound.Block?.Name);
            string? refused = null;
            LiveEngine? made = TwinRefusal.Of(() => LiveSounds.Make(sound, new LiveSource(doc, session.Spec, session.ProjectRoot, rate)), why => refused = why);
            if (made is LiveKit kit) Assert.All(Enumerable.Range(0, 128), p => Assert.NotNull(kit.VoiceAt(p)));   // every key is heard
            Assert.True(made is LiveKit, $"{target}: {made?.GetType().Name ?? "nothing"}, because: {refused ?? "nothing was said"}");
            (made as IDisposable)?.Dispose();
        }
    }

    // the way of the Keyboard: the song is read again from its text by the project, and all three blocks are in it
    [Theory]
    [InlineData("sticks")]
    [InlineData("thump")]
    [InlineData("roll")]
    public async Task The_keyboard_plays_it_from_the_text_of_the_song(string block)
    {
        string text = Song(Sticks, Thump, Roll);
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        output.LiveLatency = LiveLatencyChoices.Safe;
        output.AttachForTests(new AudioMix(48000, 2));
        using LiveInstruments live = new(output, session!.Spec) { Playhead = () => 0 };
        live.UseSettings(new PlaybackSettings { LiveLatency = LiveLatencyChoices.Safe, LiveEffects = LiveEffectChoices.Fast });
        foreach (LiveTarget target in new[] { LiveTarget.Melody, LiveTarget.Drums })
        {
            live.ForSong(target, session.Parse(text), session.Spec, session.ProjectRoot, block, 0, session, session.FirstSong, text);
            Assert.True(
                live.SoundOf(target) == block && live.InsteadOf(target).Length == 0,
                $"{target}: '{live.SoundOf(target)}' plays, stage {live.StageOf(target)}: {live.InsteadOf(target)}");
            // per target, Effects is of the last one only: what comes after the block looks in the takes of the project, and its folder goes at the end
            await live.Effects.WaitAsync(TimeSpan.FromSeconds(30));
        }
    }

    [Fact]
    public async Task The_song_plays_them_live()
    {
        string text = Song(Sticks, Thump, Roll), path = session!.FirstSong;
        AmpleDocument parsed = session.Parse(text);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "out", new FuseChainHost.Played(rate, 0, Pulse: true), new FuseSettings())!.Plan;
        foreach (string block in new[] { "sticks", "thump", "roll" })
        {
            BlockNode node = parsed.Blocks.Single(b => b.Name == block);
            string? refused = null;
            Assert.True(
                TwinRefusal.Of(() => FuseInstruments.Create(session.Spec, session.ProjectRoot, parsed, node, null, rate), why => refused = why) is not null,
                $"{block} has no twin, because: {refused ?? "nothing was said"}");
        }

        PulseProject pulse = new(session) { SilentRate = rate, SilentFrames = FuseChainHost.SongBars(parsed) * FusePlan.TimingOf(parsed, rate).SamplesPerBar };
        await pulse.Prepare(path, text, FuseChainHost.NotesOf(parsed));
        List<Stream> opened = [];
        (FuseChainVoice? voice, IReadOnlyList<string> late) = await FuseChainHost.FirstTreeAsync(pulse, path, text, parsed, plan, rate, opened, 60_000);
        try
        {
            Assert.Empty(late);
            Assert.Equal(["roll", "sticks", "thump"], voice!.InstrumentInputs().Select(i => i.Block).Order(StringComparer.Ordinal));
        }
        finally
        {
            voice?.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    // Pins: "ticks (drum-voice) cannot be read" was all the keyboard said, for every reason
    [Fact]
    public void A_block_without_a_live_sound_says_why()
    {
        AmpleDocument doc = session!.Parse(Song(Thump.Replace("preset 909-kick", "preset 909-kick  pitch 0Hz..50Hz", StringComparison.Ordinal)));
        BlockNode block = doc.Blocks.Single(b => b.Name == "thump");
        string? refused = null;
        LiveSource from = new(doc, session.Spec, session.ProjectRoot, 48000);
        Assert.Null(TwinRefusal.Of(() => LiveSounds.Make(LiveSounds.Choose(LiveTarget.Melody, doc, "thump", 0), from), why => refused = why));
        Assert.Contains("pitch 0Hz", LiveSounds.NotMade(block, session.ProjectRoot, refused), StringComparison.Ordinal);
        Assert.Null(TwinRefusal.Take());
    }
}

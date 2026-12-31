using System.Diagnostics;
using System.IO;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>A key on a target whose device could not be opened tries the device again. No device is opened here: <see cref="StudioAudioOutput.Opening"/> refuses it.</summary>
public sealed class DeviceRetryTests : IAsyncLifetime
{
    private const int Rate = 44100;
    private const string Song = "composition \"retry\" { ample 4  tempo 120  master-seed 7 }\n\nsynth lead at 1 for 1 {\n  gain -6\n}\n\nmaster out {\n  from lead.audio -> audio\n}\n";
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-retry-" + Guid.NewGuid().ToString("N"));
    private readonly byte[] buffer = new byte[441 * 8];
    private readonly StudioAudioOutput output = StudioAudioOutput.ForTests();
    private StudioSession? session;
    private LiveInstruments? live;
    private IWaveProvider? device;
    private long now;
    private int tries;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        output.LiveLatency = LiveLatencyChoices.Safe;
        output.Opening = () =>
        {
            Interlocked.Increment(ref tries);
            throw new InvalidOperationException("the device is off");
        };
        live = Keys(output, () => Interlocked.Read(ref now));
        live.UseSettings(new PlaybackSettings { LiveLatency = LiveLatencyChoices.Safe, LiveEffects = LiveEffectChoices.All });
    }

    // made here for the analyzer, as DisposeAsync lets go of it (CA1001)
    private static LiveInstruments Keys(StudioAudioOutput output, Func<long> ticks) => new(output, Spec) { Playhead = () => 0, Ticks = ticks };

    public async Task DisposeAsync()
    {
        await MadeAsync();
        live!.Dispose();
        output.Dispose();
        session!.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_key_tries_the_device_again_and_the_next_key_sounds_when_it_opens(bool hadSound)
    {
        if (hadSound)
        {
            output.AttachForTests(new AudioMix(Rate, 2));
            await Choose();
            output.CloseForTests();   // the device goes away under the sound
        }

        ILiveInstrument keys = await Choose();
        Assert.Equal(LiveInstruments.NoDevice, live!.InsteadOf(LiveTarget.Melody));
        int before = tries;

        await Press(keys, at: 0);
        Assert.Equal(before + 1, tries);   // fails
        await Press(keys, at: 1000);
        Assert.Equal(before + 2, tries);   // fails again
        Assert.Equal(LiveInstruments.NoDevice, live.InsteadOf(LiveTarget.Melody));

        device = output.AttachForTests(new AudioMix(Rate, 2));   // the device is back
        Voice song = new();
        output.Add(song);
        await Press(keys, at: 2000);
        Assert.Equal(string.Empty, live.InsteadOf(LiveTarget.Melody));
        Assert.True(output.Has(song));   // a song that plays is not touched
        for (int i = 0; i < 100; i++) Assert.Equal(0f, Pull());   // the key that tried does not come late

        keys.NoteOn(1, 62, 100, Stopwatch.GetTimestamp());
        Stopwatch limit = Stopwatch.StartNew();
        while (Pull() <= 0.01f) Assert.True(limit.Elapsed < TimeSpan.FromSeconds(30), "the next key is not heard");   // test-pattern-ok: a limit for a note that never comes, no budget
    }

    [Fact]
    public async Task Many_keys_within_a_second_give_one_try()
    {
        ILiveInstrument keys = await Choose();
        int before = tries;
        for (int i = 0; i < 20; i++) await Press(keys, at: 5000 + (i * 40));
        Assert.Equal(before + 1, tries);
    }

    private async Task<ILiveInstrument> Choose()
    {
        string path = Path.Combine(folder, "project", "retry.amplet");
        ILiveInstrument keys = live!.ForSong(LiveTarget.Melody, session!.Parse(Song), Spec, Path.Combine(folder, "project"), "lead", 0, session, path, Song)!;
        await MadeAsync();
        return keys;
    }

    private async Task Press(ILiveInstrument keys, long at)
    {
        Interlocked.Exchange(ref now, at);
        keys.NoteOn(1, 60, 100, Stopwatch.GetTimestamp());
        keys.NoteOff(1, 60, Stopwatch.GetTimestamp());
        await MadeAsync();
    }

    private float Pull()
    {
        device!.Read(buffer, 0, buffer.Length);
        return output.Peak;
    }

    private async Task MadeAsync()
    {
        Task seen;
        do
        {
            seen = live!.Effects;
            await seen.WaitAsync(TimeSpan.FromSeconds(30));
        }
        while (!ReferenceEquals(seen, live.Effects));
    }

    private sealed class Voice : IAudioVoice
    {
        public string Name => "song";

        public bool Render(Span<float> interleaved, int frames) => true;
    }
}

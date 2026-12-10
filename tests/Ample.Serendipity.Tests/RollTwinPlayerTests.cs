using System.Collections.Concurrent;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The review of #2045: a stamped chord played only its last note on an instrument with a twin (every note took a new press and a render that lost to a newer
/// press was dropped without being kept), nothing sounded while a twin rendered, and an exception of a twin was an unobserved task.
/// </summary>
public sealed class RollTwinPlayerTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromMilliseconds(400);
    private readonly ConcurrentQueue<string> heard = new();

    private RollTwinPlayer Player() => new((wav, pitch) => heard.Enqueue($"sound {pitch}"), pitch => heard.Enqueue($"tone {pitch}"));

    private static RollTwinPlayer.Render Made(int pitch) => new([(byte)pitch], new RollAudition.Voice(null, null, null));

    [Fact]
    public async Task Every_note_of_a_chord_that_shares_a_press_sounds()
    {
        RollTwinPlayer player = Player();
        long chord = player.Press();
        int[] pitches = [60, 64, 67];
        await Task.WhenAll(pitches.Select(p => player.PlayAsync($"k{p}", p, chord, () => Made(p), Wait)));
        Assert.Equal(["sound 60", "sound 64", "sound 67"], heard.Order());

        // the old way: a press per note, so only the last note is still the newest when the renders land
        heard.Clear();
        RollTwinPlayer fresh = Player();
        using ManualResetEventSlim pressed = new();
        Task[] notes = [.. pitches.Select(p => fresh.PlayAsync($"k{p}", p, fresh.Press(), () =>
        {
            pressed.Wait();
            return Made(p);
        }, Wait))];
        pressed.Set();
        await Task.WhenAll(notes);
        Assert.Equal(["sound 67"], heard);
    }

    [Fact]
    public async Task A_render_that_a_newer_press_beat_is_kept_for_the_next_press()
    {
        RollTwinPlayer player = Player();
        using SemaphoreSlim hold = new(0);
        long first = player.Press();
        Task<(RollTwinPlayer.Heard, RollTwinPlayer.Render?)> slow = player.PlayAsync("k60", 60, first, () =>
        {
            hold.Wait();
            return Made(60);
        }, Wait);
        long second = player.Press();
        hold.Release();
        Assert.Equal(RollTwinPlayer.Heard.Dropped, (await slow).Item1);
        Assert.NotNull(player.Known("k60"));
        int made = 0;
        (RollTwinPlayer.Heard again, _) = await player.PlayAsync("k60", 60, second, () =>
        {
            made++;
            return Made(60);
        }, Wait);
        Assert.Equal(RollTwinPlayer.Heard.Twin, again);
        Assert.Equal(0, made);
    }

    [Fact]
    public async Task The_tone_plays_while_the_twin_renders_and_the_twin_plays_next_time()
    {
        RollTwinPlayer player = Player();
        using SemaphoreSlim hold = new(0);
        (RollTwinPlayer.Heard first, _) = await player.PlayAsync("k62", 62, player.Press(), () =>
        {
            hold.Wait();
            return Made(62);
        }, TimeSpan.FromMilliseconds(50));
        Assert.Equal(RollTwinPlayer.Heard.ToneWhileRendering, first);
        hold.Release();
        for (int i = 0; i < 200 && player.Known("k62") is null; i++) await Task.Delay(10);
        (RollTwinPlayer.Heard second, _) = await player.PlayAsync("k62", 62, player.Press(), () => throw new InvalidOperationException("made twice"), Wait);
        Assert.Equal(RollTwinPlayer.Heard.Twin, second);
        Assert.Equal(["tone 62", "sound 62"], heard);
    }

    [Fact]
    public async Task A_twin_that_throws_gives_the_tone_and_its_reason()
    {
        RollTwinPlayer player = Player();
        (RollTwinPlayer.Heard result, RollTwinPlayer.Render? made) = await player.PlayAsync("k65", 65, player.Press(),
            () => throw new KeyNotFoundException("the twin broke"), Wait);
        Assert.Equal(RollTwinPlayer.Heard.Tone, result);
        Assert.Equal("the twin broke", made?.Voice.Why);
        Assert.Equal(["tone 65"], heard);
        Assert.Null(player.Known("k65"));
    }
}

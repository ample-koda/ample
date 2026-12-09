using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The ring mod block (plan note-tools NT8): a fixed tone, presets, a curve, follow notes, mix, square, and the same bytes every time.</summary>
[Trait("Category", "Effects")]
public sealed class RingmodTests
{
    private const int Rate = 16000;

    private static async Task<short[]> RenderAsync(Dictionary<string, string> parameters, short[] input, string? notes = null, int firstBar = 1)
    {
        BlockNode block = new() { Type = "ringmod", Name = "rm" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(input, Rate) };
        if (notes is not null) inputs["notes"] = Encoding.UTF8.GetBytes(notes);
        RenderRequest request = new(block, EngineRig.Spec.Templates["ringmod"], Rate, Rate, firstBar, 1, new HashSet<int> { firstBar }, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await ExtraEffects.All.Single(r => r.BlockType == "ringmod").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
    }

    private static short[] Flat(int value = 10000) => [.. Enumerable.Repeat((short)value, Rate)];

    /// <summary>Counts the zero crossings of the samples: a flat input multiplied by a sine crosses zero twice per cycle of the tone.</summary>
    private static int Crossings(short[] x, int from, int to)
    {
        int count = 0;
        for (int i = from + 1; i < to; i++) if ((x[i - 1] < 0) != (x[i] < 0)) count++;
        return count;
    }

    [Fact]
    public async Task A_flat_sound_becomes_the_tone_itself_at_full_mix()
    {
        short[] out100 = await RenderAsync(new() { ["frequency"] = "100 Hz" }, Flat());
        Assert.InRange(Crossings(out100, 0, Rate), 198, 201);   // 100 cycles a second
        Assert.InRange(out100.Max(), 9990, 10000);
        Assert.InRange(out100.Min(), -10000, -9990);
    }

    [Fact]
    public async Task Mix_keeps_part_of_the_original_and_off_passes_it_untouched()
    {
        short[] half = await RenderAsync(new() { ["frequency"] = "100 Hz", ["mix"] = "50 %" }, Flat());
        Assert.InRange(half.Min(), -5, 5);          // 0.5 + 0.5 * -1
        Assert.InRange(half.Max(), 9990, 10000);
        Assert.Equal(Flat(), await RenderAsync(new() { ["frequency"] = "100 Hz", ["enabled"] = "off" }, Flat()));
        Assert.Equal(Flat(), await RenderAsync(new() { ["frequency"] = "100 Hz", ["mix"] = "0" }, Flat()));
    }

    [Fact]
    public async Task Square_flips_the_sign_and_never_lies_between()
    {
        short[] square = await RenderAsync(new() { ["frequency"] = "50 Hz", ["shape"] = "square" }, Flat());
        Assert.All(square, s => Assert.True(s is 10000 or -10000));
        Assert.InRange(Crossings(square, 0, Rate), 99, 101);
    }

    [Fact]
    public async Task A_preset_fills_in_and_what_the_block_writes_wins()
    {
        short[] robot = await RenderAsync(new() { ["preset"] = "robot" }, Flat());
        Assert.InRange(Crossings(robot, 0, Rate), 59, 61);   // 30 Hz
        short[] own = await RenderAsync(new() { ["preset"] = "robot", ["frequency"] = "200 Hz" }, Flat());
        Assert.InRange(Crossings(own, 0, Rate), 398, 401);
        short[] radio = await RenderAsync(new() { ["preset"] = "radio" }, Flat());
        Assert.InRange(radio.Min(), 3990, 4010);   // square, mix 30: 0.7 - 0.3
        Assert.All(RingmodRenderer.Presets.Keys, k => Assert.Contains(k, EngineRig.Spec.Templates["ringmod"].ParameterSpecs["preset"].Options!));
    }

    [Fact]
    public async Task The_alien_wobble_moves_the_frequency_and_is_the_same_every_time()
    {
        short[] alien = await RenderAsync(new() { ["preset"] = "alien" }, Flat());
        short[] plain = await RenderAsync(new() { ["frequency"] = "180 Hz" }, Flat());
        Assert.NotEqual(plain, alien);
        Assert.InRange(Crossings(alien, 0, Rate), 330, 390);   // the wobble averages out over whole cycles
        Assert.Equal(alien, await RenderAsync(new() { ["preset"] = "alien" }, Flat()));
    }

    [Fact]
    public async Task Frequency_follows_a_curve()
    {
        short[] swept = await RenderAsync(new() { ["frequency"] = "auto(0s:50, 1s:450)" }, Flat());
        int first = Crossings(swept, 0, Rate / 4), last = Crossings(swept, 3 * Rate / 4, Rate);
        Assert.True(last > 3 * first, $"first quarter {first}, last quarter {last}");
    }

    [Fact]
    public async Task Follow_notes_tunes_the_tone_to_the_held_note_and_uses_the_frequency_between_notes()
    {
        // one bar of 4 beats: A4 (440 Hz) on beats 1 and 2, nothing on beat 3, A3 on beat 4 with ratio 2 (also 440 Hz)
        string notes = "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":2,\"pitch\":69},{\"bar\":1,\"beat\":3,\"beats\":1,\"pitch\":57}]}";
        short[] tuned = await RenderAsync(new() { ["follow"] = "notes", ["frequency"] = "100 Hz" }, Flat(), notes);
        int beat = Rate / 4;
        Assert.InRange(Crossings(tuned, 0, 2 * beat), 438, 442);          // 440 Hz for half a second
        Assert.InRange(Crossings(tuned, 2 * beat, 3 * beat), 48, 52);     // 100 Hz for a quarter
        Assert.InRange(Crossings(tuned, 3 * beat, Rate), 108, 112);       // A3 = 220 Hz
        short[] octave = await RenderAsync(new() { ["follow"] = "notes", ["ratio"] = "2" }, Flat(), notes);
        Assert.InRange(Crossings(octave, 3 * beat, Rate), 218, 222);
    }

    [Fact]
    public void The_note_frequency_is_exact_at_the_octaves()
    {
        Assert.Equal(440, RingmodRenderer.NoteHz(69), 9);
        Assert.Equal(880, RingmodRenderer.NoteHz(81), 9);
        Assert.Equal(261.6255653, RingmodRenderer.NoteHz(60), 6);
    }

    [Fact]
    public async Task A_fixed_tone_runs_on_the_song_clock_so_a_later_bar_continues_it()
    {
        // 110.5 Hz: after one second (one bar) the tone is half a cycle on, so bar 2 is bar 1 upside down
        short[] bar1 = await RenderAsync(new() { ["frequency"] = "110.5 Hz" }, Flat(), firstBar: 1);
        short[] bar2 = await RenderAsync(new() { ["frequency"] = "110.5 Hz" }, Flat(), firstBar: 2);
        for (int i = 0; i < Rate; i += 97) Assert.InRange(bar1[i] + bar2[i], -2, 2);
    }

    [Fact]
    public async Task A_frequency_of_0_is_kept_at_the_lowest_frequency_and_never_gives_silence()
    {
        short[] zero = await RenderAsync(new() { ["frequency"] = "0 Hz" }, Flat());
        Assert.True(zero.Skip(Rate / 2).Max() > 0, "a ring mod at 0 Hz is the lowest frequency, not silence");
        Assert.Equal(zero, await RenderAsync(new() { ["frequency"] = "0.01 Hz" }, Flat()));
        Assert.Equal(await RenderAsync(new() { ["frequency"] = "5000 Hz" }, Flat()), await RenderAsync(new() { ["frequency"] = "9000 Hz" }, Flat()));
    }
}

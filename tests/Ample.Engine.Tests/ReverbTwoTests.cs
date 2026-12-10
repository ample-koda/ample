using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The reverb 2.0 (plan instrument-depth M13): the first answer of the room as an exact number, and what each option moves.</summary>
public sealed class ReverbTwoTests
{
    private const int Rate = 44100;
    private const int Frames = Rate;

    private static string Song(string body, string head = "reverb v") =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + head + " {\n" + body + "}\n\nmaster out {\n  from v.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    private static async Task<short[]> Render(string room, string tone = "low-cut 0 Hz", string flat = "  mix 100 %\n")
    {
        short[] impulse = new short[Frames];
        impulse[0] = 10000;
        BlockNode block = Parse(Song(flat + "  room { " + room + " }\n  tone { " + tone + " }\n")).Blocks.Single(b => b.Name == "v");
        RenderRequest request = new(block, EngineRig.Spec.Templates["reverb"], Rate, Frames, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["in"] = Wav.Encode(impulse, Rate) }, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "reverb").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return StereoWav.Decode(audio).Buffer.Left;
    }

    private static int First(short[] x, int from = 1) => Array.FindIndex(x, from, v => v != 0);

    [Fact]
    public async Task The_first_answer_comes_after_the_predelay_the_shortest_comb_and_the_allpasses_at_its_exact_level()
    {
        short[] take = await Render("time 1 s  predelay 20 ms  diffusion 0 %  damping 0 %  dry 0 %");
        int comb = ReverbTwo.CombLength(0, Rate, 50, false);
        Assert.Equal(1116, comb);
        int at = 882 + comb + 556 + 441 + 341 + 225;
        Assert.Equal(at, First(take, 0));
        double feedback = EngineMath.Exp10(-3.0 * comb / Rate);
        Assert.Equal((short)Math.Round(10000 * Math.Sqrt(0.5 * (1 - (feedback * feedback)) / 8)), take[at]);
    }

    [Fact]
    public async Task Dry_is_the_sound_itself_and_the_mix_is_the_room()
    {
        Assert.Equal(10000, (await Render("dry 100 %"))[0]);
        Assert.Equal(5000, (await Render("dry 50 %"))[0]);
        Assert.All(await Render("dry 0 %", flat: "  mix 0 %\n"), v => Assert.Equal(0, v));
    }

    [Fact]
    public async Task A_short_time_is_over_sooner()
    {
        static double Late(short[] x) => x.Skip(Rate / 2).Sum(v => (double)v * v);
        double shortest = Late(await Render("time 0.1 s  dry 0 %")), longer = Late(await Render("time 2 s  dry 0 %"));
        Assert.True(shortest < longer / 1000, $"{shortest} against {longer}");
    }

    [Fact]
    public async Task Damping_diffusion_and_the_cuts_change_the_room_and_the_same_input_gives_the_same_bytes()
    {
        short[] plain = await Render("dry 0 %");
        Assert.Equal(plain, await Render("dry 0 %"));
        Assert.NotEqual(plain, await Render("dry 0 %  damping 90 %"));
        Assert.NotEqual(plain, await Render("dry 0 %  diffusion 20 %"));
        Assert.NotEqual(plain, await Render("dry 0 %", "low-cut 2000 Hz"));
        Assert.NotEqual(plain, await Render("dry 0 %", "low-cut 0 Hz  high-cut 500 Hz"));
    }

    [Fact]
    public void The_language_knows_the_sections_and_names_the_old_options()
    {
        Assert.DoesNotContain(Parse(Song("  mix 20 %\n  room { time 0.4 s }\n")).Diagnostics, d => d.Severity == Severity.Error);
        Assert.Contains(Parse(Song("  decay 60 %\n  room { time 1 s }\n")).Diagnostics, d => d.Code == "AMP2106");
        Assert.Contains(Parse(Song("  room { tim 1 s }\n")).Diagnostics, d => d.Code == "AMP1125");
        Assert.Contains(Parse(Song("  room { }\n", "reverb v pinned@1.1")).Diagnostics, d => d.Code == "AMP1124");
        Assert.DoesNotContain(Parse(Song("  decay 60 %\n")).Diagnostics, d => d.Severity == Severity.Error);
    }
}

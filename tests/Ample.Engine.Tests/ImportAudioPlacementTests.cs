using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A sound file in a block with several placements: it goes on (and is silent when it is over), or begins again with <c>placements restart</c>. The same for a 16-bit file and for the float
/// path of a 24-bit one, whose offset once went the other way.
/// </summary>
public sealed class ImportAudioPlacementTests : IDisposable
{
    private const int Rate = 44100, Bar = 100;   // a bar of 100 samples: the numbers below are places in bars and hundredths
    private readonly string project = Directory.CreateTempSubdirectory("ample-placements-").FullName;

    public void Dispose() => Directory.Delete(project, true);

    // a file of 150 samples that counts 1, 2, 3 ... in steps of a 256th
    private void Write(int bits)
    {
        int bytes = bits / 8;
        byte[] data = new byte[150 * bytes];
        for (int i = 0; i < 150; i++)
        {
            int value = (i + 1) << (bits - 9);
            for (int b = 0; b < bytes; b++) data[(i * bytes) + b] = (byte)(value >> (8 * b));
        }

        using BinaryWriter wav = new(File.Create(Path.Combine(project, "s.wav")));
        wav.Write("RIFF"u8);
        wav.Write(36 + data.Length);
        wav.Write("WAVEfmt "u8);
        wav.Write(16);
        wav.Write((short)1);
        wav.Write((short)1);
        wav.Write(Rate);
        wav.Write(Rate * bytes);
        wav.Write((short)bytes);
        wav.Write((short)bits);
        wav.Write("data"u8);
        wav.Write(data.Length);
        wav.Write(data);
    }

    // the count that is heard at a frame of the block (0: silence)
    private Func<int, int> Take(int bits, string parts, params (string Name, string Value)[] settings)
    {
        Write(bits);
        BlockNode block = new() { Type = "import-audio", Name = "s" };
        block.Parameters.Add(new Parameter("file", "s.wav", 0));
        foreach ((string name, string value) in settings) block.Parameters.Add(new Parameter(name, value, 0));
        foreach (string part in parts.Split(','))
        {
            int[] numbers = [.. part.Split('+').Select(int.Parse)];
            block.Parts.Add(new Part(numbers[0], numbers[1], string.Empty));
        }

        int bars = block.Parts.Max(p => p.At + p.Length) - 1;
        HashSet<int> active = [.. block.Parts.SelectMany(p => Enumerable.Range(p.At, p.Length))];
        RenderRequest request = new(block, EngineRig.Spec.Templates["import-audio"], Rate, Bar, 1, bars, active, new Dictionary<string, byte[]>(), 7, project);
        if (bits == 24)
        {
            float[] floats = ImportAudioRenderer.FloatPlaced(request)!.Value.Left;
            return i => (int)Math.Round(floats[i] * 256);
        }

        ImportAudioRenderer.ImportTake take = ImportAudioRenderer.TakeOf(request);
        return i => (int)Math.Round(take.At(i, 0) / 128.0);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    public void Without_the_word_a_second_placement_goes_on_in_the_file(int bits)
    {
        Func<int, int> at = Take(bits, "1+1,2+1,4+1");
        Assert.Equal((1, 100, 101, 150, 0, 0), (at(0), at(99), at(100), at(149), at(150), at(300)));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    public void With_the_word_the_file_begins_again_and_the_gap_is_silent(int bits)
    {
        Func<int, int> at = Take(bits, "1+1,3+2", ("placements", "restart"));
        Assert.Equal((1, 100), (at(0), at(99)));
        Assert.Equal((0, 0), (at(100), at(199)));   // the first placement is one bar, the file is longer
        Assert.Equal((1, 101, 150, 0), (at(200), at(300), at(349), at(350)));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    public void An_offset_is_a_wait_in_every_placement(int bits)
    {
        string half = (50.0 / Rate).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        Func<int, int> once = Take(bits, "1+3", ("offset", half));
        Assert.Equal((0, 1, 150, 0), (once(49), once(50), once(199), once(200)));
        Func<int, int> again = Take(bits, "1+1,3+1", ("offset", half), ("placements", "restart"));
        Assert.Equal((0, 1, 50, 0, 0, 1), (again(49), again(50), again(99), again(100), again(249), again(250)));
    }

    [Fact]
    public void The_word_of_ample_3_counts_a_deep_file_the_other_way_and_a_16_bit_file_the_same()
    {
        (string, string) offset = ("offset", (50.0 / Rate).ToString("R", System.Globalization.CultureInfo.InvariantCulture)), word = (FileStart.Parameter, FileStart.Legacy);
        Func<int, int> deep = Take(24, "1+3", offset, word);
        Assert.Equal((51, 150, 0), (deep(0), deep(99), deep(100)));
        Func<int, int> plain = Take(16, "1+3", offset, word);
        Assert.Equal((0, 1, 150), (plain(49), plain(50), plain(199)));
        Func<int, int> again = Take(24, "1+1,3+1", offset, word, ("placements", "restart"));
        Assert.Equal((51, 150, 0, 51), (again(0), again(99), again(100), again(200)));
        Func<int, int> turned = Take(24, "2+1,1+1", word), right = Take(24, "2+1,1+1");
        Assert.Equal((101, 150, 0, 0), (turned(0), turned(49), turned(50), turned(100)));
        Assert.Equal((0, 1, 100), (right(99), right(100), right(199)));
    }

    // the clips are bars 1 and 2, and bars 2 and 3: bar 2 goes from the first to the second. By hand: at frame i of that bar t = (i + 0.5) / 100, the first clip counts 101 + i and the second 1 + i
    [Theory]
    [InlineData(16, "linear")]
    [InlineData(24, "linear")]
    [InlineData(16, "equal-power")]
    [InlineData(24, "equal-power")]
    public void Two_clips_that_overlap_flow_into_each_other(int bits, string curve)
    {
        Func<int, int> at = Take(bits, "1+2,2+2", ("placements", "restart"), ("crossfade_curve", curve));
        Assert.Equal((1, 100), (at(0), at(99)));
        foreach (int i in new[] { 0, 10, 25, 49, 50, 80, 99 })
        {
            double t = (i + 0.5) / 100, one = i < 50 ? 101 + i : 0, two = 1 + i;   // the file has 150 samples
            double want = curve == "linear" ? (one * (1 - t)) + (two * t) : (one * Math.Cos(t * Math.PI / 2)) + (two * Math.Sin(t * Math.PI / 2));
            Assert.InRange(at(100 + i), want - 0.52, want + 0.52);
        }

        Assert.Equal((101, 150, 0), (at(200), at(249), at(250)));   // after it only the second
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    public void Three_clips_at_once_are_two_crossfades_and_a_clip_inside_another_ends_it(int bits)
    {
        // the second begins at bar 2 and the third at bar 3, while the first plays bars 1 to 3: it is gone when the third begins
        Func<int, int> three = Take(bits, "1+3,2+3,3+2", ("placements", "restart"), ("crossfade_curve", "linear"), ("loop", "off"));
        Assert.InRange(three(199), 99, 101);
        Assert.InRange(three(200), 100, 102);   // the second alone, and the third just begins: 101 * 0.9975 + 1 * 0.0025
        Func<int, int> inside = Take(bits, "1+3,2+1", ("placements", "restart"), ("crossfade_curve", "linear"));
        Assert.Equal((1, 100, 0, 0), (inside(0), inside(99), inside(200), inside(299)));
    }

    [Fact]
    public void A_loop_begins_again_with_its_first_pass()
    {
        Func<int, int> at = Take(16, "1+2,4+1", ("loop", "on"), ("placements", "restart"));
        Assert.Equal((150, 1, 50, 0, 1, 100), (at(149), at(150), at(199), at(200), at(300), at(399)));
    }
}

using System.Diagnostics;
using System.IO;
using Ample.Docs;
using Ample.Language;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Time budgets for the paths that make the Studio feel slow when they get slow (the performance goal). The limits are many times what was
/// measured on this machine in a Debug build (see plan/native-studio-next.md), so only a real slowdown fails them.
/// </summary>
public sealed class PerformanceBudgetTests
{
    private static SpecData Spec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    [Fact]
    public void The_measurement_song_has_the_blocks_it_says_and_no_errors()
    {
        SpecData spec = Spec();
        AmpleDocument doc = Parser.Parse(Bench.BigSong(10, 50), spec);
        Assert.Equal(10 + 10 + 2, doc.Blocks.Count);   // clips, pianos, the mixer and the master
        string[] errors = [.. doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => $"{d.Code} line {d.Line}: {d.Message}")];
        Assert.True(errors.Length == 0, string.Join("; ", errors));
    }

    [Fact]
    public void A_big_song_parses_within_its_budget_and_the_board_model_is_cheap()
    {
        SpecData spec = Spec();
        string text = Bench.BigSong(100, 100);   // 126 KB, 200 blocks
        _ = Parser.Parse(text, spec);            // the first run pays for loading and compiling
        Stopwatch clock = Stopwatch.StartNew();
        AmpleDocument doc = Parser.Parse(text, spec);
        long parse = clock.ElapsedMilliseconds;
        clock.Restart();
        _ = BlockGraph.From(doc, spec);
        long board = clock.ElapsedMilliseconds;
        Assert.True(parse < 1500, $"parsing took {parse} ms (measured 58 ms)");
        Assert.True(board < 200, $"the board model took {board} ms (measured 2 ms)");
    }

    [Fact]
    public void The_notes_of_a_clip_read_and_write_back_within_their_budget()
    {
        string notes = string.Join(' ', Enumerable.Range(0, 5000).Select(n => $"{1 + (n / 16)}:{n % 4}:1:{48 + (n % 24)}:90"));
        Stopwatch clock = Stopwatch.StartNew();
        _ = NotesText.Format(NotesText.Parse(notes).Notes, []);
        Assert.True(clock.ElapsedMilliseconds < 500, $"5000 notes took {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void A_five_minute_lane_is_read_into_its_envelope_within_the_budget()
    {
        MemoryStream stream = new();
        using (WaveFileWriter writer = new(stream, WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)))
        {
            float[] block = new float[48000 * 2];
            for (int i = 0; i < block.Length; i++) block[i] = (float)Math.Sin(i * 0.05) * 0.5f;
            for (int s = 0; s < 300; s++) writer.WriteSamples(block, 0, block.Length);
        }

        byte[] bytes = stream.ToArray();
        Stopwatch clock = Stopwatch.StartNew();
        float[] envelope = LaneLevels.Envelope(new MemoryStream(bytes), CancellationToken.None);
        long read = clock.ElapsedMilliseconds;
        Assert.Equal(6000, envelope.Length);   // five minutes in steps of 50 ms
        Assert.True(read < 3000, $"reading the lane took {read} ms (measured 128 ms for 109 MB)");
    }

    [Fact]
    public void A_compressed_take_opens_seekably_within_its_budget_and_gives_the_same_bytes()
    {
        MemoryStream wav = new();
        using (WaveFileWriter writer = new(wav, WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)))
        {
            Random noise = new(3);
            float[] block = new float[48000 * 2];
            for (int s = 0; s < 60; s++)
            {
                for (int i = 0; i < block.Length; i++) block[i] = (float)((Math.Sin((i + (s * block.Length)) * 0.01) * 0.3) + ((noise.NextDouble() - 0.5) * 0.05));
                writer.WriteSamples(block, 0, block.Length);
            }
        }

        byte[] plain = wav.ToArray();
        MemoryStream packed = new();
        Ample.Storage.Takes.TakeCodec.Encode(plain, packed);
        Assert.True(Ample.Storage.Takes.TakeCodec.IsContainer(packed.ToArray().AsSpan(0, 4)));
        Stopwatch clock = Stopwatch.StartNew();
        using Stream scratch = new MemoryStream();
        using Stream opened = Ample.Storage.Takes.TakeCodec.DecodeSeekable(new MemoryStream(packed.ToArray()), scratch, CancellationToken.None);
        long open = clock.ElapsedMilliseconds;
        Assert.True(open < 3000, $"opening a one minute take took {open} ms (measured 65 ms)");
        Assert.Equal(plain.Length, opened.Length);
        byte[] expected = plain.AsSpan(plain.Length / 2, 4096).ToArray(), got = new byte[4096];
        opened.Position = plain.Length / 2;
        Assert.Equal(4096, opened.Read(got, 0, got.Length));
        Assert.Equal(expected, got);   // a seek lands on the same bytes as the plain wav
    }
}

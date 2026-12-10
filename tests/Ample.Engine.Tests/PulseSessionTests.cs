using System.Diagnostics;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>A song opened through <see cref="PulseSession"/>, as Serendipity opens it: no build first, sound from the input.</summary>
public sealed class PulseSessionTests(ITestOutputHelper output)
{
    private static readonly string Song = P.Header()
        + "midi-clip chords at 1 for 8 {\n  chords Am F C G Am F C G\n}\n"
        + "piano lead at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + "delay fx {\n  time 300 ms\n  feedback 40 %\n  from lead.audio -> audio\n}\n"
        + "master master {\n  from fx.audio -> audio\n}\n";

    [Theory]
    [InlineData(PulseMode.Exact)]
    [InlineData(PulseMode.Dynamic)]
    [InlineData(PulseMode.Quick)]
    public async Task An_unbuilt_song_plays_from_a_place_and_exact_gives_Builds_frames(PulseMode mode) => await From(mode, 3);

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public async Task Exact_from_any_bar_of_a_window_gives_Builds_frames(int bar) => await From(PulseMode.Exact, bar);

    private async Task From(PulseMode mode, int bar)
    {
        using EngineRig built = await EngineRig.CreateAsync();
        BuildReport report = await built.Engine.BuildAsync(EngineRig.Parse(Song));
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(built, report, "chords") };
        short[][] want = new Planner(EngineRig.Spec, EngineRig.Parse(Song), notes, 8, P.FromStart, Start.Reconstruct) { ProjectRoot = built.ProjectRoot }
            .Range("master", 0, 8L * P.Bar);

        using EngineRig fresh = await EngineRig.CreateAsync();   // a project that never built the song
        Stopwatch watch = Stopwatch.StartNew();
        using PulseSession session = await PulseSession.OpenAsync(
            fresh.Engine, fresh.Bank, EngineRig.Spec, EngineRig.Parse(Song), fresh.ProjectRoot, PulseOptions.Default with { Mode = mode }, output.WriteLine);
        long place = (long)bar * P.Bar, got = 0;
        session.Input.Seek(place);
        short[] left = new short[512], right = new short[512];
        int differ = 0;
        while (got < P.Bar && watch.Elapsed < TimeSpan.FromSeconds(60))
        {
            int n = session.Input.Pull(left, right);
            if (n == 0) Thread.Sleep(2);
            for (int i = 0; i < n; i++)
            {
                if (left[i] != want[0][place + got + i] || right[i] != want[1][place + got + i]) differ++;
            }

            got += n;
        }

        output.WriteLine($"{mode}: {got} frames after {watch.Elapsed.TotalSeconds:0.00} s from opening, {differ} differ from Build");
        Assert.True(got >= P.Bar, "no sound");
        if (mode == PulseMode.Exact) Assert.Equal(0, differ);
    }
}

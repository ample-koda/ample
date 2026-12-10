using System.Diagnostics;
using System.IO;
using Ample.Engine.Segments;
using Ample.Language;
using Ample.Serendipity.Playback;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>Pulse through the segment engine in a Serendipity project: the song's setting is read, the song opens with no build, and the voice gives sound.</summary>
public sealed class PulseSegmentVoiceTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string Song = """
        composition "segments" { ample 1  tempo 120  master-seed 7 }

        settings { pulse.mode dynamic }

        midi-clip chords at 1 for 8 {
          chords Am F C G Am F C G
        }

        piano lead at 1 for 8 {
          from chords.notes -> notes
        }

        master final {
          from lead.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-segments-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    public async Task InitializeAsync() => session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());

    public Task DisposeAsync()
    {
        session?.Dispose();
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // a store file still closing: the temp folder is cleaned by the system
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task The_songs_setting_opens_it_unbuilt_and_the_voice_plays_from_a_place_at_the_device_rate()
    {
        PulseOptions options = await session!.PulseOptionsAsync(Song);
        Assert.Equal(PulseMode.Dynamic, options.Mode);
        Stopwatch watch = Stopwatch.StartNew();
        using PulseSession open = await session.OpenPulseAsync(Song, options, output.WriteLine);
        SegmentVoice voice = new(open.Input, open.SampleRate, 48000, 2);
        voice.Seek(4L * open.SampleRate);
        float[] buffer = new float[2 * 480];
        int heard = 0;
        float peak = 0;
        while (heard < 100 && watch.Elapsed < TimeSpan.FromSeconds(60))
        {
            Array.Clear(buffer);
            voice.Render(buffer, 480);
            float now = buffer.Max(Math.Abs);
            if (now > 0)
            {
                if (heard == 0) output.WriteLine($"first sound {watch.Elapsed.TotalSeconds:0.00} s after opening");
                heard++;
            }
            else
            {
                Thread.Sleep(2);
            }

            peak = Math.Max(peak, now);
        }

        Assert.True(heard >= 100, "no sound from the voice");
        Assert.InRange(peak, 0.001f, 1.0f);
        Assert.True(open.Input.Position > 4L * open.SampleRate);
    }

    private static string RepoRoot()
    {
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "Ample.sln"))) return d.FullName;
        }

        throw new InvalidOperationException("no repository root");
    }
}

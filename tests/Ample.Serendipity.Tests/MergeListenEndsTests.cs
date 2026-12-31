using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Docs;
using Ample.Serendipity.Playback;
using Ample.Storage.History;
using static Ample.Serendipity.Tests.DialogParts;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Listening in the merge window ends cleanly: a sound that comes after it was stopped, replaced or after the window closed never stops the song of the main window,
/// its stream has one owner at every moment, and a step that was waiting writes nothing to a window that closed.
/// </summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class MergeListenEndsTests
{
    private static readonly Dictionary<string, string> Files = new() { ["song.amplet"] = "x" };

    public static TheoryData<bool, string> GivenUp => new()
    {
        { true, "stopped" }, { true, "closed" }, { true, "another one pressed" }, { true, "the project is another one" },
        { false, "stopped" }, { false, "closed" }, { false, "another one pressed" }, { false, "the project is another one" },
    };

    // Pins: the take of an earlier build was opened and then the song of the window was stopped without a look at the stop (only the fresh build looked)
    [Theory]
    [MemberData(nameof(GivenUp))]
    public async Task A_sound_that_comes_after_it_was_given_up_leaves_the_song_of_the_window_and_is_closed(bool builtBefore, string how)
    {
        using ManualResetEventSlim opening = new(), go = new();
        TaskCompletionSource<Stream> built = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Counted sound = new();
        int tookOver = 0;
        bool still = true;
        MergeTakes takes = new(
            _ =>
            {
                opening.Set();
                go.Wait();   // the seam: the open of the take is under way while the person goes on
                return sound;
            },
            () => still,
            _ => tookOver++);
        if (builtBefore) takes.Keep("v", "take", null);
        using MergePlayer player = new(async (version, song, _, stop) =>
        {
            if (version != "v") return new MergeSound(null, null, "nothing to hear");
            return await takes.AgainAsync(version, song, stop) ?? takes.Give(await built.Task, null, string.Empty, song, stop);
        });

        Task<string?> play = player.PlayAsync("v", "song.amplet", Files);
        if (builtBefore) opening.Wait();
        Task<string?>? other = null;
        switch (how)
        {
            case "stopped": player.StopMaking(); break;
            case "closed": player.Dispose(); break;
            case "another one pressed": other = player.PlayAsync("w", "song.amplet", Files); break;
            default: still = false; break;
        }

        go.Set();
        built.SetResult(sound);
        Assert.Null(await play);
        if (other is not null) Assert.Equal("nothing to hear", await other);
        Assert.Equal((0, 1, null), (tookOver, sound.Closes, player.Heard));
    }

    [Fact]
    public async Task A_sound_that_the_player_refuses_is_closed_once_and_nothing_counts_as_loaded()
    {
        Counted noWave = new([1, 2, 3]);
        int tookOver = 0;
        MergeTakes takes = new(_ => null, () => true, _ => tookOver++);
        using MergePlayer player = new((_, song, _, stop) => Task.FromResult(takes.Give(noWave, null, string.Empty, song, stop)));
        Assert.StartsWith("It could not be played: ", await player.PlayAsync("v", "song.amplet", Files), StringComparison.Ordinal);
        Assert.Equal((1, 1, null, false), (tookOver, noWave.Closes, player.Heard, player.Playing));
    }

    // Pins: the output put the voice in the mix and then a listener (or the start of the device) failed: the voice stayed in the mix and read the stream
    // that the merge player closed (found by the reader of #3679)
    [AudioDeviceFact]
    public async Task A_failure_right_after_the_voice_went_into_the_mix_takes_it_out_again_and_the_stream_is_closed_once()
    {
        StudioAudioOutput output = StudioAudioOutput.Shared;
        static void Fail(IAudioVoice voice) => throw new InvalidOperationException("a listener failed");
        output.SilentDevice = true;
        output.VoiceAdded += Fail;
        try
        {
            Counted wave = new(Wave());
            using MergePlayer player = new((_, _, _, _) => Task.FromResult(new MergeSound(wave, null, string.Empty)));
            int before = output.Voices;
            Assert.Equal("It could not be played: a listener failed", await player.PlayAsync("v", "song.amplet", Files));
            Assert.Equal((before, 1, null, false), (output.Voices, wave.Closes, player.Heard, player.Playing));
        }
        finally
        {
            output.VoiceAdded -= Fail;
            output.SilentDevice = false;
        }
    }

    // the same for every caller of the output, not only the take player
    [AudioDeviceFact]
    public void A_voice_whose_listener_failed_is_not_in_the_mix_whoever_added_it()
    {
        StudioAudioOutput output = StudioAudioOutput.Shared;
        static void Fail(IAudioVoice voice) => throw new InvalidOperationException("a listener failed");
        output.SilentDevice = true;
        output.VoiceAdded += Fail;
        try
        {
            int before = output.Voices;
            Assert.Throws<InvalidOperationException>(() => output.Add(new Quiet()));
            Assert.Equal(before, output.Voices);
        }
        finally
        {
            output.VoiceAdded -= Fail;
            output.SilentDevice = false;
        }
    }

    private sealed class Quiet : IAudioVoice
    {
        public string Name => "quiet";

        public bool Render(Span<float> interleaved, int frames) => true;
    }

    private static byte[] Wave()
    {
        using MemoryStream bytes = new();
        using (NAudio.Wave.WaveFileWriter writer = new(new NAudio.Utils.IgnoreDisposeStream(bytes), new NAudio.Wave.WaveFormat(48000, 16, 2)))
        {
            writer.Write(new byte[48000 * 4], 0, 48000 * 4);   // a second of silence
        }

        return bytes.ToArray();
    }

    // Pins: the step went on after the window closed (same turn), and a failure of a kind that PlayAsync does not name left an async void: the program ends there
    [Theory]
    [InlineData(false, "It could not be played: no wave")]
    [InlineData(true, "Making the result…")]
    public void A_failure_of_the_sound_is_said_in_the_window_and_after_the_window_closed_nothing_is_written(bool close, string said)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                Dictionary<string, string> start = new() { ["song.amplet"] = Song("saw"), ["n.txt"] = "x" };
                ProjectMerge merge = ProjectMerge.Of(
                    new MergeSides("idea", "i", "garage", "g", start, start, new Dictionary<string, string>(start) { ["song.amplet"] = Song("square") }, false),
                    (text, _) => Ample.Language.Parser.Parse(text, SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData()));
                TaskCompletionSource<MergeSound> made = new();
                using MergePlayer player = new((_, _, _, _) => made.Task);
                MergeListening listening = new(merge, player, "song.amplet", () => new HashSet<MergeChoice>());
                FrameworkElement bar = listening.Bar();
                Button result = Named<Button>(bar, "Play the result");
                TextBlock words = Named<TextBlock>(bar, "What you hear");
                result.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.Equal("Making the result…", words.Text);
                if (close) listening.Close();
                made.SetException(new FormatException("no wave"));
                WpfThread.PumpUntil(() => words.Text == said, 300, 5_000, "the words after the failure");
                Assert.Equal(said, words.Text);
                Assert.Equal(close ? "…" : "▶", ((string)result.Content)[..1]);   // closed: the keys are not drawn again
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    private static string Song(string wave) => $"project {{ bpm: 120 }}\ntone lead {{ wave: {wave} }}\n";

    // a stream that counts how often it is closed
    private sealed class Counted(byte[]? bytes = null) : MemoryStream(bytes ?? [])
    {
        public int Closes { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Closes++;
            base.Dispose(disposing);
        }
    }
}

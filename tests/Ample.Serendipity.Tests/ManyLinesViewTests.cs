using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;
using Ample.Storage.Projects;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>The choice of the project is one for the whole program: no other test runs beside the ones that change it.</summary>
[CollectionDefinition(ManyLinesViewTests.Name, DisableParallelization = true)]
public sealed class ManyLinesChoiceGroup;

/// <summary>A song with many lines in the Playlist and in the mixer: closed groups, blocks of 16, what stays in view, the search, and the meters of the inputs in live play.</summary>
[Collection(Name)]
public sealed class ManyLinesViewTests
{
    internal const string Name = "The choice for many lines (one for the whole program)";

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    // lines s1, s2, ... on one mixer; each has a clip of 4 bars, the next one 4 bars later
    private static AmpleDocument Song(int lines, string more = "")
    {
        StringBuilder text = new("composition \"t\" { ample 4  tempo 120  master-seed 5 }\n\n");
        for (int i = 1; i <= lines; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"midi-clip n{i} at {(((i - 1) % 8) * 4) + 1} for 4 {{\n  notes 1:0:1:60:80\n}}\n\nsynth s{i} {{\n  from n{i}.notes -> notes\n}}\n\n");
        }

        text.Append("mixer mix {\n").Append(CultureInfo.InvariantCulture, $"  inputs {Math.Max(4, lines)}\n");
        for (int i = 1; i <= lines; i++) text.Append(CultureInfo.InvariantCulture, $"  from s{i}.audio -> audio{i}\n");
        text.Append(more).Append("}\n\nmaster out {\n  from mix.audio -> audio\n}\n");
        AmpleDocument doc = Parser.Parse(text.ToString(), Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc;
    }

    private static readonly BoardGroup Drums = new("g1", "Drums", ["s2", "s3", "s20"]);

    private static void OnWindowThread(Action check)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try { check(); }
            catch (Exception exception) { failure = exception; }
            finally { ManyLines.Use(null, null); }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the window thread failed: " + failure.Message, failure);
    }

    [Fact]
    public void The_playlist_folds_from_seventeen_lines_on() => OnWindowThread(() =>
    {
        PlaylistView playlist = new();
        playlist.Show(Song(16), Spec, []);
        playlist.Derive();   // it is not on a screen here
        Assert.False(playlist.FoldsLines);
        Assert.Empty(playlist.ClosedGroups);

        playlist = new PlaylistView();
        playlist.Show(Song(34), Spec, [Drums]);
        playlist.Derive();   // it is not on a screen here
        Assert.True(playlist.FoldsLines);
        Assert.Equal([("1–16", 16), ("Drums", 3), ("17–31", 15)], playlist.ClosedGroups.Select(g => (g.Title, g.Lines)));
        Assert.Equal(0, playlist.LinesInView);

        ManyLines.Use(ProjectManyLines.Open, null);
        playlist = new PlaylistView();
        playlist.Show(Song(34), Spec, [Drums]);
        playlist.Derive();   // it is not on a screen here
        Assert.False(playlist.FoldsLines);
        Assert.Equal(34, playlist.LinesInView);
    });

    [Fact]
    public void The_chosen_line_and_a_new_line_are_in_view() => OnWindowThread(() =>
    {
        PlaylistView playlist = new();
        playlist.Show(Song(34), Spec, [Drums]);
        playlist.Derive();   // it is not on a screen here
        playlist.SelectBlock("s30");
        Assert.Equal(1, playlist.LinesInView);
        playlist.Show(Song(35), Spec, [Drums]);   // s35 is new: its block of 16 opens
        playlist.Derive();   // it is not on a screen here
        Assert.Equal(["1–16", "Drums"], playlist.ClosedGroups.Select(g => g.Title));
        Assert.Equal(16, playlist.LinesInView);
    });

    [Fact]
    public void The_search_finds_a_line_by_its_blocks_and_leaves_the_rest_out() => OnWindowThread(() =>
    {
        PlaylistView playlist = new();
        playlist.Show(Song(34), Spec, []);
        playlist.Derive();   // it is not on a screen here
        playlist.Search = "s34";
        Assert.Equal((1, 1), (playlist.Found, playlist.LinesInView));
        playlist.Search = string.Empty;
        Assert.Equal(0, playlist.LinesInView);
    });

    [Fact]
    public void Only_what_sounds_follows_the_playhead() => OnWindowThread(() =>
    {
        ManyLines.Use(ProjectManyLines.Sounding, null);
        PlaylistView playlist = new();
        playlist.Show(Song(8), Spec, []);
        playlist.Derive();   // it is not on a screen here
        Assert.Equal(1, playlist.LinesInView);
        Assert.Contains("s1", playlist.SoundingBlocks!);
        playlist.SetPlayBar(5.5);
        Assert.Contains("s2", playlist.SoundingBlocks!);
        Assert.Equal(1, playlist.LinesInView);
    });

    [Fact]
    public void Strips_that_are_near_are_not_folded() => OnWindowThread(() =>
    {
        MixerView mixer = new();
        mixer.Show(Song(20));
        Assert.NotEmpty(mixer.FoldStrips);   // the width is not known yet
        void Width(double wide)
        {
            mixer.Measure(new System.Windows.Size(wide, 300));
            mixer.Arrange(new System.Windows.Rect(0, 0, wide, 300));
            mixer.UpdateLayout();
        }

        Width(1000);
        Assert.Empty(mixer.FoldStrips);
        Assert.Equal(20, mixer.LanesInView.Count);
        Width(600);
        Assert.NotEmpty(mixer.FoldStrips);
    });

    [Fact]
    public void The_mixer_has_a_strip_for_each_group_and_keeps_what_is_soloed() => OnWindowThread(() =>
    {
        MixerView mixer = new();
        mixer.UseGroups([Drums]);
        mixer.Show(Song(20, "  solos \"" + string.Join(' ', Enumerable.Range(1, 20).Select(i => i == 5 ? "on" : "off")) + "\"\n"));
        Assert.Equal([("1–16", 14, false), ("Drums", 3, false), ("17–19", 3, false)], mixer.FoldStrips);
        Assert.Equal(["s5"], mixer.LanesInView);
        ManyLines.Use(ProjectManyLines.Auto, 21);
        mixer = new MixerView();
        mixer.Show(Song(20));
        Assert.Empty(mixer.FoldStrips);
        Assert.Equal(20, mixer.LanesInView.Count);

        ManyLines.Use(ProjectManyLines.Open, null);
        mixer = new MixerView();
        mixer.Show(Song(512));
        Assert.Equal(512, mixer.LanesInView.Count);
        mixer.Measure(new Size(1900, 400));
        mixer.Arrange(new Rect(0, 0, 1900, 400));
        new RenderTargetBitmap(1900, 400, 96, 96, PixelFormats.Pbgra32).Render(mixer);
    });

    [Fact]
    public void Each_input_of_a_live_mixer_has_its_own_meter()
    {
        BlockNode node = new() { Type = "mixer", Name = "sum" };
        node.Parameters.Add(new Parameter("gains", "0 -6", 0));
        MixSource mix = new(node, new Dictionary<string, FuseChainVoice> { ["in1"] = Steady(16384), ["in2"] = Steady(-8192) });
        int[] into = new int[1024];
        bool was = FuseWorkers.BeginWait();
        try { Assert.Equal(512, mix.Pull(into, 512)); }
        finally { FuseWorkers.EndWait(was); }

        BlockMeter[] lanes = [.. mix.Lanes.Select(l => l.Meter)];
        Assert.Equal(2, lanes.Length);
        Assert.Equal(0.5f, lanes[0].PeakIn, 0.001f);
        Assert.Equal(0.5f, lanes[0].PeakOut, 0.001f);
        Assert.Equal(0.25f, lanes[1].PeakIn, 0.001f);   // before its level
        Assert.Equal(0.125f, lanes[1].PeakOut, 0.001f);   // after it: what its strip shows
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(33)]
    public void The_peak_of_a_run_of_samples_is_its_highest_one_wherever_it_is(int count)
    {
        for (int at = 0; at < count; at++)
        {
            float[] reals = new float[count];
            int[] wholes = new int[count];
            (reals[at], wholes[at]) = (-0.75f, -24576);
            Assert.Equal(0.75f, LineSum.Peak(reals));
            Assert.Equal(0.75f, LineSum.Peak(wholes));
        }
    }

    // a plain field with "search" or "find" in its name stops the song with Escape: every one is a FindField
    [Fact]
    public void Every_search_field_of_the_Studio_takes_Escape_itself()
    {
        IEnumerable<string> plain = typeof(FindField).Assembly.GetTypes()
            .Where(t => !typeof(Window).IsAssignableFrom(t) && !t.Name.StartsWith('<'))   // a dialog has its own Escape, and so has a flyout
            .SelectMany(t => t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
            .Where(f => f.FieldType == typeof(System.Windows.Controls.TextBox) && (f.Name.Contains("search", StringComparison.OrdinalIgnoreCase) || f.Name.StartsWith("find", StringComparison.OrdinalIgnoreCase)))
            .Select(f => $"{f.DeclaringType!.Name}.{f.Name}");
        Assert.Empty(plain);
    }

    private static FuseChainVoice Steady(short value)
    {
        byte[] bytes = new byte[44100 * 4];
        for (int i = 0; i < bytes.Length; i += 2) BitConverter.TryWriteBytes(bytes.AsSpan(i), value);
        return new FuseChainVoice(new TakeStream(new RawSourceWaveStream(new MemoryStream(bytes), new WaveFormat(44100, 16, 2)), 44100, 2) { FedByBranch = true }, []);
    }

    [Fact]
    public void Escape_empties_the_search_field_before_it_stops_the_song() => OnWindowThread(() =>
    {
        int stops = 0;
        bool Stop() => ++stops > 0;
        FindField field = new() { Text = "s3" };
        Assert.True(DragEscape.Route(System.Windows.Input.Key.Escape, null, Stop, field));
        Assert.Equal((string.Empty, 0), (field.Text, stops));
        Assert.True(DragEscape.Route(System.Windows.Input.Key.Escape, null, Stop, field));   // an empty field leaves the key to the window
        Assert.Equal(1, stops);
        int closed = 0;
        FindField inBar = new() { Text = "s3", Escaped = () => closed++ };   // the find and replace bar of the editor
        Assert.True(DragEscape.Route(System.Windows.Input.Key.Escape, null, Stop, inBar));
        Assert.Equal(("s3", 1, 1), (inBar.Text, closed, stops));
    });
}

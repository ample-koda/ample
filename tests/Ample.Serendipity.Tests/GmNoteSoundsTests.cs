using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The real General MIDI sound of a note of the piano roll: which instrument plays a block, and a note rendered and kept per voice and pitch.</summary>
public sealed class GmNoteSoundsTests : IDisposable
{
    private static readonly string Root = FindRoot();
    private static readonly SpecData Spec = SpecRoot.At(Root).LoadSpecData();
    private readonly string project = Path.Combine(Path.GetTempPath(), "ample-gmnote-" + Guid.NewGuid().ToString("N"));

    public GmNoteSoundsTests()
    {
        Directory.CreateDirectory(project);
        File.Copy(Path.Combine(Root, "docs-site", "example-assets", "files", "piano.sf2"), Path.Combine(project, "piano.sf2"));
    }

    public void Dispose()
    {
        if (Directory.Exists(project)) Directory.Delete(project, recursive: true);
    }

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private static AmpleDocument Parse(string blocks) =>
        Parser.Parse("composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n" + blocks, Spec, new ParseOptions { RequireProjectLine = false });

    [RepoFileFact("docs-site/example-assets/files/piano.sf2")]
    public void A_clip_sounds_with_the_gm_block_that_plays_its_notes()
    {
        AmpleDocument doc = Parse("midi-clip c at 1 for 1 {\n  notes 1:0:1:60:96\n}\n\ngm g {\n  from c.notes -> notes\n  file piano.sf2\n  bank 0\n  program 41\n}\n");
        GmVoice? voice = GmVoice.For(doc, "c");
        Assert.Equal(new GmVoice("piano.sf2", 0, 41, false), voice);
        Assert.Equal(voice, GmVoice.For(doc, "g"));   // the gm block itself
    }

    [RepoFileFact("docs-site/example-assets/files/piano.sf2")]
    public void The_drum_channel_is_a_kit_and_a_gm_without_a_file_uses_the_pack()
    {
        AmpleDocument doc = Parse("midi-clip d at 1 for 1 {\n  notes 1:0:1:36:96\n}\n\ngm kit {\n  from d.notes -> notes\n  channel 9\n  program 5\n}\n");
        Assert.Equal(new GmVoice(GmVoice.DefaultFile, 0, 0, true), GmVoice.For(doc, "d"));
    }

    [RepoFileFact("docs-site/example-assets/files/piano.sf2")]
    public void A_clip_that_no_gm_block_plays_has_no_voice()
    {
        AmpleDocument doc = Parse("midi-clip c at 1 for 1 {\n  notes 1:0:1:60:96\n}\n");
        Assert.Null(GmVoice.For(doc, "c"));
        Assert.Null(GmVoice.For(doc, "nothing"));
        Assert.Null(GmVoice.For(null, "c"));
    }

    [RepoFileFact("docs-site/example-assets/files/piano.sf2")]
    public async Task A_note_is_rendered_with_the_soundfont_and_kept_for_the_next_time()
    {
        GmNoteSounds sounds = new(Spec, project);
        GmVoice voice = new("piano.sf2", 0, 0, false);
        Assert.Null(sounds.Known(voice, 60));
        byte[]? wav = await sounds.RenderAsync(voice, 60);
        Assert.NotNull(wav);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav!, 0, 4));
        Assert.True(wav!.Length > 10_000, wav.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Same(wav, sounds.Known(voice, 60));
        Assert.Same(wav, await sounds.RenderAsync(voice, 60));   // kept: not rendered again
        Assert.Null(sounds.Known(voice, 61));
    }

    [RepoFileFact("docs-site/example-assets/files/piano.sf2")]
    public async Task Two_presses_of_one_note_render_it_once_and_a_missing_soundfont_gives_nothing()
    {
        GmNoteSounds sounds = new(Spec, project);
        GmVoice voice = new("piano.sf2", 0, 0, false);
        Task<byte[]?> first = sounds.RenderAsync(voice, 64), second = sounds.RenderAsync(voice, 64);
        Assert.Same(await first, await second);
        Assert.Null(await sounds.RenderAsync(new GmVoice("missing.sf2", 0, 0, false), 60));
    }
}

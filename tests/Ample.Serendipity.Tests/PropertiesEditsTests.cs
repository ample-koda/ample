using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The edits of the Properties panel (plan/native-studio-gaps.md F1 to F3): a missing file path is flagged, the system file dialog filters by the accepted extensions,
/// the sidechain chooser writes and takes away the key connection (spec sidechain), and the song's tempo and meter are written into the composition line.
/// </summary>
public sealed class PropertiesEditsTests : IDisposable
{
    private static readonly SpecData Spec = LoadSpec();

    private const string Song = """
        composition "keys" { ample 1  tempo 120  master-seed 5 }

        drums beat at 1 for 4 {
          pattern kick:x...x...x...x...
        }

        drums other at 1 for 4 {
          pattern hat:x.x.x.x.x.x.x.x.
        }

        compressor comp {
          from other.audio -> audio
        }
        """;

    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-props-" + Guid.NewGuid().ToString("N")[..8]);

    public PropertiesEditsTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "samples", "kit"));
        File.WriteAllText(Path.Combine(root, "samples", "kick.wav"), "x");
    }

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); }
        catch (IOException) { /* left for the next clean-up */ }
    }

    [Fact]
    public void A_file_value_is_missing_when_it_is_not_there_or_leaves_the_project_and_never_for_an_empty_value_or_an_expression()
    {
        Assert.False(ProjectFileList.IsMissing(root, "samples/kick.wav"));
        Assert.False(ProjectFileList.IsMissing(root, "\"samples/kick.wav\""));
        Assert.True(ProjectFileList.IsMissing(root, "samples/snare.wav"));
        Assert.True(ProjectFileList.IsMissing(root, "../outside.wav"));
        Assert.True(ProjectFileList.IsMissing(root, "samples/../../outside.wav"));
        Assert.True(ProjectFileList.IsMissing(root, Path.Combine(Path.GetTempPath(), "x.wav")));
        Assert.True(ProjectFileList.IsMissing(root, "samples/kit"));            // a folder is not a file
        Assert.False(ProjectFileList.IsMissing(root, "samples/kit", folder: true));
        Assert.True(ProjectFileList.IsMissing(root, "samples/kick.wav", folder: true));
        string outside = root + "-outside.wav";   // a real file next to the project: reachable by "..", an absolute path or another case, never readable
        File.WriteAllText(outside, "x");
        try
        {
            string name = Path.GetFileName(outside);
            foreach (string spelling in new[] { "../" + name, "..\\" + name, "./../" + name, "samples/../../" + name, outside, outside.ToUpperInvariant() })
            {
                Assert.True(ProjectFileList.IsMissing(root, spelling), spelling);
            }
        }
        finally
        {
            File.Delete(outside);
        }

        Assert.False(ProjectFileList.IsMissing(root, string.Empty));
        Assert.False(ProjectFileList.IsMissing(root, "\"\""));
        Assert.False(ProjectFileList.IsMissing(root, "pick(1, 2)"));
    }

    [Fact]
    public void The_file_dialog_offers_the_accepted_extensions_first_then_every_file()
    {
        Assert.Equal("Accepted files (*.wav, *.flac)|*.wav;*.flac|All files (*.*)|*.*", SongDocument.FileDialogFilter([".WAV", "flac", "wav"]));
        Assert.Equal("All files (*.*)|*.*", SongDocument.FileDialogFilter(null));
        Assert.Equal("All files (*.*)|*.*", SongDocument.FileDialogFilter(["a|b"]));   // a bar would break the filter
    }

    [Fact]
    public void The_sidechain_chooser_writes_the_key_connection_moves_it_and_none_takes_it_away()
    {
        AmpleDocument song = Parse(Song);
        TemplateSpec compressor = Spec.Templates["compressor"];
        Assert.True(Sidechain.Has(compressor));
        Assert.False(Sidechain.Has(Spec.Templates["duck"]));
        Assert.Null(Sidechain.Current(song, "comp"));
        Assert.Equal(["beat", "other"], Sidechain.Candidates(song, Spec, "comp").Select(c => c.Block));

        (string? keyed, string? error) = Sidechain.Choose(song, Spec, Song, "comp", "beat", Parse);
        Assert.Null(error);
        Assert.Contains("from beat.audio -> key", keyed, StringComparison.Ordinal);
        Assert.Contains("from other.audio -> audio", keyed, StringComparison.Ordinal);
        Assert.Equal("beat", Sidechain.Current(Parse(keyed!), "comp"));

        (string? moved, _) = Sidechain.Choose(Parse(keyed!), Spec, keyed!, "comp", "other", Parse);
        Assert.Contains("from other.audio -> key", moved, StringComparison.Ordinal);
        Assert.DoesNotContain("beat.audio -> key", moved, StringComparison.Ordinal);

        (string? none, _) = Sidechain.Choose(Parse(moved!), Spec, moved!, "comp", null, Parse);
        Assert.DoesNotContain("-> key", none, StringComparison.Ordinal);
        Assert.Contains("from other.audio -> audio", none, StringComparison.Ordinal);

        (string? refused, string? why) = Sidechain.Choose(song, Spec, Song, "comp", "nothing", Parse);
        Assert.Null(refused);
        Assert.NotNull(why);
    }

    [Fact]
    public void The_tempo_and_the_meter_are_written_into_the_composition_line_and_4_4_takes_the_meter_away()
    {
        AmpleDocument song = Parse(Song);
        (string? faster, string? error) = SongProjectLine.WithTempo(song, Spec, Song, "128.5 BPM");
        Assert.Null(error);
        Assert.StartsWith("composition \"keys\" { ample 1  tempo 128.5  master-seed 5 }\n", faster, StringComparison.Ordinal);
        Assert.Equal(128.5, Parse(faster!).Project!.Tempo);

        (string? waltz, _) = SongProjectLine.WithMeter(song, Song, "3 / 4");
        Assert.StartsWith("composition \"keys\" { ample 1  tempo 120  meter 3/4  master-seed 5 }\n", waltz, StringComparison.Ordinal);
        Assert.Equal(3, Parse(waltz!).Project!.MeterNumerator);
        (string? back, _) = SongProjectLine.WithMeter(Parse(waltz!), waltz!, "4/4");
        Assert.Equal(Song, back);

        Assert.NotNull(SongProjectLine.WithTempo(song, Spec, Song, "fast").Error);
        Assert.NotNull(SongProjectLine.WithTempo(song, Spec, Song, (Spec.MaxTempo + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)).Error);
        Assert.NotNull(SongProjectLine.WithMeter(song, Song, "3/5").Error);
        Assert.NotNull(SongProjectLine.WithMeter(song, Song, "17/4").Error);
        Assert.NotNull(SongProjectLine.WithMeter(Parse("drums beat at 1 for 4 {\n}\n"), "drums beat at 1 for 4 {\n}\n", "3/4").Error);   // no composition line
    }

    [Fact]
    public void A_composition_line_with_windows_line_ends_keeps_them()
    {
        string crlf = Song.Replace("\n", "\r\n", StringComparison.Ordinal);
        (string? next, _) = SongProjectLine.WithMeter(Parse(crlf), crlf, "6/8");
        Assert.StartsWith("composition \"keys\" { ample 1  tempo 120  meter 6/8  master-seed 5 }\r\n", next, StringComparison.Ordinal);
    }

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
}

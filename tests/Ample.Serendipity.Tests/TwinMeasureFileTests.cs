using System.IO;
using Ample.Audio.Streaming;
using Ample.Core.Tests.Instruments;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The levels the SoundFont twins learned are kept in the project, so a new start of the Studio does not run their dry passes again.</summary>
public sealed class TwinMeasureFileTests : IDisposable
{
    private static readonly string KeyA = new('A', 64);
    private static readonly string KeyB = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-twinfile-" + Guid.NewGuid().ToString("N"));

    public TwinMeasureFileTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void A_measure_written_by_one_session_is_read_by_the_next()
    {
        string path = Path.Combine(folder, TwinMeasureFile.Name);
        new TwinMeasureFile(path).Write(KeyA, new TwinMeasure(12345, true, false));
        new TwinMeasureFile(path).Write(KeyB, new TwinMeasure(7, false, true));

        TwinMeasureFile next = new(path);
        Assert.Equal(new TwinMeasure(12345, true, false), next.Read(KeyA));
        Assert.Equal(new TwinMeasure(7, false, true), next.Read(KeyB));
        Assert.Null(next.Read(new string('C', 64)));
    }

    [Fact]
    public void A_line_that_is_not_a_key_a_whole_number_and_two_flags_is_skipped()
    {
        Dictionary<string, TwinMeasure> read = TwinMeasureFile.Parse(
        [
            $"{KeyA}\t5\t1\t0",
            $"{KeyA.ToLowerInvariant()}\t5\t1\t0",   // not the key's own spelling
            $"{KeyB[..63]}\t5\t1\t0",                 // too short
            $"{KeyB}\t-5\t1\t0",                      // a sign
            $"{KeyB}\t99999999999999999999999\t1\t0", // too big
            $"{KeyB}\t5\t2\t0",                       // not a flag
            $"{KeyB}\t5\t1",                          // a field missing
            $"{KeyB}\t5\t1\t0\textra",
        ]);
        Assert.Equal([KeyA], read.Keys);
    }

    [Fact]
    public void A_later_line_of_a_key_wins()
    {
        Dictionary<string, TwinMeasure> read = TwinMeasureFile.Parse([TwinMeasureFile.Line(KeyA, new(1, false, false)), TwinMeasureFile.Line(KeyA, new(2, true, true))]);
        Assert.Equal(new TwinMeasure(2, true, true), read[KeyA]);
    }

    [Fact]
    public void A_key_that_is_not_one_is_not_written()
    {
        string path = Path.Combine(folder, TwinMeasureFile.Name);
        new TwinMeasureFile(path).Write("../../evil\tline", new TwinMeasure(1, false, false));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task A_session_keeps_what_a_dry_pass_learned_for_the_next_session()
    {
        string root = Path.Combine(folder, "project");
        string text = """
            composition "kept" { ample 1  tempo 120  master-seed 7 }

            midi-clip melody at 1 for 2 {
              notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
            }

            gm piano {
              file rich.sf2
              program 5
              from melody.notes -> notes
            }

            master final {
              from piano.audio -> audio
            }
            """;
        string songPath;
        Ample.Language.AmpleDocument parsed;
        using (StudioSession first = await StudioSession.OpenAsync(root, global::Ample.Testing.RepoRoot.Folder))
        {
            songPath = first.FirstSong;
            await File.WriteAllBytesAsync(Path.Combine(first.ProjectRoot, "rich.sf2"), Sf2Songs.Rich());
            await File.WriteAllTextAsync(songPath, text);
            parsed = first.ParseForPlay(text);
            PulseProject held = new(first);
            await held.Prepare(songPath, text, FuseChainHost.NotesOf(parsed));
            Assert.Equal(1, FuseChainHost.MeasureTwins(first, parsed, held));
            Assert.Equal(1, first.Measures.Measured);
        }

        using StudioSession second = await StudioSession.OpenAsync(root, global::Ample.Testing.RepoRoot.Folder);
        PulseProject again = new(second);
        await again.Prepare(songPath, text, FuseChainHost.NotesOf(second.ParseForPlay(text)));
        Assert.Equal(1, FuseChainHost.MeasureTwins(second, second.ParseForPlay(text), again));
        Assert.Equal(0, second.Measures.Measured);   // no dry pass: the level came from the file
        Assert.Equal(1, second.Measures.Loaded);
    }
}

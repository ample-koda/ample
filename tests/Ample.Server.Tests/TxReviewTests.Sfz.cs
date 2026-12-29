using System.Text.Json.Nodes;
using Ample.Plugins.Package;

namespace Ample.Server.Tests;

/// <summary>A block whose <c>set</c> or <c>kit</c> names an <c>.sfz</c> file.</summary>
public sealed partial class TxReviewTests
{
    [Theory]
    [InlineData("<global>", "guitar g at 1 for 1 {\n  strum D.......D.......\n  set kits/maps/i.sfz\n  from n.notes -> notes\n}\n")]
    [InlineData("<control>", "guitar g at 1 for 1 {\n  strum D.......D.......\n  set kits/maps/i.sfz\n  from n.notes -> notes\n}\n")]
    [InlineData("<global>", "drums g at 1 for 1 {\n  kit kits/maps/i.sfz\n  pattern \"kick:x...x...x...x... snare:....x.......x...\"\n}\n")]
    [InlineData("<control>", "drums g at 1 for 1 {\n  kit kits/maps/i.sfz\n  pattern \"kick:x...x...x...x... snare:....x.......x...\"\n}\n")]
    public async Task An_sfz_goes_into_the_package_with_everything_it_reads_and_sounds_the_same_after_an_import(string header, string block)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        Directory.CreateDirectory(At(s, "kits/maps"));
        await File.WriteAllTextAsync(At(s, "kits/maps/i.sfz"), header + " default_path=../sounds/\n<region> sample=low.wav key=36\n#include \"more.sfz\"\n");
        await File.WriteAllTextAsync(At(s, "kits/maps/more.sfz"), "<region> sample=high.wav key=38\n");
        await WriteWavAsync(s, "kits/sounds/low.wav", 110);
        await WriteWavAsync(s, "kits/sounds/high.wav", 330);
        await WriteWavAsync(s, "kits/sounds/other.wav", 550);   // no region plays it
        await File.WriteAllTextAsync(At(s, "song.amplet"), Small + "midi-clip n at 1 for 1 {\n  bars 1\n  notes 1:0:1:36:100 1:2:1:38:90\n}\n"
            + block + "master m {\n  from g.audio -> audio\n}\n");
        TxPrepared prepared = await PrepareAsync(s, "full");
        Assert.Equal(
            ["kits/maps/i.sfz", "kits/maps/more.sfz", "kits/sounds/high.wav", "kits/sounds/low.wav"],
            prepared.Assets.Select(a => a.EntryPath).Order(StringComparer.Ordinal));

        JsonObject written = await TxExport.WriteAsync(s, prepared, CancellationToken.None);
        string fresh = Path.Combine(work, "fresh");
        await ImportAsync(s, At(s, written["path"]!.GetValue<string>()), "new-project", fresh);
        ProjectSession other = await OpenAsync(fresh);
        Assert.Equal(Sound(s, prepared), Sound(other, await PrepareAsync(other, "full")));
    }
}

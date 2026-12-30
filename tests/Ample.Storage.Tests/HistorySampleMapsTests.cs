using Ample.Storage.History;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>A map that cannot be read does not make the history forget what it named; a name that was taken out of a map that is there does go.</summary>
public sealed class HistorySampleMapsTests
{
    private const string Song = "instrument i {\n  set maps/a.sfz\n}\n";
    private const string Kick = "<region> sample=../samples/kick.wav\n";

    [Fact]
    public async Task A_missing_map_keeps_what_was_known_through_it()
    {
        using HistoryRig r = await WithKickAsync(("maps/a.sfz", Kick));
        File.Delete(Full(r, "maps/a.sfz"));
        File.Delete(Full(r, "samples/kick.wav"));

        Assert.Equal(["maps/a.sfz removed", "samples/kick.wav removed"], await NextAsync(r));
        Assert.Equal(["maps/a.sfz removed", "samples/kick.wav removed"], await NextAsync(r));   // and at the one after it
    }

    [Fact]
    public async Task A_missing_include_inside_an_include_keeps_what_was_known_through_it()
    {
        using HistoryRig r = await WithKickAsync(("maps/a.sfz", "#include \"b.sfz\"\n"), ("maps/b.sfz", "#include \"c.sfz\"\n"), ("maps/c.sfz", Kick));
        File.Delete(Full(r, "maps/c.sfz"));
        File.Delete(Full(r, "samples/kick.wav"));

        Assert.Equal(["maps/c.sfz removed", "samples/kick.wav removed"], await NextAsync(r));
    }

    [Fact]
    public async Task A_map_that_another_program_holds_for_a_moment_keeps_what_was_known_through_it()
    {
        using HistoryRig r = await WithKickAsync(("maps/a.sfz", Kick));
        File.Delete(Full(r, "samples/kick.wav"));
        using (FileStream held = new(Full(r, "maps/a.sfz"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            r.Write("song.amplet", Song + "# held\n");
            await r.History.CheckpointAsync("held");
        }

        Assert.Equal(["samples/kick.wav removed"], Changes(r, "line:garage"));
        Assert.Equal(["samples/kick.wav removed"], await NextAsync(r));
    }

    [Fact]
    public async Task A_merge_and_the_checkpoint_after_it_keep_what_the_other_branch_knew_through_a_map()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        await r.History.ForkAsync("idea");
        await r.History.GoAsync("idea");
        Make(r, ("maps/a.sfz", Kick));
        await r.History.CheckpointAsync("with a map");
        await r.History.GoAsync("garage");
        File.Delete(Full(r, "maps/a.sfz"));
        File.Delete(Full(r, "samples/kick.wav"));
        MergeSides sides = await r.History.ReadMergeAsync("idea");

        await r.History.MergeAsync(sides, sides.Theirs);

        Assert.Equal(["maps/a.sfz removed", "samples/kick.wav removed"], Changes(r, "line:garage"));
        Assert.Equal(["maps/a.sfz removed", "samples/kick.wav removed"], await NextAsync(r));
    }

    [Fact]
    public async Task A_sample_that_was_taken_out_of_a_map_goes()
    {
        using HistoryRig r = await WithKickAsync(("maps/a.sfz", Kick));
        r.Write("maps/a.sfz", "<region> sample=../samples/snare.wav\n");
        File.Delete(Full(r, "samples/kick.wav"));

        Assert.Empty(await NextAsync(r));
    }

    // an AMPLE from before writes a checkpoint without the record; that is "not known", never "named nothing"
    [Fact]
    public async Task A_checkpoint_without_the_record_keeps_its_samples_when_a_map_cannot_be_read()
    {
        using HistoryRig r = await WithKickAsync(("maps/a.sfz", Kick));
        ForgetTheRecord(r);
        File.Delete(Full(r, "maps/a.sfz"));
        File.Delete(Full(r, "samples/kick.wav"));

        Assert.Equal(["maps/a.sfz removed", "samples/kick.wav removed"], await NextAsync(r));
    }

    // without a record it is not known what came through the map: everything stays for that one checkpoint, and is not written down as the map's own
    [Fact]
    public async Task What_was_kept_without_a_record_does_not_stay_for_good()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        Make(r, ("maps/a.sfz", Kick));
        r.Write("song.amplet", Song + "audio samples/snare.wav\n");
        await r.History.CheckpointAsync("a map and a sample of its own");
        ForgetTheRecord(r);
        File.Delete(Full(r, "maps/a.sfz"));
        File.Delete(Full(r, "samples/snare.wav"));

        Assert.Contains("samples/snare.wav removed", await NextAsync(r));   // not known whether the map named it
        Assert.Equal(["maps/a.sfz removed"], await NextAsync(r));
    }

    // what is known from before never stops a file that can be read from being read, whichever of the two is met first
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task A_readable_map_is_read_beside_an_unreadable_text_file(bool unreadableFirst, bool record)
    {
        (string kit, string map) = unreadableFirst ? ("a/kit.ampledrum", "z/m.sfz") : ("z/kit.ampledrum", "a/m.sfz");
        string song = unreadableFirst ? $"set {kit}\nset {map}\n" : $"set {map}\nset {kit}\n";
        using HistoryRig r = await WithKitAsync(kit, map, song);
        if (!record) ForgetTheRecord(r);
        File.Delete(Full(r, kit));
        r.Write(map, "<region> sample=../samples/kick.wav\n<region> sample=../samples/snare.wav\n");
        r.Write("song.amplet", song + "# next\n");
        string next = (await r.History.CheckpointAsync("next"))!.NodeId;
        File.Delete(Full(r, "samples/snare.wav"));

        Assert.Contains("samples/snare.wav removed", Changes(r, next));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_readable_map_inside_an_unreadable_text_file_is_read_as_it_is_now(bool added)
    {
        using HistoryRig r = await WithKitAsync("a/kit.ampledrum", "z/m.sfz", "set a/kit.ampledrum\n");
        File.Delete(Full(r, "a/kit.ampledrum"));
        r.Write("z/m.sfz", added ? "<region> sample=../samples/kick.wav\n<region> sample=../samples/snare.wav\n" : "<region> sample=../samples/snare.wav\n");
        r.Write("song.amplet", "set a/kit.ampledrum\n# next\n");
        string next = (await r.History.CheckpointAsync("next"))!.NodeId;
        File.Delete(Full(r, "samples/kick.wav"));
        File.Delete(Full(r, "samples/snare.wav"));

        // a name that was taken out of the map does not come back through the record of the file around it
        Assert.Equal(added, Changes(r, next).Contains("samples/kick.wav removed"));
        Assert.Contains("samples/snare.wav removed", Changes(r, next));
    }

    private static async Task<HistoryRig> WithKitAsync(string kit, string map, string song)
    {
        HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        r.Write("samples/kick.wav", "kick");
        r.Write("samples/snare.wav", "snare");
        r.Write(map, "<region> sample=../samples/kick.wav\n");
        r.Write(kit, $"set {map}\n");
        r.Write("song.amplet", song);
        await r.History.CheckpointAsync("with a kit");
        return r;
    }

    private static void ForgetTheRecord(HistoryRig r)
    {
        using SqliteConnection c = new($"Data Source={Full(r, ".ample/history.db")};Pooling=False");
        c.Open();
        using SqliteCommand command = c.CreateCommand();
        command.CommandText = "UPDATE h_node_samples SET samples_json = json_remove(samples_json, '$.\".ample/named-through\"')";
        Assert.True(command.ExecuteNonQuery() > 0);
    }

    private static string Full(HistoryRig r, string path) => Path.Combine(r.Root, path);

    private static void Make(HistoryRig r, params (string Path, string Text)[] maps)
    {
        r.Write("samples/kick.wav", "kick");
        r.Write("samples/snare.wav", "snare");
        foreach ((string path, string text) in maps) r.Write(path, text);
        r.Write("song.amplet", Song);
    }

    private static async Task<HistoryRig> WithKickAsync(params (string Path, string Text)[] maps)
    {
        HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        Make(r, maps);
        await r.History.CheckpointAsync("with a kick");
        return r;
    }

    private static async Task<string[]> NextAsync(HistoryRig r)
    {
        r.Write("song.amplet", Song + "# " + r.History.Log("garage").Count + "\n");
        return Changes(r, (await r.History.CheckpointAsync("next"))!.NodeId);
    }

    private static string[] Changes(HistoryRig r, string reference) => [.. r.History.SampleChanges(reference)!.Select(c => $"{c.Path} {c.Change}")];
}

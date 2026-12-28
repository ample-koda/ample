using Ample.Core.Abstractions;
using Ample.Storage.Projects;
using Ample.Storage.Security;

namespace Ample.Core.Tests;

/// <summary>A link in the private folder of a received project never leads a write of AMPLE to a file of the person (security finding 221).</summary>
public sealed class PrivateFileLinkTests : IDisposable
{
    private const string Mine = "mine\n";
    private readonly string folder = Directory.CreateTempSubdirectory("ample-links-").FullName;
    private readonly string root, outside;

    public PrivateFileLinkTests()
    {
        root = Path.Combine(folder, "project");
        outside = Path.Combine(folder, "home");
        Directory.CreateDirectory(Path.Combine(root, ".ample"));
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "file"), Mine);
    }

    public void Dispose() => Directory.Delete(folder, true);

    // the file, or the folder it lies in, is a link that leads out
    private void Link(string relative, bool parent)
    {
        string full = Path.Combine(root, relative), at = parent ? Path.GetDirectoryName(full)! : full;
        Directory.CreateDirectory(Path.GetDirectoryName(at)!);
        if (!parent)
        {
            File.CreateSymbolicLink(at, Path.Combine(outside, "file"));
            return;
        }

        File.Move(Path.Combine(outside, "file"), Path.Combine(outside, Path.GetFileName(full)));
        Directory.CreateSymbolicLink(at, outside);
    }

    private void NothingChangedOutside() => Assert.Equal(Mine, File.ReadAllText(Assert.Single(Directory.GetFiles(outside, "*", SearchOption.AllDirectories))));

    [UnixFact]
    public void The_project_log_does_not_follow_a_link()
    {
        Link(Path.GetRelativePath(root, Path.Combine(root, ".ample", "logs", "project-log.jsonl")), parent: true);
        ProjectLog.Append(root, "note", "what", "hint");
        NothingChangedOutside();
    }

    [UnixFact]
    public void The_memory_of_the_assistant_neither_reads_nor_writes_through_a_link()
    {
        Link(Path.GetRelativePath(root, AiMemory.FileOf(root, "project", string.Empty)), parent: false);
        Assert.Equal("AMP5203", Assert.Throws<AmpleException>(() => AiMemory.Write(root, "project", string.Empty, "owned", "append", DateTimeOffset.UnixEpoch)).DiagnosticCode);
        Assert.Equal("AMP5203", Assert.Throws<AmpleException>(() => AiMemory.Read(root, "project", string.Empty)).DiagnosticCode);
        NothingChangedOutside();
    }

    [UnixFact]
    public void A_linked_folder_on_the_way_is_refused_too()
    {
        Link(Path.GetRelativePath(root, AiMemory.FileOf(root, "project", string.Empty)), parent: true);
        Assert.Equal("AMP5203", Assert.Throws<AmpleException>(() => AiMemory.Write(root, "project", string.Empty, "owned", "replace", DateTimeOffset.UnixEpoch)).DiagnosticCode);
        NothingChangedOutside();
    }

    [UnixFact]
    public async Task The_signatures_of_the_black_box_are_not_added_to_a_linked_file()
    {
        using HistoryRig rig = await HistoryRig.CreateAsync(("song.amplet", "one\n"));
        await rig.History.CheckpointAsync("x");
        await rig.Journal.AppendAsync("a", "test", "done", "c", "{}", null, null, CancellationToken.None);
        SigningKeys keys = new(Path.Combine(folder, "keys-home"));
        keys.Generate("a passphrase", DateTimeOffset.UnixEpoch, 1000);
        File.CreateSymbolicLink(Signatures.LogOf(rig.Root), Path.Combine(outside, "file"));
        AmpleException refused = Assert.Throws<AmpleException>(() => Signatures.SignHead(rig.Journal, rig.Root, Guid.Empty, keys, "a passphrase", DateTimeOffset.UnixEpoch));
        Assert.Equal("AMP5203", refused.DiagnosticCode);
        NothingChangedOutside();
    }

    [UnixFact]
    public void A_signature_next_to_a_file_replaces_a_link_and_leaves_what_it_led_to()
    {
        SigningKeys keys = new(Path.Combine(folder, "keys-home"));
        keys.Generate("a passphrase", DateTimeOffset.UnixEpoch, 1000);
        string file = Path.Combine(root, "song.wav");
        File.WriteAllText(file, "sound");
        File.CreateSymbolicLink(file + ".sig", Path.Combine(outside, "file"));
        Signatures.SignFile(file, keys, "a passphrase", DateTimeOffset.UnixEpoch);
        NothingChangedOutside();
        Assert.NotEmpty(Signatures.VerifyFile(file));
    }

    [Fact]
    public void Without_links_the_log_and_the_memory_work_as_before()
    {
        Assert.True(ProjectLog.Append(root, "note", "what", "hint"));
        Assert.True(ProjectLog.Append(root, "note", "other", "hint"));
        Assert.Equal(1, ProjectLog.Resolve(root, "what"));
        Assert.Equal(["other"], ProjectLog.List(root).Select(e => e.What));
        AiMemory.Write(root, "project", string.Empty, "- one", "append", DateTimeOffset.UnixEpoch);
        AiMemory.Write(root, "project", string.Empty, "- two", "append", DateTimeOffset.UnixEpoch);
        string text = File.ReadAllText(AiMemory.FileOf(root, "project", string.Empty));
        Assert.Contains("- one", text, StringComparison.Ordinal);
        Assert.Contains("- two", text, StringComparison.Ordinal);
    }
}

using Ample.Core.Abstractions;
using Ample.Storage.Library;

namespace Ample.Core.Tests;

/// <summary>
/// #2681 (security finding): a linked folder that someone else made can hold links. A file link or a folder link that leads out of the linked
/// folder is never an asset, and a file that became such a link after the scan is never read (<see cref="Library.FileInMount"/>).
/// </summary>
[Trait("Category", "Library")]
public sealed class LibraryLinkTests
{
    [FileLinkFact]
    public void A_scan_records_no_file_or_folder_link_that_leads_out_and_keeps_a_link_inside()
    {
        using LibraryRig r = new();
        string outside = r.Folder("private");
        string secret = LibraryRig.Put(outside, "diary.wav", "RIFF-private");
        LibraryRig.Put(outside, "more/notes.wav", "RIFF-notes");
        string dir = r.Folder("pack");
        string kick = LibraryRig.Put(dir, "drums/kick.wav", "RIFF-kick");
        File.CreateSymbolicLink(Path.Combine(dir, "drums/snare.wav"), secret);
        Directory.CreateSymbolicLink(Path.Combine(dir, "away"), outside);
        File.CreateSymbolicLink(Path.Combine(dir, "same.wav"), kick);   // a link inside the folder stays an asset

        Mount m = r.Lib.LinkMount("Pack", dir);
        r.Lib.Scan(m.Id);

        string[] paths = [.. r.Lib.Assets(m.Id).Select(a => a.RelPath).Order(StringComparer.Ordinal)];
        Assert.Equal(["drums/kick.wav", "same.wav"], paths);
    }

    [FileLinkFact]
    public async Task A_file_that_became_a_link_out_after_the_scan_is_not_read()
    {
        using LibraryRig r = new();
        string outside = r.Folder("private");
        string secret = LibraryRig.Put(outside, "diary.wav", "RIFF-private");
        string dir = r.Folder("pack");
        string kick = LibraryRig.Put(dir, "kick.wav", "RIFF-kick");
        Mount m = r.Lib.LinkMount("Pack", dir);
        r.Lib.Scan(m.Id);
        AssetRecord asset = Assert.Single(r.Lib.Assets(m.Id));
        Assert.Equal(Path.GetFullPath(kick), Library.FileInMount(r.Lib.GetMount(m.Id), asset.RelPath));

        File.Delete(kick);
        File.CreateSymbolicLink(kick, secret);

        Assert.Null(Library.FileInMount(r.Lib.GetMount(m.Id), asset.RelPath));
        Assert.Contains(r.Lib.Verify(m.Id), v => v.Asset.Uuid == asset.Uuid && v.Status == "missing");
        string project = r.Folder("song");
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => r.Lib.ImportAsync(asset.Uuid, project));
        Assert.Equal("AMP5291", refused.DiagnosticCode);
        Assert.False(Directory.Exists(Path.Combine(project, "assets")) && Directory.EnumerateFiles(Path.Combine(project, "assets")).Any());
    }
}

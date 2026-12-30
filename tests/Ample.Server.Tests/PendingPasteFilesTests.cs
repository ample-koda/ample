using Ample.Audio.Engine;
using Ample.Core.Abstractions;

namespace Ample.Server.Tests;

/// <summary>The files of a paste that waits for its text: a file that cannot be written refuses the edit in words, and the paste keeps waiting.</summary>
public sealed class PendingPasteFilesTests : IDisposable
{
    private readonly string temp = Directory.CreateTempSubdirectory("ample-pending-paste-").FullName;

    public void Dispose() => Directory.Delete(temp, recursive: true);

    [Fact]
    public void A_file_that_may_not_be_written_or_read_says_that_nothing_was_pasted_and_a_second_try_works()
    {
        string root = Path.Combine(temp, "project"), source = Path.Combine(temp, "hit.wav");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(source);   // a folder where the file should be: the system says "access denied", also for an administrator
        byte[] sound = "sound"u8.ToArray();
        string sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(sound));
        PendingPasteFiles pending = new();
        pending.Hold("text", [new BlockFileCopy(source, "samples/hit.wav", sound.Length, sha)], [], DateTimeOffset.UnixEpoch);

        AmpleException refused = Assert.Throws<AmpleException>(() => pending.Write("text", root, CancellationToken.None));
        Assert.Equal("AMP5286", refused.DiagnosticCode);
        Assert.StartsWith("Nothing was pasted: ", refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(root, "samples", "hit.wav")));

        Directory.Delete(source);
        File.WriteAllBytes(source, sound);
        pending.Write("text", root, CancellationToken.None);
        Assert.Equal(sound, File.ReadAllBytes(Path.Combine(root, "samples", "hit.wav")));
    }
}

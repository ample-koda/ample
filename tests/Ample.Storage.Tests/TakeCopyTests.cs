using System.Collections.Concurrent;
using System.Reflection;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;
using Ample.Storage.Takes;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>A take of another takebank is copied as the file it is there: packing it again cost Remix more than half of the time of a block that was in its cache (2026-12-27).</summary>
[Trait("Category", "Takebank")]
[Collection("Working directory")]
public sealed class TakeCopyTests
{
    private static byte[] Tone() => Wav.Encode([.. Enumerable.Range(0, 44100).Select(i => (short)(i % 2000))], 44100);

    private static string FileOf(string root, string dataId) =>
        Directory.GetFiles(Path.Combine(root, ".ample", "data"), dataId["sha256:".Length..] + "*", SearchOption.AllDirectories).Single();

    [Theory]
    [InlineData("whole")]
    [InlineData("changed")]
    [InlineData("cut")]
    [InlineData("gone")]
    public async Task A_copied_take_has_the_same_file_and_damaged_data_is_no_take(string state)
    {
        (string from, Takebank source) = await TakeFixtures.NewBankAsync();
        (string to, Takebank target) = await TakeFixtures.NewBankAsync();
        try
        {
            TakeTicket first = await source.BeginAsync(TakeFixtures.Plan("block:melody", "{\"v\":1}"));
            using MemoryStream sound = new(Tone(), 0, Tone().Length, writable: false, publiclyVisible: true);
            TakeRecord take = await first.CommitAsync([("audio", sound), ("main", sound), ("report", TakeFixtures.Bytes("a text"))]);
            string file = FileOf(from, take.Data.Single(d => d.Role == "audio").DataId);
            byte[] stored = File.ReadAllBytes(file);
            if (state == "changed") stored[^5] ^= 0x40;
            if (state == "cut") stored = stored[..(stored.Length / 2)];
            if (state == "gone") File.Delete(file);
            else File.WriteAllBytes(file, stored);

            TakeTicket copy = await target.BeginAsync(TakeFixtures.Plan("block:melody", "{\"v\":1}"));
            TakeRecord? made = await copy.CommitCopyAsync(source, take, TakeStore.AsConfigured, CancellationToken.None);
            if (state != "whole")
            {
                Assert.Null(made);
                Assert.Null(target.FindTakeForPlan(take.PlanId));
                return;
            }

            Assert.Equal(take.TakeId, made!.TakeId);
            Assert.Equal(stored, File.ReadAllBytes(FileOf(to, take.Data.Single(d => d.Role == "audio").DataId)));
            using MemoryStream heard = new();
            await using (Stream data = target.OpenData(made.Data.Single(d => d.Role == "main").DataId)) await data.CopyToAsync(heard);
            Assert.Equal(Tone(), heard.ToArray());
            Assert.Equal(Tone().Length, target.SizeOfData(made.Data.Single(d => d.Role == "audio").DataId));
        }
        finally
        {
            TakeFixtures.Cleanup(from);
            TakeFixtures.Cleanup(to);
        }
    }
}

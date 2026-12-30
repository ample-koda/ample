// A second process for the takebank tests: it does one thing to a takebank, stops halfway, says so on a line, and goes on when it reads a line.
//   clean <project> <data id>       removes the data of dropped takes; stops with the lock of the data held, just before the file goes
//   commit <project> <sound file>   commits a take with that sound; stops with the sound stored and no row that names it yet
//   checkpoint <project> <file>     makes the history (its first snapshot) and a checkpoint; stops every time just before it reads the file of that name
// Lines it writes: "held" at the stop, then "removed <n> left <n>" or "committed <take id>", or "error <code> <message>".
using Ample.Audio.IO;
using Ample.Audio.Random;
using Ample.Core.Abstractions;
using Ample.Storage.BlackBox;
using Ample.Storage.History;
using Ample.Storage.Takes;
using Ample.Testing;

return await Run(args);

static async Task<int> Run(string[] args)
{
    try
    {
        if (args is ["clean", string project, string dataId])
        {
            HookedFileSystem files = new(new PhysicalFileSystem())
            {
                BeforeDelete = path => { if (Path.GetFileName(path) == dataId["sha256:".Length..]) Program.StopHere(); },
            };
            Takebank bank = Takebank.Open(files, new SystemClock(), project);
            List<string> removed = [], left = [];
            bank.RemoveDataOfDroppedTakesMany([dataId], null, removed, left);
            Say($"removed {removed.Count} left {left.Count}");
            return 0;
        }

        if (args is ["commit", string root, string soundFile])
        {
            Takebank bank = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), root);
            PlanRecord plan = new(
                Guid.Parse("01234567-89ab-7cde-8f01-23456789abcd"), "block:other-process", "voice lead", "sha256:" + new string('a', 64), [], [], RngVersion.Current,
                "test", "1", "{}", "{}", "bake", null);
            TakeTicket ticket = await bank.BeginAsync(plan);
            using Waiting last = new([1, 2, 3]);
            TakeRecord take = await ticket.CommitAsync([("audio", new MemoryStream(File.ReadAllBytes(soundFile))), ("stem", last)]);
            Say("committed " + take.TakeId);
            return 0;
        }

        if (args is ["checkpoint", string folder, string stopAt])
        {
            PhysicalFileSystem disk = new();
            SystemClock clock = new();
            HookedFileSystem files = new(disk) { BeforeRead = path => { if (Path.GetFileName(path) == stopAt) Program.StopHere(); } };
            using Journal journal = await Journal.OpenAsync(disk, clock, folder, "p");
            HistoryService history = await HistoryService.OpenAsync(
                files, clock, folder, Takebank.Open(disk, clock, folder), new CommandBus(journal, new CommandContext(disk, folder, clock), "test"));
            await history.CheckpointAsync("from the other process");
            Say("checkpointed " + history.LineOf(history.CurrentLine).Head);
            return 0;
        }

        Say("error usage clean <project> <data id> | commit <project> <sound file> | checkpoint <project> <file name>");
        return 2;
    }
    catch (Exception e) when (e is AmpleException or IOException or UnauthorizedAccessException)
    {
        Say($"error {(e as AmpleException)?.DiagnosticCode ?? e.GetType().Name} {e.Message.ReplaceLineEndings(" ")}");
        return 1;
    }
}

static void Say(string line)
{
    Console.Out.WriteLine(line);
    Console.Out.Flush();
}

// the last output of a commit: it gives its bytes only when the test says so, with the outputs before it stored
internal sealed class Waiting(byte[] bytes) : MemoryStream(bytes, writable: false)
{
    private bool told;

    public override bool TryGetBuffer(out ArraySegment<byte> buffer)
    {
        buffer = default;
        return false;   // not a buffer in memory: the commit stores its outputs one by one
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (!told)
        {
            told = true;
            Program.StopHere();
        }

        return base.ReadAsync(buffer, cancellationToken);
    }
}

internal static partial class Program
{
    internal static void StopHere()
    {
        Console.Out.WriteLine("held");
        Console.Out.Flush();
        if (Console.In.ReadLine() is null) throw new IOException("the test went away");
    }
}

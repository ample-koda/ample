namespace Ample.Audio.Streaming;

/// <summary>
/// Where a fault on a thread of live play is told: the thread of a worker has nobody above it, so an exception that leaves it ends the program, and one that is
/// only caught is lost. What failed is silent or stays as it was, and this says so.
/// </summary>
public static class LiveFault
{
    /// <summary>Gets or sets who is told (the Studio writes its errors log and says it in the status line); nobody: the error stream. Called on the thread of the fault.</summary>
    public static Action<string, Exception>? Told { get; set; }

    /// <summary>Tells a fault. Never throws.</summary>
    /// <param name="what">What happens now, for a person: "the block bass is silent until the next jump".</param>
    /// <param name="fault">The fault.</param>
#pragma warning disable CA1031 // on the thread of a worker: whatever the telling throws must not end the program
    public static void Tell(string what, Exception fault)
    {
        try
        {
            if (Told is { } told) told(what, fault);
            else Console.Error.WriteLine(what + ": " + fault);
        }
        catch (Exception)
        {
            // it cannot be told: nothing more to do here
        }
    }
#pragma warning restore CA1031
}

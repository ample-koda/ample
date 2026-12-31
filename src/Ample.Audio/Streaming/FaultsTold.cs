namespace Ample.Audio.Streaming;

/// <summary>
/// Tells each fault of one part of live play once: a chain that throws in every lap, or a mix that throws in every buffer, is one line and not hundreds.
/// For one thread at a time, so that it needs no lock; a fault that was told makes no text either.
/// </summary>
public sealed class FaultsTold
{
    private const int Most = 8;
    private readonly HashSet<(string What, Type Kind, string Message)> told = [];

    /// <summary>Tells a fault (<see cref="LiveFault"/>) when this one was not told yet.</summary>
    /// <param name="what">What happens now, for a person.</param>
    /// <param name="fault">The fault.</param>
    /// <param name="elsewhere">Whether it is told from another thread: the thread of the sound card writes no log.</param>
    public void Tell(string what, Exception fault, bool elsewhere = false)
    {
        ArgumentNullException.ThrowIfNull(fault);
        if (told.Count >= Most || !told.Add((what, fault.GetType(), fault.Message))) return;
        if (elsewhere) ThreadPool.QueueUserWorkItem(_ => LiveFault.Tell(what, fault));
        else LiveFault.Tell(what, fault);
    }
}

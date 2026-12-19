using System.Security.Cryptography;
using System.Text;

namespace Ample.Language;

/// <summary>
/// What the note pipelines of one document made, kept from one parse to the next, so that a change that touches no input of a pipeline does not work it out again
/// (a knob of an effect does not need every clip of the song). One cache belongs to one document of one host: it is never shared between projects or songs, and a
/// parse that is given none works as before. An entry is used again only when the key is equal (the text of the expression and everything the evaluation reads outside
/// it) and the things it read while it ran (the notes of other clips, the files, a MIDI file) still give the same; an evaluation that used the clock, the environment
/// or randomness of the machine, an observation or assertion statement, or that ended with an error, is never kept.
/// </summary>
public sealed class NoteFlowCache
{
    private const int KeepGenerations = 8;
    private readonly object gate = new();
    // by block and by key: two parses of one song that differ in an input (the model of the views and the check with the components expanded) keep their own entries
    private readonly Dictionary<(string Slot, string Key), Entry> entries = [];
    private readonly Dictionary<(string Helpers, string Text), (IReadOnlyList<PipeIssue> Issues, long Used)> typed = [];
    private long generation;
    private long computed;
    private long reused;
    private long typesComputed;
    private long typesReused;

    /// <summary>Gets how many pipelines were worked out (a cache miss, or an evaluation that may not be kept).</summary>
    public long Computed => Interlocked.Read(ref computed);

    /// <summary>Gets how many pipelines were taken from the cache.</summary>
    public long Reused => Interlocked.Read(ref reused);

    /// <summary>Gets or sets whether an entry may be used again (false: every pipeline is worked out, as without a cache).</summary>
    internal bool Reuse { get; set; } = true;

    /// <summary>Gets the number of entries.</summary>
    internal int Count { get { lock (gate) return entries.Count; } }

    internal sealed record Entry(
        string Key,
        PipeResult Result,
        IReadOnlyList<PipeIssue> StageIssues,
        System.Numerics.BigInteger Estimate,
        IReadOnlyList<Touch> Touches,
        IReadOnlyList<(string Path, string Hash)> Files)
    {
        internal long Used { get; set; }
    }

    /// <summary>What an evaluation was given when it asked for the notes of another block.</summary>
    /// <param name="Name">The block asked for.</param>
    /// <param name="Seen">What it got, as a text.</param>
    internal sealed record Touch(string Name, string Seen);

    /// <summary>
    /// The text that says what a source gave. The recipe is what a block is made of, not the notes it made: two different lists can share one (a source that read the
    /// clock, a file that changed, a MIDI file read again), so the hash of the notes and the span is part of it.
    /// </summary>
    /// <param name="info">The source.</param>
    /// <returns>The text.</returns>
    internal static string Describe(NotePipeline.SourceInfo info)
        => string.Join('|', info.Recipe ?? "-", info.Error ?? "-", info.Sensitive ? "s" : "p", info.Value is { } v ? NotePipeline.NotesHash(v) : "-");

    /// <summary>The text that says what a file gave.</summary>
    /// <param name="content">The content, or null when it cannot be read.</param>
    /// <returns>A hash.</returns>
    internal static string FileHash(string? content)
        => content is null ? "-" : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    internal void BeginRun()
    {
        lock (gate) generation++;
    }

    internal void EndRun()
    {
        lock (gate)
        {
            foreach ((string Slot, string Key) old in entries.Where(e => generation - e.Value.Used > KeepGenerations).Select(e => e.Key).ToList()) entries.Remove(old);
            foreach ((string, string) old in typed.Where(e => generation - e.Value.Used > KeepGenerations).Select(e => e.Key).ToList()) typed.Remove(old);
        }
    }

    internal Entry? Find(string slot, string key)
    {
        if (!Reuse) return null;
        lock (gate)
        {
            if (!entries.TryGetValue((slot, key), out Entry? found)) return null;
            found.Used = generation;
            return found;
        }
    }

    internal void Store(string slot, Entry entry)
    {
        lock (gate)
        {
            entry.Used = generation;
            entries[(slot, entry.Key)] = entry;
        }
    }

    /// <summary>Gets how many expressions were type checked.</summary>
    public long TypesComputed => Interlocked.Read(ref typesComputed);

    /// <summary>Gets how many type checks were taken from the cache.</summary>
    public long TypesReused => Interlocked.Read(ref typesReused);

    /// <summary>
    /// The problems of the typed check of an expression (<see cref="NotePipeline.CheckTypes(string, NotePipeline.HelperTable?)"/>). They are made of the text and the
    /// helpers of the file only, so they are kept by both.
    /// </summary>
    /// <param name="text">The expression text.</param>
    /// <param name="helpers">The helpers of the file.</param>
    /// <returns>The problems.</returns>
    internal IReadOnlyList<PipeIssue> CheckTypes(string text, NotePipeline.HelperTable helpers)
    {
        (string, string) key = (helpers.Signature, text);
        lock (gate)
        {
            if (Reuse && typed.TryGetValue(key, out (IReadOnlyList<PipeIssue> Issues, long Used) found))
            {
                typed[key] = (found.Issues, generation);
                Interlocked.Increment(ref typesReused);
                return found.Issues;
            }
        }

        IReadOnlyList<PipeIssue> made = NotePipeline.CheckTypes(text, helpers);
        lock (gate) typed[key] = (made, generation);
        Interlocked.Increment(ref typesComputed);
        return made;
    }

    internal void CountComputed() => Interlocked.Increment(ref computed);

    internal void CountReused() => Interlocked.Increment(ref reused);
}

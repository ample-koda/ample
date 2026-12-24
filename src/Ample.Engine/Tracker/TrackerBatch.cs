using System.Globalization;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>What a list of commands makes.</summary>
/// <param name="Text">The new text of the file or the song.</param>
/// <param name="Files">New sample files, by their path in the project; write them first.</param>
/// <param name="Said">What the core says about it, one sentence each.</param>
public sealed record TrackerBatchResult(string Text, IReadOnlyList<(string Path, byte[] Bytes)> Files, IReadOnlyList<string> Said);

/// <summary>Does several edit commands after each other on one text, all or none: for the server, the command line and the assistant. The editors do one at a time.</summary>
public static class TrackerBatch
{
    /// <summary>The most commands of one request.</summary>
    public const int Most = 500;

    /// <summary>Reads the commands of a request.</summary>
    /// <param name="commands">An array of objects with <c>op</c>.</param>
    /// <returns>The commands.</returns>
    /// <exception cref="AmpleException">AMP5458: one is wrong; the sentence says which.</exception>
    public static IReadOnlyList<TrackerEditCommand> Read(JsonElement commands)
    {
        if (commands.ValueKind != JsonValueKind.Array || commands.GetArrayLength() == 0) throw new AmpleException("AMP5458", "Give the commands as a list with at least one, each with op.");
        if (commands.GetArrayLength() > Most) throw new AmpleException("AMP5458", $"That is more than {N(Most)} commands at once.");
        List<TrackerEditCommand> all = [];
        foreach (JsonElement one in commands.EnumerateArray())
        {
            try
            {
                all.Add(TrackerEditCommand.FromJson(one.GetRawText()));
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or NotSupportedException)
            {
                throw new AmpleException("AMP5458", $"Command {N(all.Count + 1)} cannot be read, so nothing is changed: {ex.Message}");
            }
        }

        return all;
    }

    /// <summary>Does the commands.</summary>
    /// <param name="files">The files of the project.</param>
    /// <param name="target">The tracker, as it is now.</param>
    /// <param name="commands">The commands.</param>
    /// <param name="parse">Reads a song.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The text and the files. Nothing is written.</returns>
    /// <exception cref="AmpleException">AMP5458: a command is refused; the sentence says which and why.</exception>
    public static TrackerBatchResult Apply(
        BuildFiles files, TrackerTarget target, IReadOnlyList<TrackerEditCommand> commands, Func<string, AmpleDocument> parse, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(commands);
        Dictionary<string, byte[]> made = new(StringComparer.OrdinalIgnoreCase);
        List<(string Path, byte[] Bytes)> all = [];
        List<string> said = [];
        TrackerTarget now = target;
        for (int i = 0; i < commands.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            string which = $"Command {N(i + 1)}";
            if (now.Document.Load.Loaded is null && commands[i] is not TrackerEditCommand.Fix)
            {
                throw new AmpleException("AMP5458", $"{which} is refused, so nothing is changed: the text cannot be read. {now.Document.Load.Message}");
            }

            // the sound that one command made is there for the next, though it is not on the disk yet; only the reader of the whole text calls it missing
            TrackerDocumentEdit edit = now.Document.Apply(commands[i], Samples(files, now.Document.Folder, made, token));
            if (edit.Problem is { } problem) throw new AmpleException("AMP5458", $"{which} is refused, so nothing is changed: {problem}");
            foreach ((string path, byte[] bytes) in edit.Files)
            {
                string free = TrackerPaths.Beside(string.Empty, path) ?? throw new AmpleException("AMP5201", $"{which} names a file outside the project.");
                if (!made.TryAdd(free, bytes)) throw new AmpleException("AMP5458", $"{which} makes a file twice: {free}.");
                all.Add((free, bytes));
            }

            said.AddRange(edit.Issues.Select(x => x.Message).Where(m => !said.Contains(m)));
            string text = now.Document.Patched(edit.Patches);
            now = now.InSong ? TrackerTarget.OfSong(files, text, now.Path, now.Block.Name, parse, token) : TrackerTarget.OfPath(files, now.Path, text, token);
        }

        if (now.Document.Load.Loaded is null) throw new AmpleException("AMP5458", "The result cannot be read, so nothing is changed: " + now.Document.Load.Message);
        return new TrackerBatchResult(now.Document.Host, all, said);
    }

    private static TrackerSampleSource Samples(BuildFiles files, string folder, Dictionary<string, byte[]> made, CancellationToken token)
    {
        TrackerSampleSource disk = TrackerFiles.SampleSource(files, folder, token);
        return path =>
        {
            foreach (string place in new[] { folder, string.Empty })
            {
                if (TrackerPaths.Beside(place, path) is { } at && made.TryGetValue(at, out byte[]? bytes))
                {
                    return new TrackerSampleBytes(bytes, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));
                }
            }

            return disk(path);
        };
    }

    private static string N(int number) => number.ToString(CultureInfo.InvariantCulture);
}

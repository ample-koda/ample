using System.Text;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Tracker.Foundations;

namespace Ample.Audio.Voice;

/// <summary>
/// A Scala file of the project as the pitch of every key (<c>voice { tuning "19-tone.scl"  tuning-root 60 }</c> of synth, sampler and opl): the root key keeps
/// the pitch it has in equal temperament, every other key gets the step of the scale. A bend, a slide and a fine tune stay in cents on top of it.
/// Twin: web/lib/voice-tuning.mjs.
/// </summary>
public sealed class VoiceTuning
{
    /// <summary>The largest Scala file that is read.</summary>
    public const int MaxFileBytes = 1024 * 1024;

    private readonly double[] cents = new double[128];

    /// <summary>Initializes a new instance of the <see cref="VoiceTuning"/> class.</summary>
    /// <param name="table">The scale.</param>
    /// <param name="root">The key (0 to 127) that keeps its pitch.</param>
    public VoiceTuning(TuningTable table, int root)
    {
        ArgumentNullException.ThrowIfNull(table);
        Root = Math.Clamp(root, 0, 127);
        for (int key = 0; key < cents.Length; key++) cents[key] = key == Root ? 0 : table.Cents(key - Root) - (100.0 * (key - Root));
    }

    /// <summary>Gets the key that keeps its pitch.</summary>
    public int Root { get; }

    /// <summary>The cents between a key of the scale and the same key in equal temperament.</summary>
    /// <param name="key">The MIDI key; outside 0 to 127 the nearest one.</param>
    /// <returns>The cents to add.</returns>
    public double Cents(int key) => cents[Math.Clamp(key, 0, 127)];

    /// <summary>The cents at a place between two keys (a glide on its way): the straight line between those of the two keys.</summary>
    /// <param name="pitch">The place in semitones, a MIDI key with a fraction.</param>
    /// <returns>The cents to add.</returns>
    public double CentsAt(double pitch)
    {
        double low = Math.Floor(pitch), part = pitch - low;
        double at = Cents((int)Math.Clamp(low, 0, 127));
        return part == 0 ? at : at + ((Cents((int)Math.Clamp(low + 1, 0, 127)) - at) * part);
    }

    /// <summary>Reads the text of a Scala file.</summary>
    /// <param name="block">The name of the block (for the message).</param>
    /// <param name="name">The name of the file (for the message).</param>
    /// <param name="text">Its text.</param>
    /// <param name="root">The key that keeps its pitch.</param>
    /// <returns>The tuning.</returns>
    /// <exception cref="AmpleException">AMP5351 with the line that cannot be read.</exception>
    public static VoiceTuning Parse(string block, string name, string text, int root) =>
        TuningTable.TryParseScala(text, out TuningTable? table, out string error, out int line) && table is not null
            ? new VoiceTuning(table, root)
            : throw new AmpleException("AMP5351", FormattableString.Invariant($"{block}: the tuning {name}, line {line}: {error}"));

    /// <summary>Reads the Scala file a block names.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The name of the block (for the message).</param>
    /// <param name="name">The path in the project; empty for equal temperament.</param>
    /// <param name="root">The key that keeps its pitch.</param>
    /// <returns>The tuning, or null for equal temperament.</returns>
    /// <exception cref="AmpleException">The file is not there, is too large or cannot be read.</exception>
    public static VoiceTuning? Load(string projectRoot, string block, string name, int root)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length == 0) return null;
        string path = EngineFiles.Resolve(projectRoot, name);
        if (!File.Exists(path)) throw new AmpleException("AMP5351", $"{block}: the tuning {name} was not found in the project");
        if (new FileInfo(path).Length > MaxFileBytes) throw new AmpleException("AMP5351", $"{block}: the tuning {name} is larger than 1 MiB");
        return Parse(block, name, Encoding.UTF8.GetString(File.ReadAllBytes(path)), root);
    }
}
